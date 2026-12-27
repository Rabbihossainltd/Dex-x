using System.Buffers.Binary;
using System.Text;

namespace DexX.Streaming.Protocol;

public sealed record ScrcpyVideoHeader(uint CodecId, uint Width, uint Height, bool IsV5SessionProtocol = false);

public sealed record ScrcpyMediaPacket(
    bool IsConfig,
    bool IsKeyFrame,
    ulong PtsMicroseconds,
    byte[] Payload,
    bool IsSessionResize = false,
    int SessionWidth = 0,
    int SessionHeight = 0);

/// <summary>
/// Reads scrcpy v3.1 and v5.2 metadata headers and framed media packets, and merges H.26x config packets
/// with the following media packet so decoders always receive SPS/PPS with keyframes.
/// </summary>
public static class ScrcpyStreamDemuxer
{
    public static async Task ReadDummyByteAsync(Stream stream, CancellationToken cancellationToken)
    {
        var b = new byte[1];
        await ReadExactlyAsync(stream, b, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<string> ReadDeviceNameAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buf = new byte[ScrcpyConstants.DeviceNameFieldLength];
        await ReadExactlyAsync(stream, buf, cancellationToken).ConfigureAwait(false);
        var nullIdx = Array.IndexOf(buf, (byte)0);
        var len = nullIdx >= 0 ? nullIdx : buf.Length;
        return Encoding.UTF8.GetString(buf, 0, len).Trim();
    }

    public static async Task<ScrcpyVideoHeader> ReadVideoHeaderAsync(Stream stream, CancellationToken cancellationToken)
    {
        var codecBuf = new byte[4];
        await ReadExactlyAsync(stream, codecBuf, cancellationToken).ConfigureAwait(false);
        var codecId = BinaryPrimitives.ReadUInt32BigEndian(codecBuf);
        if (codecId is ScrcpyConstants.CodecIdDisabled or ScrcpyConstants.CodecIdConfigError)
        {
            return new ScrcpyVideoHeader(codecId, 0, 0);
        }

        // Auto-detect v5.x session meta packet ([0x8000000x][width][height]) vs v3.x ([width][height]).
        var firstFour = new byte[4];
        await ReadExactlyAsync(stream, firstFour, cancellationToken).ConfigureAwait(false);
        var firstVal = BinaryPrimitives.ReadUInt32BigEndian(firstFour);
        if ((firstVal & 0x80000000u) != 0)
        {
            var dimBuf = new byte[8];
            await ReadExactlyAsync(stream, dimBuf, cancellationToken).ConfigureAwait(false);
            var w = BinaryPrimitives.ReadUInt32BigEndian(dimBuf.AsSpan(0, 4));
            var h = BinaryPrimitives.ReadUInt32BigEndian(dimBuf.AsSpan(4, 4));
            return new ScrcpyVideoHeader(codecId, w, h, IsV5SessionProtocol: true);
        }
        else
        {
            var hBuf = new byte[4];
            await ReadExactlyAsync(stream, hBuf, cancellationToken).ConfigureAwait(false);
            var h = BinaryPrimitives.ReadUInt32BigEndian(hBuf);
            return new ScrcpyVideoHeader(codecId, firstVal, h, IsV5SessionProtocol: false);
        }
    }

    public static async Task<uint> ReadAudioCodecIdAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buf = new byte[4];
        await ReadExactlyAsync(stream, buf, cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadUInt32BigEndian(buf);
    }

    public static async Task<ScrcpyMediaPacket?> ReadPacketAsync(Stream stream, CancellationToken cancellationToken, bool isV5Protocol = false)
    {
        var header = new byte[ScrcpyConstants.PacketHeaderSize];
        var gotHeader = await TryReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false);
        if (!gotHeader)
        {
            return null;
        }

        var ptsFlags = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(0, 8));

        if (isV5Protocol && (ptsFlags & ScrcpyConstants.V5PacketFlagSession) != 0)
        {
            var sessionW = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4, 4));
            var sessionH = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(8, 4));
            return new ScrcpyMediaPacket(false, false, 0UL, Array.Empty<byte>(), IsSessionResize: true, sessionW, sessionH);
        }

        var len = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(8, 4));

        // Guard against corrupt packet sizes claiming gigabytes of RAM.
        const uint MaxPacketSize = 32 * 1024 * 1024;
        if (len == 0 || len > MaxPacketSize)
        {
            throw new InvalidDataException($"Corrupt scrcpy media packet length: {len} bytes.");
        }

        var payload = new byte[len];
        var gotPayload = await TryReadExactlyAsync(stream, payload, cancellationToken).ConfigureAwait(false);
        if (!gotPayload)
        {
            return null;
        }

        bool isConfig;
        bool isKeyFrame;
        ulong pts;
        if (isV5Protocol)
        {
            isConfig = (ptsFlags & ScrcpyConstants.V5PacketFlagConfig) != 0;
            isKeyFrame = (ptsFlags & ScrcpyConstants.V5PacketFlagKeyFrame) != 0;
            pts = isConfig ? 0UL : (ptsFlags & ScrcpyConstants.V5PacketPtsMask);
        }
        else
        {
            isConfig = (ptsFlags & ScrcpyConstants.PacketFlagConfig) != 0;
            isKeyFrame = (ptsFlags & ScrcpyConstants.PacketFlagKeyFrame) != 0;
            pts = isConfig ? 0UL : (ptsFlags & ScrcpyConstants.PacketPtsMask);
        }

        return new ScrcpyMediaPacket(isConfig, isKeyFrame, pts, payload);
    }

    private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        if (!await TryReadExactlyAsync(stream, buffer, cancellationToken).ConfigureAwait(false))
        {
            throw new EndOfStreamException("Unexpected end of scrcpy stream.");
        }
    }

    private static async Task<bool> TryReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }
}

/// <summary>
/// Merges H.264/H.265 SPS/PPS config packets with the next media packet (matching scrcpy packet_merger.c).
/// </summary>
public sealed class ConfigPacketMerger
{
    private byte[]? _pendingConfig;

    public byte[]? Merge(ScrcpyMediaPacket packet)
    {
        if (packet.IsConfig)
        {
            if (_pendingConfig is null)
            {
                _pendingConfig = packet.Payload;
            }
            else
            {
                var combined = new byte[_pendingConfig.Length + packet.Payload.Length];
                Buffer.BlockCopy(_pendingConfig, 0, combined, 0, _pendingConfig.Length);
                Buffer.BlockCopy(packet.Payload, 0, combined, _pendingConfig.Length, packet.Payload.Length);
                _pendingConfig = combined;
            }

            return null;
        }

        if (_pendingConfig is null)
        {
            return packet.Payload;
        }

        var merged = new byte[_pendingConfig.Length + packet.Payload.Length];
        Buffer.BlockCopy(_pendingConfig, 0, merged, 0, _pendingConfig.Length);
        Buffer.BlockCopy(packet.Payload, 0, merged, _pendingConfig.Length, packet.Payload.Length);
        _pendingConfig = null;
        return merged;
    }

    public void Reset() => _pendingConfig = null;
}

using System.Buffers.Binary;
using System.Text;

namespace DexX.Streaming.Protocol;

public sealed record ScrcpyDeviceMessage(
    ScrcpyDeviceMessageType Type,
    string? ClipboardText = null,
    ulong AckClipboardSequence = 0,
    ushort UhidId = 0,
    byte[]? UhidData = null);

/// <summary>
/// Incremental big-endian deserializer matching Genymobile/scrcpy v3.1 app/src/device_msg.c.
/// </summary>
public static class ScrcpyDeviceMessageDeserializer
{
    /// <summary>
    /// Attempts to deserialize one message from <paramref name="buffer"/>.
    /// Returns bytes consumed (&gt;0), 0 if incomplete, or -1 on unrecoverable protocol error.
    /// </summary>
    public static int TryDeserialize(ReadOnlySpan<byte> buffer, out ScrcpyDeviceMessage? message)
    {
        message = null;
        if (buffer.Length == 0)
        {
            return 0;
        }

        var type = (ScrcpyDeviceMessageType)buffer[0];
        switch (type)
        {
            case ScrcpyDeviceMessageType.Clipboard:
            {
                if (buffer.Length < 5)
                {
                    return 0;
                }

                var len = BinaryPrimitives.ReadUInt32BigEndian(buffer.Slice(1, 4));
                if (len > ScrcpyConstants.ControlMsgMaxSize)
                {
                    return -1;
                }

                if (len > (uint)(buffer.Length - 5))
                {
                    return 0;
                }

                var text = len == 0 ? string.Empty : Encoding.UTF8.GetString(buffer.Slice(5, (int)len));
                message = new ScrcpyDeviceMessage(type, ClipboardText: text);
                return 5 + (int)len;
            }
            case ScrcpyDeviceMessageType.AckClipboard:
            {
                if (buffer.Length < 9)
                {
                    return 0;
                }

                var seq = BinaryPrimitives.ReadUInt64BigEndian(buffer.Slice(1, 8));
                message = new ScrcpyDeviceMessage(type, AckClipboardSequence: seq);
                return 9;
            }
            case ScrcpyDeviceMessageType.UhidOutput:
            {
                if (buffer.Length < 5)
                {
                    return 0;
                }

                var id = BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(1, 2));
                var size = BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(3, 2));
                if (size > buffer.Length - 5)
                {
                    return 0;
                }

                var data = buffer.Slice(5, size).ToArray();
                message = new ScrcpyDeviceMessage(type, UhidId: id, UhidData: data);
                return 5 + size;
            }
            default:
                return -1;
        }
    }
}

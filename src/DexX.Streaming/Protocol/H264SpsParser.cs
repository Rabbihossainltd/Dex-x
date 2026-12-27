namespace DexX.Streaming.Protocol;

/// <summary>
/// Minimal pure-C# Annex-B H.264 SPS (NAL type 7) Exp-Golomb parser to detect dynamic
/// Android screen resolution changes (e.g. portrait ↔ landscape rotation) directly
/// from scrcpy config packets without spawning ffprobe.
/// </summary>
public static class H264SpsParser
{
    public static bool TryParseResolution(ReadOnlySpan<byte> annexBPayload, out int width, out int height)
    {
        width = 0;
        height = 0;

        var offset = 0;
        while (offset < annexBPayload.Length - 4)
        {
            var startCodeLen = FindNextStartCode(annexBPayload, offset, out var nalStart);
            if (startCodeLen == 0)
            {
                return false;
            }

            var dataStart = nalStart + startCodeLen;
            if (dataStart >= annexBPayload.Length)
            {
                return false;
            }

            var nextLen = FindNextStartCode(annexBPayload, dataStart, out var nextStart);
            var nalEnd = nextLen > 0 ? nextStart : annexBPayload.Length;
            var nal = annexBPayload[dataStart..nalEnd];

            if (nal.Length > 4 && (nal[0] & 0x1F) == 7) // SPS NAL unit
            {
                return TryParseSpsNal(nal[1..], out width, out height);
            }

            offset = nalEnd;
        }

        return false;
    }

    private static int FindNextStartCode(ReadOnlySpan<byte> data, int startOffset, out int foundAt)
    {
        for (var i = startOffset; i <= data.Length - 4; i++)
        {
            if (data[i] == 0 && data[i + 1] == 0)
            {
                if (data[i + 2] == 1)
                {
                    foundAt = i;
                    return 3;
                }

                if (data[i + 2] == 0 && data[i + 3] == 1)
                {
                    foundAt = i;
                    return 4;
                }
            }
        }

        // Check 3-byte start code right at tail
        if (startOffset <= data.Length - 3 &&
            data[^3] == 0 && data[^2] == 0 && data[^1] == 1)
        {
            foundAt = data.Length - 3;
            return 3;
        }

        foundAt = -1;
        return 0;
    }

    private static bool TryParseSpsNal(ReadOnlySpan<byte> rbspSource, out int width, out int height)
    {
        width = 0;
        height = 0;

        // Strip emulation prevention bytes (0x00 0x00 0x03 -> 0x00 0x00)
        var rbsp = RemoveEmulationPrevention(rbspSource);
        var br = new BitReader(rbsp);

        if (!br.TryReadBits(8, out var profileIdc)) return false;
        if (!br.TrySkipBits(8)) return false; // constraint flags
        if (!br.TrySkipBits(8)) return false; // level_idc
        if (!br.TryReadUe(out _)) return false; // seq_parameter_set_id

        var chromaFormatIdc = 1u;
        var separateColourPlaneFlag = false;

        if (profileIdc is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118 or 128 or 138 or 139 or 134 or 135)
        {
            if (!br.TryReadUe(out chromaFormatIdc)) return false;
            if (chromaFormatIdc == 3)
            {
                if (!br.TryReadBit(out var sep)) return false;
                separateColourPlaneFlag = sep == 1;
            }

            if (!br.TryReadUe(out _)) return false; // bit_depth_luma_minus8
            if (!br.TryReadUe(out _)) return false; // bit_depth_chroma_minus8
            if (!br.TrySkipBits(1)) return false;   // qpprime_y_zero_transform_bypass_flag

            if (!br.TryReadBit(out var scalingPresent)) return false;
            if (scalingPresent == 1)
            {
                var listCount = chromaFormatIdc != 3 ? 8 : 12;
                for (var i = 0; i < listCount; i++)
                {
                    if (!br.TryReadBit(out var seqScalingListPresent)) return false;
                    if (seqScalingListPresent == 1)
                    {
                        var sizeOfList = i < 6 ? 16 : 64;
                        var lastScale = 8;
                        var nextScale = 8;
                        for (var j = 0; j < sizeOfList; j++)
                        {
                            if (nextScale != 0)
                            {
                                if (!br.TryReadSe(out var deltaScale)) return false;
                                nextScale = (lastScale + deltaScale + 256) % 256;
                            }

                            lastScale = nextScale == 0 ? lastScale : nextScale;
                        }
                    }
                }
            }
        }

        if (!br.TryReadUe(out _)) return false; // log2_max_frame_num_minus4
        if (!br.TryReadUe(out var picOrderCntType)) return false;
        if (picOrderCntType == 0)
        {
            if (!br.TryReadUe(out _)) return false; // log2_max_pic_order_cnt_lsb_minus4
        }
        else if (picOrderCntType == 1)
        {
            if (!br.TrySkipBits(1)) return false;
            if (!br.TryReadSe(out _)) return false;
            if (!br.TryReadSe(out _)) return false;
            if (!br.TryReadUe(out var numRefFrames)) return false;
            for (var i = 0u; i < numRefFrames && i < 256; i++)
            {
                if (!br.TryReadSe(out _)) return false;
            }
        }

        if (!br.TryReadUe(out _)) return false; // max_num_ref_frames
        if (!br.TrySkipBits(1)) return false;   // gaps_in_frame_num_value_allowed_flag
        if (!br.TryReadUe(out var picWidthInMbsMinus1)) return false;
        if (!br.TryReadUe(out var picHeightInMapUnitsMinus1)) return false;
        if (!br.TryReadBit(out var frameMbsOnlyFlag)) return false;

        if (frameMbsOnlyFlag == 0)
        {
            if (!br.TrySkipBits(1)) return false; // mb_adaptive_frame_field_flag
        }

        if (!br.TrySkipBits(1)) return false; // direct_8x8_inference_flag
        if (!br.TryReadBit(out var frameCroppingFlag)) return false;

        uint cropLeft = 0, cropRight = 0, cropTop = 0, cropBottom = 0;
        if (frameCroppingFlag == 1)
        {
            if (!br.TryReadUe(out cropLeft)) return false;
            if (!br.TryReadUe(out cropRight)) return false;
            if (!br.TryReadUe(out cropTop)) return false;
            if (!br.TryReadUe(out cropBottom)) return false;
        }

        var rawW = ((int)picWidthInMbsMinus1 + 1) * 16;
        var rawH = ((int)picHeightInMapUnitsMinus1 + 1) * 16 * (2 - (int)frameMbsOnlyFlag);

        var chromaArrayType = separateColourPlaneFlag ? 0u : chromaFormatIdc;
        var subWidthC = chromaArrayType is 1 or 2 ? 2 : 1;
        var subHeightC = chromaArrayType == 1 ? 2 : 1;
        var cropUnitX = chromaArrayType == 0 ? 1 : subWidthC;
        var cropUnitY = (chromaArrayType == 0 ? 1 : subHeightC) * (2 - (int)frameMbsOnlyFlag);

        var w = rawW - ((int)cropLeft + (int)cropRight) * cropUnitX;
        var h = rawH - ((int)cropTop + (int)cropBottom) * cropUnitY;

        if (w <= 0 || h <= 0 || w > 16384 || h > 16384)
        {
            return false;
        }

        width = w;
        height = h;
        return true;
    }

    private static byte[] RemoveEmulationPrevention(ReadOnlySpan<byte> src)
    {
        var list = new List<byte>(src.Length);
        var zeroCount = 0;
        for (var i = 0; i < src.Length; i++)
        {
            var b = src[i];
            if (zeroCount == 2 && b == 0x03)
            {
                zeroCount = 0;
                continue;
            }

            list.Add(b);
            zeroCount = b == 0 ? zeroCount + 1 : 0;
        }

        return list.ToArray();
    }

    private ref struct BitReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private int _bitOffset;

        public BitReader(ReadOnlySpan<byte> data)
        {
            _data = data;
            _bitOffset = 0;
        }

        public bool TryReadBit(out uint bit)
        {
            if (_bitOffset >= _data.Length * 8)
            {
                bit = 0;
                return false;
            }

            var byteIdx = _bitOffset >> 3;
            var shift = 7 - (_bitOffset & 7);
            bit = (uint)((_data[byteIdx] >> shift) & 1);
            _bitOffset++;
            return true;
        }

        public bool TryReadBits(int count, out uint value)
        {
            value = 0;
            for (var i = 0; i < count; i++)
            {
                if (!TryReadBit(out var bit)) return false;
                value = (value << 1) | bit;
            }

            return true;
        }

        public bool TrySkipBits(int count)
        {
            if (_bitOffset + count > _data.Length * 8) return false;
            _bitOffset += count;
            return true;
        }

        public bool TryReadUe(out uint value)
        {
            value = 0;
            var leadingZeros = 0;
            while (true)
            {
                if (!TryReadBit(out var bit)) return false;
                if (bit == 1) break;
                leadingZeros++;
                if (leadingZeros > 31) return false;
            }

            if (leadingZeros == 0)
            {
                value = 0;
                return true;
            }

            if (!TryReadBits(leadingZeros, out var suffix)) return false;
            value = ((1u << leadingZeros) - 1u) + suffix;
            return true;
        }

        public bool TryReadSe(out int value)
        {
            value = 0;
            if (!TryReadUe(out var ue)) return false;
            value = (ue & 1) == 1 ? (int)((ue + 1) >> 1) : -(int)(ue >> 1);
            return true;
        }
    }
}

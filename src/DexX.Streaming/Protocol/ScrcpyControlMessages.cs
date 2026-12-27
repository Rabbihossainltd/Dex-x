using System.Buffers.Binary;
using System.Text;

namespace DexX.Streaming.Protocol;

/// <summary>
/// Big-endian serializer matching Genymobile/scrcpy v3.1 app/src/control_msg.c.
/// </summary>
public static class ScrcpyControlMessageSerializer
{
    public static byte[] SerializeInjectKeycode(
        AndroidKeyAction action,
        int keycode,
        uint repeat = 0,
        AndroidMetaState metaState = AndroidMetaState.None)
    {
        var buf = new byte[14];
        buf[0] = (byte)ScrcpyControlMessageType.InjectKeycode;
        buf[1] = (byte)action;
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(2, 4), unchecked((uint)keycode));
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(6, 4), repeat);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(10, 4), (uint)metaState);
        return buf;
    }

    public static byte[] SerializeInjectText(string text)
    {
        var payload = EncodeUtf8Truncated(text ?? string.Empty, ScrcpyConstants.InjectTextMaxLength);
        var buf = new byte[5 + payload.Length];
        buf[0] = (byte)ScrcpyControlMessageType.InjectText;
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(1, 4), (uint)payload.Length);
        payload.CopyTo(buf.AsSpan(5));
        return buf;
    }

    public static byte[] SerializeInjectTouchEvent(
        AndroidMotionAction action,
        ulong pointerId,
        int x,
        int y,
        ushort screenWidth,
        ushort screenHeight,
        float pressure = 1.0f,
        AndroidMotionButtons actionButton = AndroidMotionButtons.None,
        AndroidMotionButtons buttons = AndroidMotionButtons.None)
    {
        var clampedPressure = Math.Clamp(pressure, 0.0f, 1.0f);
        var buf = new byte[32];
        buf[0] = (byte)ScrcpyControlMessageType.InjectTouchEvent;
        buf[1] = (byte)action;
        BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(2, 8), pointerId);
        WritePosition(buf.AsSpan(10, 12), x, y, screenWidth, screenHeight);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(22, 2), FloatToU16FixedPoint(clampedPressure));
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(24, 4), (uint)actionButton);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(28, 4), (uint)buttons);
        return buf;
    }

    public static byte[] SerializeInjectScrollEvent(
        int x,
        int y,
        ushort screenWidth,
        ushort screenHeight,
        float hScroll,
        float vScroll,
        AndroidMotionButtons buttons = AndroidMotionButtons.None)
    {
        var buf = new byte[21];
        buf[0] = (byte)ScrcpyControlMessageType.InjectScrollEvent;
        WritePosition(buf.AsSpan(1, 12), x, y, screenWidth, screenHeight);
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(13, 2), FloatToI16FixedPoint(Math.Clamp(hScroll, -1.0f, 1.0f)));
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(15, 2), FloatToI16FixedPoint(Math.Clamp(vScroll, -1.0f, 1.0f)));
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(17, 4), (uint)buttons);
        return buf;
    }

    public static byte[] SerializeBackOrScreenOn(AndroidKeyAction action)
        => new[] { (byte)ScrcpyControlMessageType.BackOrScreenOn, (byte)action };

    public static byte[] SerializeExpandNotificationPanel()
        => new[] { (byte)ScrcpyControlMessageType.ExpandNotificationPanel };

    public static byte[] SerializeExpandSettingsPanel()
        => new[] { (byte)ScrcpyControlMessageType.ExpandSettingsPanel };

    public static byte[] SerializeCollapsePanels()
        => new[] { (byte)ScrcpyControlMessageType.CollapsePanels };

    public static byte[] SerializeGetClipboard(ScrcpyCopyKey copyKey = ScrcpyCopyKey.None)
        => new[] { (byte)ScrcpyControlMessageType.GetClipboard, (byte)copyKey };

    public static byte[] SerializeSetClipboard(ulong sequence, string text, bool paste)
    {
        var payload = EncodeUtf8Truncated(text ?? string.Empty, ScrcpyConstants.ClipboardTextMaxLength);
        var buf = new byte[14 + payload.Length];
        buf[0] = (byte)ScrcpyControlMessageType.SetClipboard;
        BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(1, 8), sequence);
        buf[9] = paste ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(10, 4), (uint)payload.Length);
        payload.CopyTo(buf.AsSpan(14));
        return buf;
    }

    public static byte[] SerializeSetDisplayPower(bool on)
        => new[] { (byte)ScrcpyControlMessageType.SetDisplayPower, on ? (byte)1 : (byte)0 };

    public static byte[] SerializeRotateDevice()
        => new[] { (byte)ScrcpyControlMessageType.RotateDevice };

    public static byte[] SerializeStartApp(string packageName)
    {
        var payload = EncodeUtf8Truncated(packageName ?? string.Empty, 255);
        var buf = new byte[2 + payload.Length];
        buf[0] = (byte)ScrcpyControlMessageType.StartApp;
        buf[1] = (byte)payload.Length;
        payload.CopyTo(buf.AsSpan(2));
        return buf;
    }

    public static byte[] SerializeResetVideo()
        => new[] { (byte)ScrcpyControlMessageType.ResetVideo };

    /// <summary>
    /// Mirrors Genymobile/scrcpy sc_control_msg_is_droppable: never drop DOWN/UP/KEY/POWER/RESET messages
    /// to prevent stuck inputs or inconsistent device state under burst load.
    /// </summary>
    public static bool IsDroppable(ReadOnlySpan<byte> serializedMessage)
    {
        if (serializedMessage.Length < 2)
        {
            return false;
        }

        var type = (ScrcpyControlMessageType)serializedMessage[0];
        if (type == ScrcpyControlMessageType.InjectTouchEvent)
        {
            var action = (AndroidMotionAction)serializedMessage[1];
            return action is AndroidMotionAction.Move or AndroidMotionAction.HoverMove;
        }

        return type == ScrcpyControlMessageType.InjectScrollEvent;
    }

    public static ushort FloatToU16FixedPoint(float value)
    {
        var clamped = Math.Clamp(value, 0.0f, 1.0f);
        var scaled = (uint)(clamped * 65536.0f);
        return scaled >= 0xFFFF ? (ushort)0xFFFF : (ushort)scaled;
    }

    public static short FloatToI16FixedPoint(float value)
    {
        var clamped = Math.Clamp(value, -1.0f, 1.0f);
        var scaled = (int)(clamped * 32768.0f);
        if (scaled >= 0x7FFF) return 0x7FFF;
        if (scaled < -0x8000) return -0x8000;
        return (short)scaled;
    }

    private static void WritePosition(Span<byte> dest, int x, int y, ushort screenWidth, ushort screenHeight)
    {
        BinaryPrimitives.WriteInt32BigEndian(dest[..4], x);
        BinaryPrimitives.WriteInt32BigEndian(dest.Slice(4, 4), y);
        BinaryPrimitives.WriteUInt16BigEndian(dest.Slice(8, 2), screenWidth);
        BinaryPrimitives.WriteUInt16BigEndian(dest.Slice(10, 2), screenHeight);
    }

    /// <summary>
    /// Truncates UTF-8 output strictly at a rune boundary so multi-byte sequences are never split.
    /// </summary>
    public static byte[] EncodeUtf8Truncated(string text, int maxBytes)
    {
        var raw = Encoding.UTF8.GetBytes(text);
        if (raw.Length <= maxBytes)
        {
            return raw;
        }

        var len = maxBytes;
        while (len > 0 && (raw[len] & 0xC0) == 0x80)
        {
            len--;
        }

        return raw[..len];
    }
}

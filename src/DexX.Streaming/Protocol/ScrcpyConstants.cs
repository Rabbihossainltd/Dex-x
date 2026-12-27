namespace DexX.Streaming.Protocol;

/// <summary>
/// Wire-protocol constants verified against Genymobile/scrcpy tags v3.1 and v5.2 (Android 17 + Virtual Display Desktop Mode).
/// </summary>
public static class ScrcpyConstants
{
    public const string ProtocolVersion = "3.1";
    public const string ProtocolVersionV52 = "5.2";
    public const string RemoteServerJarPath = "/data/local/tmp/scrcpy-server.jar";
    public const int DeviceNameFieldLength = 64;
    public const int PacketHeaderSize = 12;
    public const int ControlMsgMaxSize = 1 << 18; // 256 KiB
    public const int InjectTextMaxLength = 300;
    public const int ClipboardTextMaxLength = ControlMsgMaxSize - 14;

    // v3.x packet flags
    public const ulong PacketFlagConfig = 1UL << 63;
    public const ulong PacketFlagKeyFrame = 1UL << 62;
    public const ulong PacketPtsMask = PacketFlagKeyFrame - 1;

    // v5.x packet flags (shifted by 1 bit to make room for PACKET_FLAG_SESSION)
    public const ulong V5PacketFlagSession = 1UL << 63;
    public const ulong V5PacketFlagConfig = 1UL << 62;
    public const ulong V5PacketFlagKeyFrame = 1UL << 61;
    public const ulong V5PacketPtsMask = V5PacketFlagKeyFrame - 1;

    public static bool IsV5OrLater(string? version)
        => !string.IsNullOrWhiteSpace(version) && int.TryParse(version.Split('.')[0], out var major) && major >= 5;

    // Video codec fourcc IDs (big-endian ASCII)
    public const uint CodecIdDisabled = 0x00000000;
    public const uint CodecIdConfigError = 0x00000001;
    public const uint CodecIdH264 = 0x68323634; // "h264"
    public const uint CodecIdH265 = 0x68323635; // "h265"
    public const uint CodecIdAv1  = 0x00617631; // "av1"

    // Audio codec fourcc IDs
    public const uint CodecIdOpus = 0x6F707573; // "opus"
    public const uint CodecIdAac  = 0x00616163; // "aac"
    public const uint CodecIdFlac = 0x666C6163; // "flac"
    public const uint CodecIdRaw  = 0x00726177; // "raw"

    // Well-known virtual pointer IDs
    public const ulong PointerIdMouse = unchecked((ulong)-1L);
    public const ulong PointerIdGenericFinger = unchecked((ulong)-2L);
    public const ulong PointerIdVirtualFinger = unchecked((ulong)-3L);

    public static string CodecIdToName(uint codecId) => codecId switch
    {
        CodecIdH264 => "h264",
        CodecIdH265 => "h265",
        CodecIdAv1 => "av1",
        CodecIdOpus => "opus",
        CodecIdAac => "aac",
        CodecIdFlac => "flac",
        CodecIdRaw => "raw",
        CodecIdDisabled => "disabled",
        CodecIdConfigError => "error",
        _ => $"unknown(0x{codecId:X8})"
    };
}

public enum ScrcpyControlMessageType : byte
{
    InjectKeycode = 0,
    InjectText = 1,
    InjectTouchEvent = 2,
    InjectScrollEvent = 3,
    BackOrScreenOn = 4,
    ExpandNotificationPanel = 5,
    ExpandSettingsPanel = 6,
    CollapsePanels = 7,
    GetClipboard = 8,
    SetClipboard = 9,
    SetDisplayPower = 10,
    RotateDevice = 11,
    UhidCreate = 12,
    UhidInput = 13,
    UhidDestroy = 14,
    OpenHardKeyboardSettings = 15,
    StartApp = 16,
    ResetVideo = 17
}

public enum ScrcpyDeviceMessageType : byte
{
    Clipboard = 0,
    AckClipboard = 1,
    UhidOutput = 2
}

public enum ScrcpyCopyKey : byte
{
    None = 0,
    Copy = 1,
    Cut = 2
}

public enum AndroidKeyAction : byte
{
    Down = 0,
    Up = 1,
    Multiple = 2
}

public enum AndroidMotionAction : byte
{
    Down = 0,
    Up = 1,
    Move = 2,
    Cancel = 3,
    Outside = 4,
    PointerDown = 5,
    PointerUp = 6,
    HoverMove = 7,
    Scroll = 8,
    HoverEnter = 9,
    HoverExit = 10,
    ButtonPress = 11,
    ButtonRelease = 12
}

[Flags]
public enum AndroidMotionButtons : uint
{
    None = 0,
    Primary = 1 << 0,
    Secondary = 1 << 1,
    Tertiary = 1 << 2,
    Back = 1 << 3,
    Forward = 1 << 4
}

[Flags]
public enum AndroidMetaState : uint
{
    None = 0,
    ShiftOn = 0x01,
    AltOn = 0x02,
    SymOn = 0x04,
    FunctionOn = 0x08,
    AltLeftOn = 0x10,
    AltRightOn = 0x20,
    ShiftLeftOn = 0x40,
    ShiftRightOn = 0x80,
    CtrlOn = 0x1000,
    CtrlLeftOn = 0x2000,
    CtrlRightOn = 0x4000,
    MetaOn = 0x10000,
    MetaLeftOn = 0x20000,
    MetaRightOn = 0x40000,
    CapsLockOn = 0x100000,
    NumLockOn = 0x200000,
    ScrollLockOn = 0x400000
}

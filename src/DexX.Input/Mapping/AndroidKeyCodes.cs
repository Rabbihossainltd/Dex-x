namespace DexX.Input.Mapping;

/// <summary>
/// Official Android AKEYCODE_* values for forwarding physical keyboard events.
/// </summary>
public static class AndroidKeyCodes
{
    public const int Home = 3;
    public const int Back = 4;
    public const int DpadUp = 19;
    public const int DpadDown = 20;
    public const int DpadLeft = 21;
    public const int DpadRight = 22;
    public const int VolumeUp = 24;
    public const int VolumeDown = 25;
    public const int Power = 26;
    public const int Tab = 61;
    public const int Space = 62;
    public const int Enter = 66;
    public const int Delete = 67; // Backspace on Android
    public const int ForwardDelete = 112;
    public const int Escape = 111;
    public const int ShiftLeft = 59;
    public const int ShiftRight = 60;
    public const int CtrlLeft = 113;
    public const int CtrlRight = 114;
    public const int AltLeft = 57;
    public const int AltRight = 58;
    public const int CapsLock = 115;
    public const int AppSwitch = 187; // Recents

    private static readonly IReadOnlyDictionary<string, int> BindingToAndroidKey =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Key.A"] = 29, ["Key.B"] = 30, ["Key.C"] = 31, ["Key.D"] = 32, ["Key.E"] = 33,
            ["Key.F"] = 34, ["Key.G"] = 35, ["Key.H"] = 36, ["Key.I"] = 37, ["Key.J"] = 38,
            ["Key.K"] = 39, ["Key.L"] = 40, ["Key.M"] = 41, ["Key.N"] = 42, ["Key.O"] = 43,
            ["Key.P"] = 44, ["Key.Q"] = 45, ["Key.R"] = 46, ["Key.S"] = 47, ["Key.T"] = 48,
            ["Key.U"] = 49, ["Key.V"] = 50, ["Key.W"] = 51, ["Key.X"] = 52, ["Key.Y"] = 53,
            ["Key.Z"] = 54,
            ["Key.D0"] = 7, ["Key.D1"] = 8, ["Key.D2"] = 9, ["Key.D3"] = 10, ["Key.D4"] = 11,
            ["Key.D5"] = 12, ["Key.D6"] = 13, ["Key.D7"] = 14, ["Key.D8"] = 15, ["Key.D9"] = 16,
            ["Key.Space"] = Space,
            ["Key.Enter"] = Enter,
            ["Key.Return"] = Enter,
            ["Key.Tab"] = Tab,
            ["Key.Back"] = Delete,
            ["Key.Delete"] = ForwardDelete,
            ["Key.Escape"] = Escape,
            ["Key.Up"] = DpadUp,
            ["Key.Down"] = DpadDown,
            ["Key.Left"] = DpadLeft,
            ["Key.Right"] = DpadRight,
            ["Key.LeftShift"] = ShiftLeft,
            ["Key.ShiftLeft"] = ShiftLeft,
            ["Key.RightShift"] = ShiftRight,
            ["Key.ShiftRight"] = ShiftRight,
            ["Key.LeftCtrl"] = CtrlLeft,
            ["Key.ControlLeft"] = CtrlLeft,
            ["Key.RightCtrl"] = CtrlRight,
            ["Key.ControlRight"] = CtrlRight,
            ["Key.LeftAlt"] = AltLeft,
            ["Key.AltLeft"] = AltLeft,
            ["Key.RightAlt"] = AltRight,
            ["Key.AltRight"] = AltRight,
            ["Key.CapsLock"] = CapsLock,
            ["Key.Capital"] = CapsLock,
            ["Key.BackSpace"] = Delete,
            ["Key.Home"] = 122,
            ["Key.End"] = 123,
            ["Key.PageUp"] = 92,
            ["Key.Prior"] = 92,
            ["Key.PageDown"] = 93,
            ["Key.Next"] = 93,
            ["Key.Comma"] = 55,
            ["Key.OemComma"] = 55,
            ["Key.Period"] = 56,
            ["Key.OemPeriod"] = 56,
            ["Key.OemMinus"] = 69,
            ["Key.OemPlus"] = 70,
            ["Key.OemQuestion"] = 76,
            ["Key.OemSemicolon"] = 74,
            ["Key.OemQuotes"] = 75,
            ["Key.OemOpenBrackets"] = 71,
            ["Key.OemCloseBrackets"] = 72,
            ["Key.OemPipe"] = 73,
            ["Key.OemTilde"] = 68,
            ["Key.F1"] = 131, ["Key.F2"] = 132, ["Key.F3"] = 133, ["Key.F4"] = 134,
            ["Key.F5"] = 135, ["Key.F6"] = 136, ["Key.F7"] = 137, ["Key.F8"] = 138,
            ["Key.F9"] = 139, ["Key.F10"] = 140, ["Key.F11"] = 141, ["Key.F12"] = 142
        };

    public static bool TryMapBindingToKeyCode(string binding, out int androidKeyCode) =>
        BindingToAndroidKey.TryGetValue(binding, out androidKeyCode);
}

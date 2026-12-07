using System.Runtime.InteropServices;

namespace KubeNavigator.NativeTerminal;

public enum CursorStyle : uint
{
    BlinkingBlock = 0,
    BlinkingBlockDefault = 1,
    SteadyBlock = 2,
    BlinkingUnderline = 3,
    SteadyUnderline = 4,
    BlinkingBar = 5,
    SteadyBar = 6,
}

// Must stay binary-compatible with the native TerminalTheme struct in HwndTerminal.hpp.
[StructLayout(LayoutKind.Sequential)]
public struct TerminalTheme
{
    // Colors are Win32 COLORREF values (0x00BBGGRR).
    public uint DefaultBackground;
    public uint DefaultForeground;
    public uint DefaultSelectionBackground;
    public CursorStyle CursorStyle;

    // The standard VT100 16-color table, in COLORREF format.
    [MarshalAs(UnmanagedType.ByValArray, ArraySubType = UnmanagedType.U4, SizeConst = 16)]
    public uint[] ColorTable;
}

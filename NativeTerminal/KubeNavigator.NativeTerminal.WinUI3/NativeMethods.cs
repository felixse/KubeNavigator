using System;
using System.Runtime.InteropServices;

namespace KubeNavigator.NativeTerminal;

internal static class NativeMethods
{
    public const uint SpiGetWheelScrollLines = 0x0068;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate void ScrollCallback(int viewTop, int viewHeight, int bufferSize);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate void WriteCallback([In, MarshalAs(UnmanagedType.LPWStr)] string data);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate void SwapChainCallback();

    public enum WindowMessage : int
    {
        WM_MOUSEMOVE = 0x0200,
        WM_LBUTTONDOWN = 0x0201,
        WM_LBUTTONUP = 0x0202,
        WM_RBUTTONDOWN = 0x0204,
        WM_RBUTTONUP = 0x0205,
        WM_MBUTTONDOWN = 0x0207,
        WM_MBUTTONUP = 0x0208,
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern IntPtr SendMessageW(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfoW(uint action, uint parameter, out uint value, uint update);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = false)]
    public static extern void CreateCompositionTerminal(IntPtr parent, out IntPtr hwnd, out IntPtr terminal);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern void TerminalSendOutput(IntPtr terminal, string lpdata);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = false)]
    public static extern void TerminalTriggerResize(IntPtr terminal, int width, int height, out TilSize dimensions);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = false)]
    public static extern void TerminalTriggerResizeWithDimension(IntPtr terminal, TilSize dimensions, out TilSize dimensionsInPixels);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = false)]
    public static extern void TerminalCalculateResize(IntPtr terminal, int width, int height, out TilSize dimensions);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern void TerminalRegisterScrollCallback(IntPtr terminal, [MarshalAs(UnmanagedType.FunctionPtr)] ScrollCallback callback);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern void TerminalRegisterWriteCallback(IntPtr terminal, [MarshalAs(UnmanagedType.FunctionPtr)] WriteCallback callback);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern void TerminalRegisterSwapChainCallback(IntPtr terminal, [MarshalAs(UnmanagedType.FunctionPtr)] SwapChainCallback callback);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern IntPtr TerminalGetSwapChainHandle(IntPtr terminal);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern void TerminalUserScroll(IntPtr terminal, int viewTop);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern void TerminalSearch(
        IntPtr terminal,
        string text,
        [MarshalAs(UnmanagedType.I1)] bool executeSearch,
        [MarshalAs(UnmanagedType.I1)] bool goForward
    );

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern void TerminalClearSearch(IntPtr terminal);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    [return: MarshalAs(UnmanagedType.LPWStr)]
    public static extern string TerminalGetSelection(IntPtr terminal);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool TerminalIsSelectionActive(IntPtr terminal);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall)]
    public static extern void DestroyTerminal(IntPtr terminal);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool TerminalSendKeyEvent(IntPtr terminal, ushort vkey, ushort scanCode, ushort flags, [MarshalAs(UnmanagedType.I1)] bool keyDown);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern void TerminalSendCharEvent(IntPtr terminal, char ch, ushort scanCode, ushort flags);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern void TerminalSetTheme(IntPtr terminal, [MarshalAs(UnmanagedType.Struct)] TerminalTheme theme, string fontFamily, short fontSize, int newDpi);

    [DllImport("Microsoft.Terminal.Control.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
    public static extern void TerminalSetFocused(IntPtr terminal, bool focused);

    [StructLayout(LayoutKind.Sequential)]
    public struct TilSize
    {
        public int X;
        public int Y;
    }
}

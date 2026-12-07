using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PointerUpdateKind = Microsoft.UI.Input.PointerUpdateKind;
using VirtualKeyModifiers = Windows.System.VirtualKeyModifiers;

namespace KubeNavigator.NativeTerminal;

// Hosts the Windows Terminal renderer through a XAML SwapChainPanel.
public sealed partial class CompositionTerminalContainer : Grid
{
    private const int UserDefaultDpi = 96;
    private readonly SwapChainPanel _swapChainPanel;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly NativeMethods.SwapChainCallback _swapChainCallback;
    private NativeMethods.ScrollCallback? _scrollCallback;
    private NativeMethods.WriteCallback? _writeCallback;
    private IntPtr _terminal;
    private IntPtr _hiddenHwnd;
    private bool _initialized;
    private bool _focused;
    private Size _terminalControlSize;
    private Size _terminalRendererSize;
    private ITerminalSession? _session;

    public CompositionTerminalContainer()
    {
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _swapChainPanel = new SwapChainPanel
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsTabStop = true,
        };
        Children.Add(_swapChainPanel);

        _swapChainCallback = OnSwapChainChanged;
        IsTabStop = true;
        SizeChanged += OnSizeChanged;
        _swapChainPanel.KeyDown += OnKeyDown;
        _swapChainPanel.KeyUp += OnKeyUp;
        _swapChainPanel.CharacterReceived += OnCharacterReceived;
        GettingFocus += OnGettingFocus;
        LosingFocus += OnLosingFocus;
        _swapChainPanel.PointerPressed += OnPointerPressed;
        _swapChainPanel.PointerMoved += OnPointerMoved;
        _swapChainPanel.PointerReleased += OnPointerReleased;
        _swapChainPanel.Loaded += OnSwapChainPanelLoaded;
        PointerWheelChanged += OnPointerWheelChanged;
    }

    public event EventHandler? TerminalCreated;
    public event EventHandler<(int viewTop, int viewHeight, int bufferSize)>? TerminalScrolled;
    public event EventHandler<int>? UserScrolled;

    public bool AutoResize { get; set; } = true;
    public Size TerminalControlSize
    {
        get => _terminalControlSize;
        set => _terminalControlSize = value;
    }
    public Size TerminalRendererSize => _terminalRendererSize;
    public int Rows { get; private set; }
    public int Columns { get; private set; }
    public IntPtr Hwnd => _hiddenHwnd;
    internal double DpiScale => GetDpiScale();

    public ITerminalSession? Connection
    {
        private get => _session;
        set
        {
            if (_session is not null)
            {
                _session.OnOutputReceived -= OnSessionOutputReceived;
            }

            OnSessionOutputReceived(this, new TerminalOutputEventArgs("\x001bc\x1b]104\x1b\\"));
            var wasNull = _session is null;
            _session = value;
            if (_session is not null)
            {
                if (wasNull)
                {
                    OnSessionOutputReceived(this, new TerminalOutputEventArgs("\x1b[?25h"));
                }

                _session.OnOutputReceived += OnSessionOutputReceived;
                EnsureTerminal();
                _session.Start();
            }
            else
            {
                OnSessionOutputReceived(this, new TerminalOutputEventArgs("\x1b[?25l"));
            }
        }
    }

    internal bool FocusTerminal(FocusState focusState) => _swapChainPanel.Focus(focusState);

    internal void UserScroll(int viewTop)
    {
        if (_terminal != IntPtr.Zero)
        {
            NativeMethods.TerminalUserScroll(_terminal, viewTop);
        }
    }

    internal void Search(string text, bool executeSearch, bool goForward)
    {
        if (_terminal != IntPtr.Zero && !string.IsNullOrEmpty(text))
        {
            NativeMethods.TerminalSearch(_terminal, text, executeSearch, goForward);
        }
    }

    internal void ClearSearch()
    {
        if (_terminal != IntPtr.Zero)
        {
            NativeMethods.TerminalClearSearch(_terminal);
        }
    }

    internal void SetTheme(TerminalTheme theme, string fontFamily, short fontSize)
    {
        EnsureTerminal();
        if (_terminal != IntPtr.Zero)
        {
            NativeMethods.TerminalSetTheme(
                _terminal,
                theme,
                fontFamily,
                fontSize,
                (int)(GetDpiScale() * UserDefaultDpi)
            );
            AttachSwapChain();
        }
    }

    internal string GetSelectedText() =>
        _terminal != IntPtr.Zero && NativeMethods.TerminalIsSelectionActive(_terminal)
            ? NativeMethods.TerminalGetSelection(_terminal)
            : string.Empty;

    internal void Resize(uint rows, uint columns)
    {
        EnsureTerminal();
        if (_terminal == IntPtr.Zero || rows == 0 || columns == 0)
        {
            return;
        }

        NativeMethods.TerminalTriggerResizeWithDimension(
            _terminal,
            new NativeMethods.TilSize { X = (int)columns, Y = (int)rows },
            out var dimensionsInPixels
        );
        Rows = (int)rows;
        Columns = (int)columns;
        _terminalRendererSize = new Size(dimensionsInPixels.X, dimensionsInPixels.Y);
        AttachSwapChain();
        _session?.Resize(rows, columns);
    }

    internal void Resize(Size renderSize)
    {
        EnsureTerminal();
        if (_terminal == IntPtr.Zero || renderSize.Width <= 0 || renderSize.Height <= 0)
        {
            return;
        }

        NativeMethods.TerminalTriggerResize(
            _terminal,
            renderSize.Width,
            renderSize.Height,
            out var dimensions
        );
        Rows = dimensions.Y;
        Columns = dimensions.X;
        _terminalRendererSize = renderSize;
        AttachSwapChain();
        _session?.Resize((uint)Rows, (uint)Columns);
    }

    internal void RaiseResizedIfDrawSpaceIncreased()
    {
        var (columns, rows) = CalculateRowsAndColumns(_terminalControlSize);
        if (Columns < columns || Rows < rows)
        {
            _session?.Resize((uint)rows, (uint)columns);
        }
    }

    private void EnsureTerminal()
    {
        if (_initialized)
        {
            return;
        }

        NativeMethods.CreateCompositionTerminal(IntPtr.Zero, out _hiddenHwnd, out _terminal);
        _scrollCallback = OnScroll;
        _writeCallback = OnWrite;
        NativeMethods.TerminalRegisterScrollCallback(_terminal, _scrollCallback);
        NativeMethods.TerminalRegisterWriteCallback(_terminal, _writeCallback);
        NativeMethods.TerminalRegisterSwapChainCallback(_terminal, _swapChainCallback);
        _initialized = true;
        TerminalCreated?.Invoke(this, EventArgs.Empty);
        AttachSwapChain();
    }

    private void AttachSwapChain()
    {
        if (_terminal == IntPtr.Zero)
        {
            return;
        }

        var handle = NativeMethods.TerminalGetSwapChainHandle(_terminal);
        if (handle == IntPtr.Zero)
        {
            return;
        }

        if (_swapChainPanel.XamlRoot is null)
        {
            return;
        }

        var iid = new Guid("88FD8248-10DA-4810-BB4C-010DD27FAEA9");
        using var inspectable = WinRT.MarshalInspectable<SwapChainPanel>.CreateMarshaler(
            _swapChainPanel,
            true
        );
        using var nativePanel = inspectable.As(iid);
        SetSwapChainHandle(nativePanel.ThisPtr, handle);
    }

    private static unsafe void SetSwapChainHandle(IntPtr nativePanel, IntPtr swapChainHandle)
    {
        if (nativePanel == IntPtr.Zero)
        {
            return;
        }

        var vtable = *(IntPtr**)nativePanel;
        // ISwapChainPanelNative2 inherits SetSwapChain from ISwapChainPanelNative.
        var setSwapChainHandle = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtable[4];
        Marshal.ThrowExceptionForHR(setSwapChainHandle(nativePanel, swapChainHandle));
    }

    private void OnSwapChainChanged()
    {
        _dispatcherQueue.TryEnqueue(AttachSwapChain);
    }

    private void OnSwapChainPanelLoaded(object sender, RoutedEventArgs e) => AttachSwapChain();

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var scale = GetDpiScale();
        _terminalControlSize = new Size(
            Math.Max(0, (int)(e.NewSize.Width * scale)),
            Math.Max(0, (int)(e.NewSize.Height * scale))
        );
        if (AutoResize && _terminalControlSize.Width > 0 && _terminalControlSize.Height > 0)
        {
            Resize(_terminalControlSize);
        }
    }

    private void OnGettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (!_focused)
        {
            _focused = true;
            if (_terminal != IntPtr.Zero)
            {
                NativeMethods.TerminalSetFocused(_terminal, true);
            }
        }
    }

    private void OnLosingFocus(UIElement sender, LosingFocusEventArgs args)
    {
        _focused = false;
        if (_terminal != IntPtr.Zero)
        {
            NativeMethods.TerminalSetFocused(_terminal, false);
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_terminal == IntPtr.Zero)
        {
            return;
        }

        e.Handled = NativeMethods.TerminalSendKeyEvent(_terminal, (ushort)e.Key, 0, 0, true);
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (_terminal == IntPtr.Zero)
        {
            return;
        }

        e.Handled = NativeMethods.TerminalSendKeyEvent(_terminal, (ushort)e.Key, 0, 0, false);
    }

    private void OnCharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        if (_terminal == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.TerminalSendCharEvent(_terminal, e.Character, 0, 0);
        e.Handled = true;
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        FocusTerminal(FocusState.Pointer);
        _swapChainPanel.CapturePointer(e.Pointer);
        ForwardPointerMessage(e);
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e) =>
        ForwardPointerMessage(e, NativeMethods.WindowMessage.WM_MOUSEMOVE);

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        ForwardPointerMessage(e);
        _swapChainPanel.ReleasePointerCapture(e.Pointer);
    }

    private void ForwardPointerMessage(
        PointerRoutedEventArgs e,
        NativeMethods.WindowMessage? message = null
    )
    {
        if (_hiddenHwnd == IntPtr.Zero)
        {
            return;
        }

        var point = e.GetCurrentPoint(_swapChainPanel);
        message ??= point.Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed => NativeMethods.WindowMessage.WM_LBUTTONDOWN,
            PointerUpdateKind.LeftButtonReleased => NativeMethods.WindowMessage.WM_LBUTTONUP,
            PointerUpdateKind.RightButtonPressed => NativeMethods.WindowMessage.WM_RBUTTONDOWN,
            PointerUpdateKind.RightButtonReleased => NativeMethods.WindowMessage.WM_RBUTTONUP,
            PointerUpdateKind.MiddleButtonPressed => NativeMethods.WindowMessage.WM_MBUTTONDOWN,
            PointerUpdateKind.MiddleButtonReleased => NativeMethods.WindowMessage.WM_MBUTTONUP,
            _ => null,
        };
        if (message is null)
        {
            return;
        }

        var scale = GetDpiScale();
        var x = (int)Math.Round(point.Position.X * scale);
        var y = (int)Math.Round(point.Position.Y * scale);
        var lParam = new IntPtr((y << 16) | (x & 0xffff));
        uint wParam = 0;
        if (point.Properties.IsLeftButtonPressed)
        {
            wParam |= 0x0001;
        }
        if (point.Properties.IsRightButtonPressed)
        {
            wParam |= 0x0002;
        }
        if (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift))
        {
            wParam |= 0x0004;
        }
        if (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control))
        {
            wParam |= 0x0008;
        }
        if (point.Properties.IsMiddleButtonPressed)
        {
            wParam |= 0x0010;
        }

        NativeMethods.SendMessageW(_hiddenHwnd, (uint)message.Value, new UIntPtr(wParam), lParam);
        e.Handled = true;
    }

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta;
        UserScrolled?.Invoke(this, delta);
        e.Handled = true;
    }

    private void OnSessionOutputReceived(object? sender, TerminalOutputEventArgs e)
    {
        if (_terminal != IntPtr.Zero && !string.IsNullOrEmpty(e.Data))
        {
            NativeMethods.TerminalSendOutput(_terminal, e.Data);
        }
    }

    private void OnScroll(int viewTop, int viewHeight, int bufferSize) =>
        TerminalScrolled?.Invoke(this, (viewTop, viewHeight, bufferSize));

    private void OnWrite(string data) => _session?.WriteInput(data);

    private double GetDpiScale() => XamlRoot?.RasterizationScale ?? 1.0;

    private (int columns, int rows) CalculateRowsAndColumns(Size size)
    {
        if (_terminal == IntPtr.Zero || size.Width <= 0 || size.Height <= 0)
        {
            return (0, 0);
        }

        NativeMethods.TerminalCalculateResize(
            _terminal,
            size.Width,
            size.Height,
            out var dimensions
        );
        return (dimensions.X, dimensions.Y);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _dispatcherQueue.TryEnqueue(EnsureTerminal);
    }

    protected override void OnDisconnectVisualChildren()
    {
        if (_terminal != IntPtr.Zero)
        {
            NativeMethods.DestroyTerminal(_terminal);
            _terminal = IntPtr.Zero;
            _hiddenHwnd = IntPtr.Zero;
            _initialized = false;
        }
        base.OnDisconnectVisualChildren();
    }
}

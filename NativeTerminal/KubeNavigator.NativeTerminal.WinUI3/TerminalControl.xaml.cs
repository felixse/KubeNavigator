using KubeNavigator.NativeTerminal;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.Drawing;
using System.Threading;
using Task = System.Threading.Tasks.Task;
using UIColor = Windows.UI.Color;

namespace KubeNavigator.NativeTerminal;

// A control that can receive and render standard VT100 sequences via the hosted Windows Terminal renderer.
public partial class TerminalControl : UserControl
{
    private static int? _scrollLines;

    private readonly CompositionTerminalContainer _termContainer;
    private int _accumulatedDelta;
    private bool _focusRequested;
    private bool _focusRequestQueued;
    private TerminalTheme? _pendingTheme;
    private string? _pendingFontFamily;
    private short _pendingFontSize;

    public TerminalControl()
    {
        InitializeComponent();
        _termContainer = new CompositionTerminalContainer();
        termContainerHost.Children.Add(_termContainer);
        Init();
    }

    public int Rows => _termContainer.Rows;

    public int Columns => _termContainer.Columns;

    public bool AutoResize
    {
        get => _termContainer.AutoResize;
        set => _termContainer.AutoResize = value;
    }

    public ITerminalSession Connection
    {
        set => _termContainer.Connection = value;
    }

    public double DPIScale => _termContainer.DpiScale;

    // Rendered scrollback extent in rows, updated whenever the terminal reports a scroll. Callers can use
    // these together with ScrollToRow to jump the viewport to a specific row, e.g. for a text search feature.
    public int BufferSize { get; private set; }

    public int ViewportHeight { get; private set; }

    private static int ScrollLines
    {
        get
        {
            if (_scrollLines == null)
            {
                if (!NativeMethods.SystemParametersInfoW(NativeMethods.SpiGetWheelScrollLines, 0, out var scrollLines, 0))
                {
                    throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastPInvokeError());
                }
                _scrollLines = (int)scrollLines;
            }
            return _scrollLines.Value;
        }
    }

    private Size TerminalRendererSize => _termContainer.TerminalRendererSize;

    public void FocusTerminal()
    {
        _focusRequested = true;
        RequestTerminalFocus();
    }

    // Sets the theme for the terminal, including font family, size, and colors.
    // externalBackground is used for the control background when the terminal window is smaller than its host.
    public void SetTheme(TerminalTheme theme, string fontFamily, short fontSize, Color externalBackground = default)
    {
        _pendingTheme = theme;
        _pendingFontFamily = fontFamily;
        _pendingFontSize = fontSize;

        if (_termContainer.Hwnd != 0)
        {
            ApplyPendingTheme();
        }

        if (externalBackground != default)
        {
            Background = new SolidColorBrush(FromDrawingColor(externalBackground));
        }
    }

    public string GetSelectedText()
    {
        return _termContainer.GetSelectedText();
    }

    // Scrolls the viewport so that the given row (0-based, oldest row first) is visible.
    public void ScrollToRow(int row)
    {
        _termContainer.UserScroll(row);
    }

    public void Search(string text, bool executeSearch, bool goForward)
    {
        _termContainer.Search(text, executeSearch, goForward);
    }

    public void ClearSearch()
    {
        _termContainer.ClearSearch();
    }

    public async Task ResizeAsync(uint rows, uint columns, CancellationToken cancellationToken)
    {
        _termContainer.Resize(rows, columns);

#pragma warning disable VSTHRD001 // Avoid legacy thread switching APIs
        await RunAsync(new Action(delegate
        {
            terminalGrid.Margin = CalculateMargins();
        }));
#pragma warning restore VSTHRD001 // Avoid legacy thread switching APIs
    }

    public (int rows, int columns) TriggerResize(Size rendersize)
    {
        rendersize.Width = (int)(DPIScale * rendersize.Width);
        rendersize.Height = (int)(DPIScale * rendersize.Height);

        if (rendersize.Width == 0 || rendersize.Height == 0)
        {
            return (0, 0);
        }

        _termContainer.Resize(rendersize);

        return (Rows, Columns);
    }

    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new TermControlAutomationPeer(this);
    }

    private void TerminalControl_GettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (!ReferenceEquals(args.NewFocusedElement, this))
        {
            return;
        }

        args.Cancel = true;
        _focusRequested = true;
        RequestTerminalFocus();
    }

    private void Init()
    {
        _termContainer.TerminalCreated += TerminalContainer_TerminalCreated;
        _termContainer.TerminalScrolled += TermControl_TerminalScrolled;
        _termContainer.UserScrolled += TermControl_UserScrolled;
        scrollbar.Scroll += Scrollbar_Scroll;

        SizeChanged += TerminalControl_SizeChanged;

        PointerWheelChanged += MouseWheelChanged;

        RegisterPropertyChangedCallback(VisibilityProperty, OnVisibleChanged);
        IsTabStop = true;
        GettingFocus += TerminalControl_GettingFocus;
    }

    private void OnVisibleChanged(DependencyObject sender, DependencyProperty dp)
    {
        _termContainer.Visibility = Visibility;
    }

    private void MouseWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var delta = e.GetCurrentPoint(this)?.Properties.MouseWheelDelta;
        if (delta == null)
        {
            return;
        }
        TermControl_UserScrolled(sender, delta.Value);
    }

    private void RequestTerminalFocus()
    {
        if (_focusRequestQueued)
        {
            return;
        }

        _focusRequestQueued = DispatcherQueue.TryEnqueue(() =>
        {
            _focusRequestQueued = false;
            TryApplyDeferredFocus();
        });
    }

    private UIColor FromDrawingColor(Color color) => UIColor.FromArgb(color.A, color.R, color.G, color.B);

    private void ApplyPendingTheme()
    {
        if (_pendingTheme is TerminalTheme theme && _pendingFontFamily is not null)
        {
            _termContainer.SetTheme(theme, _pendingFontFamily, _pendingFontSize);
        }
    }

    private void TerminalContainer_TerminalCreated(object? sender, EventArgs e)
    {
        ApplyPendingTheme();
        if (_focusRequested)
        {
            RequestTerminalFocus();
        }
    }

    private void TryApplyDeferredFocus()
    {
        if (_termContainer.Hwnd == 0 || _termContainer.XamlRoot is null || !_focusRequested)
        {
            return;
        }

        _focusRequested = !_termContainer.FocusTerminal(FocusState.Programmatic);
    }

    private Task RunAsync(Action action)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            action();
            return Task.CompletedTask;
        }

        var completion = new System.Threading.Tasks.TaskCompletionSource(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        }))
        {
            completion.SetException(new InvalidOperationException("The dispatcher queue is shutting down."));
        }

        return completion.Task;
    }

    private void TerminalControl_SizeChanged(object sender, SizeChangedEventArgs sizeInfo)
    {
        var newSizeWidth = (sizeInfo.NewSize.Width - scrollbar.ActualWidth) * DPIScale;
        newSizeWidth = newSizeWidth < 0 ? 0 : newSizeWidth;

        var newSizeHeight = sizeInfo.NewSize.Height * DPIScale;
        newSizeHeight = newSizeHeight < 0 ? 0 : newSizeHeight;

        _termContainer.TerminalControlSize = new Size
        {
            Width = (int)newSizeWidth,
            Height = (int)newSizeHeight,
        };

        if (!AutoResize)
        {
            // The renderer won't resize on its own, so we compute the margin that fills the remaining space.
            terminalGrid.Margin = CalculateMargins(new Size((int)sizeInfo.NewSize.Width, (int)sizeInfo.NewSize.Height));

            // Margins suppress resize events, so we still need to check manually whether more space became available.
            _termContainer.RaiseResizedIfDrawSpaceIncreased();
        }
    }

    private Thickness CalculateMargins(Size controlSize = default)
    {
        double width = 0, height = 0;

        if (controlSize == default)
        {
            controlSize = new Size
            {
                Width = (int)terminalUserControl.ActualWidth,
                Height = (int)terminalUserControl.ActualHeight,
            };
        }

        // During initialization the renderer size is 0 and it draws on all available space, so no margin is needed until resized.
        if (TerminalRendererSize.Width != 0)
        {
            width = controlSize.Width - (TerminalRendererSize.Width / DPIScale);
        }

        if (TerminalRendererSize.Height != 0)
        {
            height = controlSize.Height - (TerminalRendererSize.Height / DPIScale);
        }

        width -= scrollbar.ActualWidth;

        width = width < 0 ? 0 : width;
        height = height < 0 ? 0 : height;

        return new Thickness(0, 0, width, height);
    }

    private async void TermControl_UserScrolled(object? sender, int delta)
    {
        var lineDelta = 120 / ScrollLines;
        _accumulatedDelta += delta;

        if (_accumulatedDelta < lineDelta && _accumulatedDelta > -lineDelta)
        {
            return;
        }

        await RunAsync(() =>
        {
            var lines = -_accumulatedDelta / lineDelta;
            scrollbar.Value += lines;
            _accumulatedDelta = 0;

            _termContainer.UserScroll((int)scrollbar.Value);
        });
    }

    private async void TermControl_TerminalScrolled(object? sender, (int viewTop, int viewHeight, int bufferSize) e)
    {
        await RunAsync(() =>
        {
            scrollbar.Minimum = 0;
            scrollbar.Maximum = e.bufferSize - e.viewHeight;
            scrollbar.Value = e.viewTop;
            scrollbar.ViewportSize = e.viewHeight;
            BufferSize = e.bufferSize;
            ViewportHeight = e.viewHeight;
        });
    }

    private void Scrollbar_Scroll(object sender, Microsoft.UI.Xaml.Controls.Primitives.ScrollEventArgs e)
    {
        var viewTop = (int)e.NewValue;
        _termContainer.UserScroll(viewTop);
    }

    private partial class TermControlAutomationPeer : FrameworkElementAutomationPeer
    {
        public TermControlAutomationPeer(UserControl owner)
            : base(owner)
        {
        }

        protected override bool IsContentElementCore()
        {
            return false;
        }

        protected override bool IsControlElementCore()
        {
            return false;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using DrawingColor = System.Drawing.Color;
using KubeNavigator.Models;
using KubeNavigator.Models.TerminalMessages;
using KubeNavigator.NativeTerminal;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace KubeNavigator.Views;

public sealed partial class TerminalView : UserControl
{
    private readonly object _outputLock = new();
    private readonly Queue<string> _pendingOutput = new();
    private int _pendingOutputLength;
    private bool _outputFlushQueued;
    private string? _activeSearchText;
    private NativeTerminalConnection? _nativeConnection;
    private TerminalControl? _nativeTerminal;

    public TerminalView()
    {
        InitializeComponent();
    }

    public event EventHandler? OnInitialized;

    public event EventHandler<string>? OnTextReceived;

    public event EventHandler<TerminalSize>? OnSizeChanged;

    public bool IsReadOnly
    {
        get { return (bool)GetValue(IsReadOnlyProperty); }
        set { SetValue(IsReadOnlyProperty, value); }
    }

    public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.Register(
        nameof(IsReadOnly),
        typeof(bool),
        typeof(TerminalView),
        new PropertyMetadata(false)
    );

    public void Write(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        lock (_outputLock)
        {
            _pendingOutput.Enqueue(text);
            _pendingOutputLength += text.Length;

            if (_outputFlushQueued)
            {
                return;
            }

            _outputFlushQueued = true;
        }

        DispatcherQueue.TryEnqueue(FlushPendingOutput);
    }

    private void FlushPendingOutput()
    {
        const int maxBatchLength = 64 * 1024;
        var batch = new StringBuilder(Math.Min(maxBatchLength, _pendingOutputLength));

        lock (_outputLock)
        {
            while (_pendingOutput.Count > 0 && batch.Length < maxBatchLength)
            {
                var next = _pendingOutput.Dequeue();
                batch.Append(next);
                _pendingOutputLength -= next.Length;
            }
        }

        _nativeConnection?.WriteOutput(batch.ToString());
        if (!string.IsNullOrEmpty(_activeSearchText))
        {
            _nativeTerminal?.Search(_activeSearchText, executeSearch: false, goForward: true);
        }

        lock (_outputLock)
        {
            if (_pendingOutputLength == 0)
            {
                _outputFlushQueued = false;
                return;
            }
        }

        DispatcherQueue.TryEnqueue(FlushPendingOutput);
    }

    public void Clear()
    {
        _activeSearchText = null;
        DispatcherQueue.TryEnqueue(() =>
        {
            _nativeTerminal?.ClearSearch();
            _nativeConnection?.WriteOutput("\x1b[H\x1b[2J\x1b[3J");
        });
    }

    public void Search(string? text)
    {
        if (_nativeTerminal is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            _activeSearchText = null;
            _nativeTerminal.ClearSearch();
            return;
        }

        _activeSearchText = text;
        _nativeTerminal.Search(text, executeSearch: false, goForward: true);
    }

    public void SearchNext(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            _activeSearchText = text;
            _nativeTerminal?.Search(text, executeSearch: true, goForward: true);
        }
    }

    public void SearchPrevious(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            _activeSearchText = text;
            _nativeTerminal?.Search(text, executeSearch: true, goForward: false);
        }
    }

    public void SendMessage(OutgoingMessage message)
    {
        if (message is InitializeTerminal initialize)
        {
            if (_nativeConnection is not null)
            {
                _nativeConnection.IsReadOnly = initialize.ReadOnly;
            }
            ApplyNativeTheme(initialize.Theme);
        }
        else if (message is ThemeChanged themeChanged)
        {
            ApplyNativeTheme(themeChanged.Theme);
        }
    }

    public void Close()
    {
        if (_nativeTerminal is not null)
        {
            _nativeTerminal.Connection = null!;
        }
        _nativeConnection?.Close();
        _nativeConnection = null;
    }

    private void UserControl_Loaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (_nativeTerminal is null)
        {
            InitializeNativeTerminal();
        }
        else
        {
            _nativeTerminal.Visibility = Visibility.Visible;
        }

        if (!IsReadOnly)
        {
            DispatcherQueue.TryEnqueue(FocusTerminal);
        }
    }

    private void UserControl_Unloaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (_nativeTerminal is not null)
        {
            _nativeTerminal.Visibility = Visibility.Collapsed;
        }
    }

    private void InitializeNativeTerminal()
    {
        if (_nativeTerminal is not null)
        {
            return;
        }

        _nativeTerminal = new TerminalControl
        {
            Margin = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Visible,
        };
        RootGrid.Children.Add(_nativeTerminal);

        _nativeConnection = new NativeTerminalConnection(
            () => OnInitialized?.Invoke(this, EventArgs.Empty),
            text => OnTextReceived?.Invoke(this, text),
            size => OnSizeChanged?.Invoke(this, size)
        )
        {
            IsReadOnly = IsReadOnly,
        };
        _nativeTerminal.AutoResize = true;
        _nativeTerminal.Connection = _nativeConnection;
    }

    public void FocusTerminal()
    {
        _nativeTerminal?.FocusTerminal();
    }

    private void ApplyNativeTheme(string themeName)
    {
        var dark = string.Equals(themeName, "dark", StringComparison.OrdinalIgnoreCase);
        var background = GetTerminalBackgroundColor(dark);
        var theme = CreateNativeTheme(dark, background);

        // The adapter only applies the values it receives; theme selection and defaults remain app-owned.
        DispatcherQueue.TryEnqueue(() =>
        {
            _nativeTerminal?.SetTheme(theme, "Cascadia Code", 12, background);
        });
    }

    private DrawingColor GetTerminalBackgroundColor(bool dark)
    {
        if (RootGrid.Background is Microsoft.UI.Xaml.Media.SolidColorBrush brush && brush.Color.A != 0)
        {
            return DrawingColor.FromArgb(brush.Color.R, brush.Color.G, brush.Color.B);
        }

        return dark
            ? DrawingColor.FromArgb(32, 32, 32)
            : DrawingColor.FromArgb(243, 243, 243);
    }

    private static TerminalTheme CreateNativeTheme(bool dark, DrawingColor background)
    {
        uint[] colors = dark
            ?
            [
                ColorRef(0x000000), ColorRef(0xcd3131), ColorRef(0x0dbc79), ColorRef(0xe5e510),
                ColorRef(0x2472c8), ColorRef(0xbc3fbc), ColorRef(0x11a8cd), ColorRef(0xe5e5e5),
                ColorRef(0x666666), ColorRef(0xf14c4c), ColorRef(0x23d18b), ColorRef(0xf5f543),
                ColorRef(0x3b8eea), ColorRef(0xd670d6), ColorRef(0x29b8db), ColorRef(0xe5e5e5),
            ]
            :
            [
                ColorRef(0x000000), ColorRef(0xcd3131), ColorRef(0x107c10), ColorRef(0x949800),
                ColorRef(0x0451a5), ColorRef(0xbc05bc), ColorRef(0x0598bc), ColorRef(0x555555),
                ColorRef(0x666666), ColorRef(0xcd3131), ColorRef(0x14ce14), ColorRef(0xb5ba00),
                ColorRef(0x0451a5), ColorRef(0xbc05bc), ColorRef(0x0598bc), ColorRef(0xa5a5a5),
            ];

        return new TerminalTheme
        {
            DefaultBackground = ColorRef((uint)(background.R << 16 | background.G << 8 | background.B)),
            DefaultForeground = ColorRef(dark ? 0xffffffu : 0x000000u),
            DefaultSelectionBackground = ColorRef(dark ? 0x264f78u : 0xadd6ffu),
            CursorStyle = CursorStyle.BlinkingBar,
            ColorTable = colors,
        };
    }

    private static uint ColorRef(uint rgb) =>
        ((rgb >> 16) & 0xff) | (rgb & 0x00ff00) | ((rgb & 0xff) << 16);
}

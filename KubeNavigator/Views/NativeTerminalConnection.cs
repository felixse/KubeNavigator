using System;
using KubeNavigator.Models;
using KubeNavigator.NativeTerminal;

namespace KubeNavigator.Views;

internal sealed class NativeTerminalConnection : ITerminalSession
{
    private readonly Action _started;
    private readonly Action<string> _inputReceived;
    private readonly Action<TerminalSize> _resized;

    public NativeTerminalConnection(
        Action started,
        Action<string> inputReceived,
        Action<TerminalSize> resized
    )
    {
        _started = started;
        _inputReceived = inputReceived;
        _resized = resized;
    }

    public bool IsReadOnly { get; set; }

    public event EventHandler<TerminalOutputEventArgs>? OnOutputReceived;

    public void Start() => _started();

    public void WriteOutput(string text)
    {
        OnOutputReceived?.Invoke(this, new TerminalOutputEventArgs(text));
    }

    public void WriteInput(string data)
    {
        if (!IsReadOnly)
        {
            _inputReceived(data);
        }
    }

    public void Resize(uint rows, uint columns) =>
        _resized(new TerminalSize { Height = (int)rows, Width = (int)columns });

    public void Close() { }
}

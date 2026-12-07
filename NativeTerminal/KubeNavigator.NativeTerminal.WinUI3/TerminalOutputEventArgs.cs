using System;

namespace KubeNavigator.NativeTerminal;

public class TerminalOutputEventArgs : EventArgs
{
    public TerminalOutputEventArgs(string data)
    {
        Data = data;
    }

    public string Data { get; }
}

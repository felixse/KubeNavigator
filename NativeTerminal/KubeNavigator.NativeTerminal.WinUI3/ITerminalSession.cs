using System;

namespace KubeNavigator.NativeTerminal;

// A connection to a terminal backend (generally a pty/shell process).
public interface ITerminalSession
{
    event EventHandler<TerminalOutputEventArgs> OnOutputReceived;

    void Start();

    void WriteInput(string data);

    void Resize(uint rows, uint columns);

    void Close();
}

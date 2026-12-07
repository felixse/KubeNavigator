namespace KubeNavigator.Models.TerminalMessages;

public class InitializeTerminal : OutgoingMessage
{
    public required string Theme { get; set; }

    public required bool ReadOnly { get; set; }
}


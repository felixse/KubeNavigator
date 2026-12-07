namespace KubeNavigator.Models.TerminalMessages;

public class ThemeChanged : OutgoingMessage
{
    public required string Theme { get; set; }
}


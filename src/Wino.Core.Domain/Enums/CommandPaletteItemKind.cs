namespace Wino.Core.Domain.Enums;

/// <summary>What a command palette row opens or runs. Stored with each usage row.</summary>
public enum CommandPaletteItemKind
{
    Folder,
    Page,
    Setting,
    Action,
    Mode,
    Create,
    Date,
    Assistant
}

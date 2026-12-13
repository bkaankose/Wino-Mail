namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>A value of a choice row: what is stored and what the inline list shows.</summary>
public sealed record CommandPaletteOption(string Value, string Title)
{
    public override string ToString() => Title;
}

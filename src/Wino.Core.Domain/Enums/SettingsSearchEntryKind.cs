namespace Wino.Core.Domain.Enums;

/// <summary>How a settings search entry is used: a page opens, a toggle flips, a choice picks one of its options, an action runs.</summary>
public enum SettingsSearchEntryKind
{
    Page,
    Toggle,
    Choice,
    Action
}

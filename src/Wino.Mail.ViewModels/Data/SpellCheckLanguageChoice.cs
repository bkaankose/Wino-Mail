#nullable enable
using CommunityToolkit.Mvvm.ComponentModel;

namespace Wino.Mail.ViewModels.Data;

/// <summary>One installed spell-check language in the Settings list; the composer checks every selected one.</summary>
public sealed partial class SpellCheckLanguageChoice(string code, string displayName) : ObservableObject
{
    public string Code { get; } = code;

    public string DisplayName { get; } = displayName;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

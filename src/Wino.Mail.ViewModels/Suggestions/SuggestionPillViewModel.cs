#nullable enable
using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>
/// One detail the local model read from typed text, shown as a pill above the box. Turning it on uses the detail;
/// turning it off takes it back.
/// </summary>
public sealed partial class SuggestionPillViewModel : ObservableObject
{
    private readonly Action<SuggestionPillViewModel> _appliedChanged;

    internal SuggestionPillViewModel(SuggestionItem item, Action<SuggestionPillViewModel> appliedChanged)
    {
        Item = item;
        _appliedChanged = appliedChanged;
    }

    /// <summary>The detail as read from the latest text; replaced when more typing moves its words.</summary>
    public SuggestionItem Item { get; internal set; }

    public SuggestionField Field => Item.Field;

    public string Text => Item.ValueText;

    /// <summary>The field and its value ("Due date: Tomorrow, 8:00 PM"), for the tooltip and screen readers.</summary>
    public string Description => $"{Item.Label}: {Item.ValueText}";

    internal bool Matches(SuggestionItem item) => item.Field == Field && string.Equals(item.ValueText, Text, StringComparison.Ordinal);

    [ObservableProperty]
    public partial bool IsApplied { get; set; }

    internal bool IsSilent { get; set; }

    partial void OnIsAppliedChanged(bool value)
    {
        if (!IsSilent)
            _appliedChanged(this);
    }
}

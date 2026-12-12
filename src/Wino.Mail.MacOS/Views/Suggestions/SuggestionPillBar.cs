using System.Collections.Specialized;
using System.ComponentModel;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.ViewModels.Suggestions;

namespace Wino.Mail.MacOS.Views.Suggestions;

/// <summary>
/// The suggestion pills of one box (<see cref="SuggestionPillSet"/>), used by To Do quick add and the quick event popover.
/// The set updates its collection in place, so a pill that stays keeps its view and only inserted pills pop in.
/// The owner sets <see cref="Source"/> to null when its page or popover goes away.
/// </summary>
internal sealed class SuggestionPillBar : WinoPillBar
{
    private SuggestionPillSet? _source;

    public SuggestionPillSet? Source
    {
        get => _source;
        set
        {
            if (ReferenceEquals(_source, value)) return;
            if (_source is not null) _source.Pills.CollectionChanged -= PillsChanged;
            Clear();
            _source = value;
            if (value is null) return;
            value.Pills.CollectionChanged += PillsChanged;
            for (var i = 0; i < value.Pills.Count; i++) Insert(i, CreatePill(value.Pills[i]), animate: false);
        }
    }

    private void PillsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add when e.NewItems is not null:
                for (var i = 0; i < e.NewItems.Count; i++)
                    if (e.NewItems[i] is SuggestionPillViewModel added) Insert(e.NewStartingIndex + i, CreatePill(added), animate: true);
                break;
            case NotifyCollectionChangedAction.Remove when e.OldItems is not null:
                for (var i = 0; i < e.OldItems.Count; i++) RemoveAt(e.OldStartingIndex);
                break;
            case NotifyCollectionChangedAction.Move:
                Move(e.OldStartingIndex, e.NewStartingIndex);
                break;
            default:
                Clear();
                if (_source is { } source)
                    for (var i = 0; i < source.Pills.Count; i++) Insert(i, CreatePill(source.Pills[i]), animate: true);
                break;
        }
    }

    private WinoPill CreatePill(SuggestionPillViewModel model)
    {
        var pill = new WinoPill(model.Text, model.Description) { IsOn = model.IsApplied, Tag = model };
        pill.Clicked += PillClicked;
        model.PropertyChanged += PillPropertyChanged;
        return pill;
    }

    private static void PillClicked(object? sender, EventArgs e)
    {
        if (sender is WinoPill { Tag: SuggestionPillViewModel model }) model.IsApplied = !model.IsApplied;
    }

    private void PillPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SuggestionPillViewModel.IsApplied) || sender is not SuggestionPillViewModel model) return;
        foreach (var pill in Pills)
            if (ReferenceEquals(pill.Tag, model)) pill.IsOn = model.IsApplied;
    }

    protected override void OnPillRemoved(WinoPill pill)
    {
        pill.Clicked -= PillClicked;
        if (pill.Tag is SuggestionPillViewModel model) model.PropertyChanged -= PillPropertyChanged;
        pill.Tag = null;
    }

#if DEBUG
    /// <summary>Debug bridge: lists the pills, or presses pill INDEX as a click does.</summary>
    internal string DebugPills(string[] args)
    {
        if (args.Length > 0 && int.TryParse(args[0], out var index))
        {
            if (index < 0 || index >= Pills.Count) return $"no pill {index} of {Pills.Count}";
            Pills[index].AccessibilityPerformPress();
        }
        return $"hidden={Hidden} " + string.Join(" | ", Pills.Select((pill, i) => $"{i}:{pill.AccessibilityLabel} on={pill.IsOn} frame={pill.Frame}"));
    }

#endif
    protected override void Dispose(bool disposing)
    {
        if (disposing) Source = null;
        base.Dispose(disposing);
    }
}

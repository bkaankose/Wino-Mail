#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Intelligence;

namespace Wino.Mail.ViewModels.Data;

/// <summary>The time sections of a category in the open items panel.</summary>
public enum BriefingOpenItemSectionKind
{
    Overdue,
    Today,
    ThisWeek,
    Later,
    NoDate,
    Recent,
    Older,
}

/// <summary>
/// One time section of the selected category. A closed <see cref="BriefingOpenItemSectionKind.Older"/> section keeps its
/// lines aside and shows only its header.
/// </summary>
public sealed partial class BriefingOpenItemSectionViewModel : ObservableCollection<BriefingOpenItemViewModel>
{
    private List<BriefingOpenItemViewModel> _hidden = [];
    private bool _isExpanded;

    public BriefingOpenItemSectionViewModel(BriefingOpenItemSectionKind kind, bool isExpanded)
    {
        Kind = kind;
        _isExpanded = isExpanded || kind != BriefingOpenItemSectionKind.Older;
        Title = kind switch
        {
            BriefingOpenItemSectionKind.Overdue => Translator.BriefingOpenItems_Overdue,
            BriefingOpenItemSectionKind.Today => Translator.DailyBriefing_Today,
            BriefingOpenItemSectionKind.ThisWeek => Translator.BriefingOpenItems_SectionThisWeek,
            BriefingOpenItemSectionKind.Later => Translator.BriefingOpenItems_SectionLater,
            BriefingOpenItemSectionKind.NoDate => Translator.BriefingOpenItems_SectionNoDate,
            BriefingOpenItemSectionKind.Older => Translator.BriefingOpenItems_SectionOlder,
            _ => string.Empty,
        };
    }

    public BriefingOpenItemSectionKind Kind { get; }

    public string Title { get; }

    public bool HasTitle => Title.Length > 0;

    public bool IsOverdue => Kind == BriefingOpenItemSectionKind.Overdue;

    public bool IsNotOverdue => !IsOverdue;

    public bool IsCollapsible => Kind == BriefingOpenItemSectionKind.Older;

    public bool IsPlain => !IsCollapsible;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (!IsCollapsible || _isExpanded == value)
                return;

            _isExpanded = value;
            if (value)
            {
                foreach (var item in _hidden)
                    Add(item);
                _hidden = [];
            }
            else
            {
                _hidden = [.. this];
                Clear();
            }

            OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsExpanded)));
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(ExpandGlyph)));
        }
    }

    public string ExpandGlyph => WinoIconGlyphs.GetGlyph(IsExpanded ? WinoIconGlyph.ChevronDown : WinoIconGlyph.ChevronRight);

    /// <summary>Brings the section's lines to <paramref name="target"/>, moving rows in place so the list animates only what changed.</summary>
    internal void Update(IReadOnlyList<BriefingOpenItemViewModel> target)
    {
        if (!IsExpanded)
        {
            _hidden = [.. target];
            Clear();
            return;
        }

        var ids = target.Select(static item => item.Id).ToHashSet(StringComparer.Ordinal);
        for (var index = Count - 1; index >= 0; index--)
        {
            if (!ids.Contains(this[index].Id))
                RemoveAt(index);
        }

        for (var index = 0; index < target.Count; index++)
        {
            var wanted = target[index];
            var existing = -1;
            for (var search = index; search < Count; search++)
            {
                if (string.Equals(this[search].Id, wanted.Id, StringComparison.Ordinal))
                {
                    existing = search;
                    break;
                }
            }

            if (existing < 0)
            {
                Insert(index, wanted);
                continue;
            }

            if (existing != index)
                Move(existing, index);

            if (!this[index].LooksLike(wanted))
                this[index] = wanted;
        }
    }

    // A grouped list names each header item by ToString.
    public override string ToString() => Title;
}

/// <summary>One line of the open items panel.</summary>
public sealed partial class BriefingOpenItemViewModel : ObservableObject
{
    public BriefingOpenItemViewModel(BriefingOpenLine line, bool isInTodaySection)
    {
        Line = line;
        Values = [.. line.Values
            .Where(value => line.Action != BriefingLineActionKind.CopyCode || !string.Equals(value.Value, line.Code, StringComparison.Ordinal))
            .Select(static value => new BriefingOpenItemValueViewModel(value))];

        _actionSite = line.ActionSite.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? line.ActionSite[4..] : line.ActionSite;
        DateText = isInTodaySection ? string.Empty : FormatDate(LineDate());

        var detail = IsDone ? Translator.BriefingOpenItems_GroupDone : HasAction ? DateText : string.Empty;
        SubText = HasSender && detail.Length > 0
            ? string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_SenderAndDetail, SenderName, detail)
            : HasSender ? SenderName : detail;
    }

    private readonly string _actionSite;

    public BriefingOpenLine Line { get; }

    public string Id => Line.Id;

    public string Title => Line.Title;

    public string SenderName => Line.SenderName;

    public bool HasSender => Line.SenderName.Length > 0;

    public bool IsNew => Line.IsNew;

    public bool IsDone => Line.Group == BriefingLineGroup.Done;

    public bool IsOpen => !IsDone;

    public bool IsOverdue => Line.IsOverdue;

    /// <summary>The line's action has its own icon on the row. A plain web link is offered only in the row's menu.</summary>
    public bool HasAction => Line.Action is not (BriefingLineActionKind.None or BriefingLineActionKind.OpenLink);

    public bool HasMenuAction => Line.Action != BriefingLineActionKind.None;

    /// <summary>Without an action icon the date sits at the right of the title; with one it moves to the second line.</summary>
    public bool ShowsDateBesideTitle => !HasAction;

    public bool IsNewBesideTitle => IsNew && !HasAction;

    public bool IsNewOnSecondLine => IsNew && HasAction;

    /// <summary>The due date when there is one, else the date of the last mail; in Done the closing date. Empty in the Today section.</summary>
    public string DateText { get; }

    /// <summary>The sender, followed by the date when the row has an action icon, or by Done in the Done category.</summary>
    public string SubText { get; }

    public bool HasSecondLine => SubText.Length > 0 || IsNewOnSecondLine;

    /// <summary>The values to copy from the row's menu: booking codes, invoice numbers and the like.</summary>
    public BriefingOpenItemValueViewModel[] Values { get; }

    /// <summary>The circle's tooltip: Done for To do and Waiting, Dismiss for Good to know, Open again for Done.</summary>
    public string ToggleLabel => Line.Group switch
    {
        BriefingLineGroup.Done => Translator.BriefingOpenItems_Reopen,
        BriefingLineGroup.GoodToKnow => Translator.BriefingOpenItems_Dismiss,
        _ => Translator.BriefingOpenItems_MarkDone,
    };

    public string ToggleGlyph => WinoIconGlyphs.GetGlyph(Line.Group switch
    {
        BriefingLineGroup.Done => WinoIconGlyph.CheckmarkCircleFilled,
        BriefingLineGroup.GoodToKnow => WinoIconGlyph.Dismiss,
        _ => WinoIconGlyph.Circle,
    });

    public double ToggleGlyphSize => Line.Group == BriefingLineGroup.GoodToKnow ? 12 : 16;

    public string ActionLabel => Line.Action switch
    {
        BriefingLineActionKind.Reply => Translator.DailyBriefing_ActionReply,
        BriefingLineActionKind.Pay => Translator.DailyBriefing_ActionPay,
        BriefingLineActionKind.Track => Translator.DailyBriefing_ActionTrackShipment,
        BriefingLineActionKind.CheckIn => Translator.DailyBriefing_ActionCheckIn,
        BriefingLineActionKind.CopyCode => Translator.BriefingOpenItems_CopyCode,
        BriefingLineActionKind.AddToCalendar => Translator.DailyBriefing_ActionAddToCalendar,
        BriefingLineActionKind.OpenLink => Translator.BriefingOpenItems_OpenLink,
        _ => string.Empty,
    };

    /// <summary>The action's name, and for a web action the site it opens.</summary>
    public string ActionToolTip => _actionSite.Length > 0
        ? string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_ActionOnSite, ActionLabel, _actionSite)
        : ActionLabel;

    public string ActionGlyph => Line.Action switch
    {
        BriefingLineActionKind.Reply => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Reply),
        BriefingLineActionKind.Pay => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Payment),
        BriefingLineActionKind.Track => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Package),
        BriefingLineActionKind.CheckIn => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Airplane),
        BriefingLineActionKind.CopyCode => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Copy),
        BriefingLineActionKind.AddToCalendar => WinoIconGlyphs.GetGlyph(WinoIconGlyph.CalendarAdd),
        BriefingLineActionKind.OpenLink => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Link),
        _ => string.Empty,
    };

    /// <summary>The ListView item container reads its automation name from this text.</summary>
    public override string ToString() => AutomationName;

    /// <summary>"[New, ]title, sender, state", joined with the culture's list separator.</summary>
    public string AutomationName
    {
        get
        {
            var parts = new List<string>(4);
            if (IsNew)
                parts.Add(Translator.BriefingOpenItems_NewLine);
            parts.Add(Title);
            if (HasSender)
                parts.Add(SenderName);
            var state = StateText();
            if (state.Length > 0)
                parts.Add(state);

            return string.Join(ListSeparator(), parts);
        }
    }

    private DateTime LineDate()
    {
        if (IsDone)
            return (Line.ClosedUtc ?? Line.LastActivityUtc).ToLocalTime();
        if (Line.Due is { } due)
            return due.ToDateTime(TimeOnly.MinValue);

        return (Line.Mails.Count > 0 ? Line.Mails[^1].TimeUtc : Line.LastActivityUtc).ToLocalTime();
    }

    private string StateText()
    {
        if (IsDone)
            return Translator.BriefingOpenItems_GroupDone;

        if (Line.Due is { } due)
        {
            var dueText = string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_Due, FormatDate(due.ToDateTime(TimeOnly.MinValue)));
            return Line.IsOverdue ? string.Join(ListSeparator(), Translator.BriefingOpenItems_Overdue, dueText) : dueText;
        }

        return Line.IsOverdue ? Translator.BriefingOpenItems_Overdue : FormatDate(LineDate());
    }

    internal bool LooksLike(BriefingOpenItemViewModel other)
        => other.Line.Group == Line.Group
           && other.Line.Title == Line.Title
           && other.Line.SenderName == Line.SenderName
           && other.Line.Due == Line.Due
           && other.Line.IsOverdue == Line.IsOverdue
           && other.Line.IsNew == Line.IsNew
           && other.Line.Action == Line.Action
           && other.Line.ActionSite == Line.ActionSite
           && other.Line.Code == Line.Code
           && other.Line.Mails.Count == Line.Mails.Count
           && other.Line.Values.Count == Line.Values.Count
           && other.DateText == DateText;

    internal static string ListSeparator() => $"{CultureInfo.CurrentCulture.TextInfo.ListSeparator} ";

    internal static string FormatDate(DateTime local)
    {
        var today = DateTime.Today;
        if (local.Date == today)
            return Translator.DailyBriefing_Today;
        if (local.Date == today.AddDays(1))
            return Translator.BriefingOpenItems_Tomorrow;
        if (local.Date == today.AddDays(-1))
            return Translator.DailyBriefing_Yesterday;

        return local.Year == today.Year
            ? local.ToString("M", CultureInfo.CurrentCulture)
            : local.ToString("d", CultureInfo.CurrentCulture);
    }
}

/// <summary>A value to copy from the row's menu.</summary>
public sealed class BriefingOpenItemValueViewModel(BriefingCopyValue value)
{
    public string MenuText { get; } = value.Label switch
    {
        "code" or "signin" => Translator.BriefingOpenItems_CopyCode,
        "tracking" => Translator.BriefingOpenItems_CopyTracking,
        "order" => Translator.BriefingOpenItems_CopyOrder,
        "invoice" => Translator.BriefingOpenItems_CopyInvoice,
        "booking" => Translator.BriefingOpenItems_CopyBooking,
        _ => string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_CopyValue, value.Label),
    };

    public string Value { get; } = value.Value;
}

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
    private const int NoteCount = 3;

    public BriefingOpenItemViewModel(BriefingOpenLine line, bool isInTodaySection)
    {
        Line = line;
        Values = [];
        Notes = [];
        foreach (var value in line.Values)
            Values.Add(new BriefingOpenItemValueViewModel(value));

        var newest = true;
        for (var index = line.Mails.Count - 1; index >= 0 && Notes.Count < NoteCount; index--)
        {
            Notes.Add(new BriefingOpenItemMailViewModel(line.Mails[index], line.SenderName, newest));
            newest = false;
        }

        ActionSite = line.ActionSite.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? line.ActionSite[4..] : line.ActionSite;
        DateText = isInTodaySection ? string.Empty : FormatDate(LineDate());
    }

    public BriefingOpenLine Line { get; }

    public string Id => Line.Id;

    public string Title => Line.Title;

    public string SenderName => Line.SenderName;

    public bool HasSender => Line.SenderName.Length > 0;

    public bool IsNew => Line.IsNew;

    public bool IsDone => Line.Group == BriefingLineGroup.Done;

    public bool IsOpen => !IsDone;

    public bool IsOverdue => Line.IsOverdue;

    public bool HasAction => Line.Action != BriefingLineActionKind.None;

    public bool HasValues => Values.Count > 0;

    public bool HasNotes => Notes.Count > 0;

    /// <summary>The due date when there is one, else the date of the last mail; in Done the closing date. Empty in the Today section.</summary>
    public string DateText { get; }

    /// <summary>The site of a web action without "www.", after the SafeLinks unwrap of the service.</summary>
    public string ActionSite { get; }

    public bool HasActionSite => ActionSite.Length > 0;

    public ObservableCollection<BriefingOpenItemValueViewModel> Values { get; }

    /// <summary>At most three mails of the line, newest first.</summary>
    public ObservableCollection<BriefingOpenItemMailViewModel> Notes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleMaxLines))]
    public partial bool IsExpanded { get; set; }

    public int TitleMaxLines => IsExpanded ? 4 : 2;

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

    /// <summary>The action's tooltip: its full name, and for a web action the site it opens.</summary>
    public string ActionToolTip => ActionSite.Length > 0
        ? string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_ActionOnSite, ActionLabel, ActionSite)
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

    /// <summary>"[New, ]title, sender, state", joined with the culture's list separator.</summary>
    /// <summary>The ListView item container reads its automation name from this text.</summary>
    public override string ToString() => AutomationName;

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
        {
            return Line.ClosedBy switch
            {
                "time" => Translator.BriefingOpenItems_EndedByTime,
                "mail" => Translator.BriefingOpenItems_ClosedByMail,
                "dismissed" => Translator.BriefingOpenItems_Dismiss,
                _ => Translator.BriefingOpenItems_ClosedByYou,
            };
        }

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
           && other.Line.ClosedBy == Line.ClosedBy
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

/// <summary>One mail of a line in the expanded details: its date and a one-line note.</summary>
public sealed class BriefingOpenItemMailViewModel
{
    private const int MinimumSentenceLength = 20;

    public BriefingOpenItemMailViewModel(BriefingLineMail mail, string lineSenderName, bool isNewest)
    {
        Mail = mail;
        DateText = BriefingOpenItemViewModel.FormatDate(mail.TimeUtc.ToLocalTime());
        MaxLines = isNewest ? 2 : 1;

        var sender = mail.Outgoing ? Translator.BriefingOpenItems_You : mail.SenderName;
        var note = FirstSentence(mail.Note.Trim());
        if (note.Length == 0)
            Text = sender;
        else if (mail.Outgoing || (sender.Length > 0 && !string.Equals(sender, lineSenderName, StringComparison.CurrentCultureIgnoreCase)))
            Text = string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_NoteFrom, sender, note);
        else
            Text = note;
    }

    public BriefingLineMail Mail { get; }

    public string DateText { get; }

    public string Text { get; }

    public int MaxLines { get; }

    public string AutomationName => $"{DateText}{BriefingOpenItemViewModel.ListSeparator()}{Text}";

    private static string FirstSentence(string note)
    {
        for (var index = MinimumSentenceLength - 1; index < note.Length - 1; index++)
        {
            if (note[index] is '.' or '!' or '?' && note[index + 1] == ' ')
                return note[..(index + 1)];
        }

        return note;
    }
}

/// <summary>A value to copy in the expanded details.</summary>
public sealed class BriefingOpenItemValueViewModel(BriefingCopyValue value)
{
    public string Label { get; } = value.Label switch
    {
        "code" or "signin" => Translator.BriefingOpenItems_ValueCode,
        "tracking" => Translator.BriefingOpenItems_ValueTracking,
        "order" => Translator.BriefingOpenItems_ValueOrder,
        "invoice" => Translator.BriefingOpenItems_ValueInvoice,
        "booking" => Translator.BriefingOpenItems_ValueBooking,
        _ => value.Label,
    };

    public string Value { get; } = value.Value;
}

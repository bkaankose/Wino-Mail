#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Intelligence;

namespace Wino.Mail.ViewModels.Data;

/// <summary>One group of the open items panel: To do, Waiting, Good to know or Done.</summary>
public sealed partial class BriefingOpenItemGroupViewModel : ObservableObject
{
    public BriefingOpenItemGroupViewModel(BriefingLineGroup group, bool isExpanded)
    {
        Group = group;
        IsExpanded = isExpanded;
        Title = group switch
        {
            BriefingLineGroup.ToDo => Translator.BriefingOpenItems_GroupToDo,
            BriefingLineGroup.Waiting => Translator.BriefingOpenItems_GroupWaiting,
            BriefingLineGroup.GoodToKnow => Translator.BriefingOpenItems_GroupGoodToKnow,
            _ => Translator.BriefingOpenItems_GroupDone,
        };
    }

    public BriefingLineGroup Group { get; }

    public string Title { get; }

    public ObservableCollection<BriefingOpenItemViewModel> Items { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool HasItems { get; set; }

    public string ExpandGlyph => WinoIconGlyphs.GetGlyph(IsExpanded ? WinoIconGlyph.ChevronDown : WinoIconGlyph.ChevronRight);

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ExpandGlyph));
}

/// <summary>One line of the open items panel.</summary>
public sealed partial class BriefingOpenItemViewModel : ObservableObject
{
    public BriefingOpenItemViewModel(BriefingOpenLine line)
    {
        Line = line;
        Mails = [];
        Values = [];
        foreach (var mail in line.Mails)
            Mails.Add(new BriefingOpenItemMailViewModel(mail));
        foreach (var value in line.Values)
            Values.Add(new BriefingOpenItemValueViewModel(value));
    }

    public BriefingOpenLine Line { get; }

    public string Id => Line.Id;

    public string Title => Line.Title;

    public bool IsNew => Line.IsNew;

    public bool IsDone => Line.Group == BriefingLineGroup.Done;

    public bool IsOverdue => Line.IsOverdue;

    public bool IsNotOverdue => !Line.IsOverdue;

    public bool HasAction => Line.Action != BriefingLineActionKind.None;

    public bool HasValues => Values.Count > 0;

    public bool HasMails => Mails.Count > 0;

    public bool HasActionDetails => ActionDetails.Length > 0;

    public ObservableCollection<BriefingOpenItemMailViewModel> Mails { get; }

    public ObservableCollection<BriefingOpenItemValueViewModel> Values { get; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>The circle's tooltip: Done for To do and Waiting, Dismiss for Good to know, Open again for Done.</summary>
    public string ToggleLabel => Line.Group switch
    {
        BriefingLineGroup.Done => Translator.BriefingOpenItems_Reopen,
        BriefingLineGroup.GoodToKnow => Translator.BriefingOpenItems_Dismiss,
        _ => Translator.BriefingOpenItems_MarkDone,
    };

    /// <summary>The circle: empty while open, checked when done.</summary>
    public string ToggleGlyph => WinoIconGlyphs.GetGlyph(IsDone ? WinoIconGlyph.CheckmarkCircleFilled : WinoIconGlyph.Circle);

    public string ExpandGlyph => WinoIconGlyphs.GetGlyph(IsExpanded ? WinoIconGlyph.ChevronUp : WinoIconGlyph.ChevronDown);

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ExpandGlyph));

    /// <summary>"sender · date or state".</summary>
    public string Subtitle
    {
        get
        {
            var state = StateText();
            return Line.SenderName.Length == 0 ? state : state.Length == 0 ? Line.SenderName : $"{Line.SenderName} \u00b7 {state}";
        }
    }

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
    public string ActionToolTip => Line.ActionSite.Length > 0
        ? string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_ActionOnSite, ActionLabel, Line.ActionSite)
        : ActionLabel;

    public string ActionDetails => HasAction ? ActionToolTip : string.Empty;

    /// <summary>The icon glyph of the action, from the Wino icon font.</summary>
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

    private string StateText()
    {
        if (Line.Group == BriefingLineGroup.Done)
        {
            return Line.ClosedBy switch
            {
                "time" => Translator.BriefingOpenItems_EndedByTime,
                "mail" => Translator.BriefingOpenItems_ClosedByMail,
                "dismissed" => Translator.BriefingOpenItems_Dismiss,
                _ => Translator.BriefingOpenItems_ClosedByYou,
            };
        }

        if (Line.IsOverdue)
            return Translator.BriefingOpenItems_Overdue;

        if (Line.Due is { } due)
            return string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_Due, FormatDate(due.ToDateTime(TimeOnly.MinValue)));

        return FormatDate(Line.LastActivityUtc.ToLocalTime());
    }

    internal static string FormatDate(DateTime local)
    {
        var today = DateTime.Today;
        if (local.Date == today)
            return Translator.DailyBriefing_Today;
        if (local.Date == today.AddDays(-1))
            return Translator.DailyBriefing_Yesterday;

        return local.Year == today.Year
            ? local.ToString("M", CultureInfo.CurrentCulture)
            : local.ToString("d", CultureInfo.CurrentCulture);
    }
}

/// <summary>One mail of a line's subject in the expanded details.</summary>
public sealed class BriefingOpenItemMailViewModel(BriefingLineMail mail)
{
    public BriefingLineMail Mail { get; } = mail;

    public string Header => $"{(Mail.Outgoing ? Translator.BriefingOpenItems_You : Mail.SenderName)} \u00b7 {BriefingOpenItemViewModel.FormatDate(Mail.TimeUtc.ToLocalTime())}";

    public string Note => Mail.Note;

    public bool HasNote => Mail.Note.Length > 0;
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

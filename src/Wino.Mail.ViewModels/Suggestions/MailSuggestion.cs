#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>What the local model found that a page can act on. One chip per kind and source text.</summary>
public enum MailSuggestionKind
{
    Meeting,
    Deadline,
    FollowUp,
    Flight,
    VerificationCode,
    TrackingNumber,
    OrderNumber,
    Commitment,
    WaitingForReply,
    MissingAttachment,
    Payment,
    Booking,
    ReplyExpected
}

/// <summary>Who found a suggestion. The reader card lists Wino Intelligence first and names the source only in the tooltip.</summary>
public enum MailSuggestionSource
{
    OnDevice,
    WinoIntelligence
}

public enum MailSuggestionActionKind
{
    AddToCalendar,
    CreateTask,
    Copy,
    RemindIfNoReply,
    AttachFiles,
    OpenLink,
    Reply
}

/// <summary>What a click on the chip does, which also decides the icon at its end.</summary>
public enum MailSuggestionChipKind
{
    Menu,
    Copy,
    Reminder,
    Attach
}

/// <summary>
/// One thing a chip can do. <see cref="Owner"/> is the chip it belongs to, so a view passes only the action.
/// <see cref="IsChosen"/> is set in a draft, where the action waits until the message is sent.
/// </summary>
public sealed partial class MailSuggestionAction(MailSuggestionActionKind kind, string label, WinoIconGlyph glyph) : ObservableObject
{
    public MailSuggestionActionKind Kind { get; } = kind;
    public string Label { get; } = label;
    public WinoIconGlyph Glyph { get; } = glyph;
    public MailSuggestionViewModel? Owner { get; internal set; }

    [ObservableProperty]
    public partial bool IsChosen { get; set; }
}

/// <summary>
/// One suggestion chip. <see cref="KindLabel"/> names what was found ("Meeting") and <see cref="Title"/> is the detail
/// the actions use ("Thu, December 17, 3:00 PM"). A chip with one copy, reminder or attach action runs it on a click;
/// every other chip opens a menu of <see cref="Actions"/>. Nothing happens until the user picks one.
/// </summary>
public sealed partial class MailSuggestionViewModel : ObservableObject
{
    public MailSuggestionViewModel(
        MailSuggestionKind kind,
        string key,
        WinoIconGlyph glyph,
        string kindLabel,
        string title,
        IReadOnlyList<MailSuggestionAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        if (actions.Count == 0)
            throw new ArgumentException("A chip needs an action.", nameof(actions));

        Kind = kind;
        Key = key;
        Glyph = glyph;
        KindLabel = kindLabel;
        Title = title;
        Actions = actions;

        foreach (var action in actions)
            action.Owner = this;

        ChipKind = actions[0].Kind switch
        {
            MailSuggestionActionKind.Copy => MailSuggestionChipKind.Copy,
            MailSuggestionActionKind.RemindIfNoReply => MailSuggestionChipKind.Reminder,
            MailSuggestionActionKind.AttachFiles => MailSuggestionChipKind.Attach,
            _ => MailSuggestionChipKind.Menu
        };
    }

    public MailSuggestionKind Kind { get; }

    /// <summary>Stable for the same detail of the same text, so a dismissed chip stays away and a kept chip is not rebuilt.</summary>
    public string Key { get; }

    public WinoIconGlyph Glyph { get; }
    public string KindLabel { get; }
    public string Title { get; }
    public IReadOnlyList<MailSuggestionAction> Actions { get; }
    public MailSuggestionChipKind ChipKind { get; }

    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public bool IsAllDay { get; set; }
    public string? Location { get; set; }

    /// <summary>The title of the event or task; null uses the mail's subject.</summary>
    public string? ItemTitle { get; set; }

    public string? CopyText { get; set; }

    /// <summary>The verified https address <see cref="MailSuggestionActionKind.OpenLink"/> opens.</summary>
    public Uri? LinkAddress { get; set; }

    /// <summary>The single button's text when it is not the first action's label, such as "Pay 84.20 EUR".</summary>
    public string? PrimaryActionText { get; set; }

    /// <summary>Days to wait for a reply, for <see cref="MailSuggestionActionKind.RemindIfNoReply"/>.</summary>
    public int FollowUpDays { get; set; }

    public MailSuggestionSource Source { get; set; } = MailSuggestionSource.OnDevice;

    public string SourceText => Source == MailSuggestionSource.WinoIntelligence
        ? Translator.MailSuggestion_SourceWinoIntelligence
        : Translator.MailSuggestion_HeaderTooltip;

    public MailSuggestionAction PrimaryAction => Actions[0];

    /// <summary>Verb and value of the first action, for a single button: "Copy 482913", "Add to calendar".</summary>
    public string PrimaryActionLabel => !string.IsNullOrWhiteSpace(PrimaryActionText)
        ? PrimaryActionText
        : PrimaryAction.Kind == MailSuggestionActionKind.Copy && !string.IsNullOrWhiteSpace(CopyText)
            ? string.Format(CultureInfo.CurrentCulture, Translator.MailSuggestion_CopyValueFormat, CopyText)
            : PrimaryAction.Label;

    public string AccessibleName => $"{KindLabel}: {Title}";

    public string DismissName => string.Format(CultureInfo.CurrentCulture, Translator.MailSuggestion_DismissSuggestion, AccessibleName);

    /// <summary>The chip shows a check at its end: just copied, a task was created, a reminder is on, or an action waits for the send.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EndGlyph))]
    public partial bool IsChecked { get; set; }

    /// <summary>What a lasting action left, such as "Task created"; the reader's lead button then becomes this plain status.</summary>
    [ObservableProperty]
    public partial string? DoneText { get; set; }

    /// <summary>Wino Intelligence says the sender waits for this reply; the reader's Reply button carries it in accent text.</summary>
    public bool IsRequired => Kind == MailSuggestionKind.ReplyExpected && Source == MailSuggestionSource.WinoIntelligence;

    public WinoIconGlyph EndGlyph => IsChecked
        ? WinoIconGlyph.Checkmark
        : ChipKind switch
        {
            MailSuggestionChipKind.Copy => WinoIconGlyph.Copy,
            MailSuggestionChipKind.Reminder => WinoIconGlyph.Reminder,
            MailSuggestionChipKind.Attach => WinoIconGlyph.Attachment,
            _ => WinoIconGlyph.ChevronDown
        };
}

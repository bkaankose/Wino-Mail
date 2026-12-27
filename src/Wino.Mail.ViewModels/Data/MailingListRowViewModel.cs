#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.MailItem;

namespace Wino.Mail.ViewModels.Data;

public enum MailingListRowState
{
    Idle,
    Working,
    NotAccepted,

    /// <summary>The website or the composer was opened, and only the user knows how it ended.</summary>
    AskingUser
}

public enum MailingListRowAction
{
    None,
    Unsubscribe,
    OpenWebsite,
    WriteEmail,
    ConfirmDone,
    ConfirmNotDone,
    BlockSender
}

/// <summary>A sender on the Settings › Mailing lists page.</summary>
public sealed partial class MailingListRowViewModel : ObservableObject
{
    public MailingListRowViewModel(MailingListInfo info, MailingListUnsubscribeRoute route, string? accountName, bool showsListId)
    {
        Id = info.Subscription.Id;
        Update(info, route, accountName, showsListId);
    }

    public Guid Id { get; }

    public MailingListInfo Info { get; private set; } = null!;

    public MailingListSubscription List => Info.Subscription;

    public MailingListUnsubscribeRoute Route { get; private set; }

    public string Name => string.IsNullOrWhiteSpace(List.SenderName) ? List.SenderAddress : List.SenderName;

    public string Address => List.SenderAddress;

    [ObservableProperty]
    public partial string Caption { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    [NotifyPropertyChangedFor(nameof(IsWorking))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    [NotifyPropertyChangedFor(nameof(IsWarning))]
    [NotifyPropertyChangedFor(nameof(PrimaryAction))]
    [NotifyPropertyChangedFor(nameof(PrimaryText))]
    [NotifyPropertyChangedFor(nameof(HasPrimary))]
    [NotifyPropertyChangedFor(nameof(PrimaryAutomationName))]
    [NotifyPropertyChangedFor(nameof(SecondaryAction))]
    [NotifyPropertyChangedFor(nameof(SecondaryText))]
    [NotifyPropertyChangedFor(nameof(HasSecondary))]
    [NotifyPropertyChangedFor(nameof(SecondaryAutomationName))]
    public partial MailingListRowState State { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public bool IsReceiving => Info.IsReceiving;

    public bool CanSelect => IsReceiving && State is MailingListRowState.Idle or MailingListRowState.NotAccepted;

    public bool IsWorking => State == MailingListRowState.Working;

    public bool IsWarning => State == MailingListRowState.NotAccepted || (State == MailingListRowState.Idle && Info.IsStillSending);

    public string StatusText => State switch
    {
        MailingListRowState.Working => Translator.MailingLists_Working,
        MailingListRowState.NotAccepted => Translator.MailingLists_NotAccepted,
        MailingListRowState.AskingUser => Translator.MailingLists_AskDone,
        _ => Info.IsStillSending ? Translator.MailingLists_StillSending : string.Empty
    };

    public bool HasStatus => StatusText.Length > 0;

    public MailingListRowAction PrimaryAction => State switch
    {
        MailingListRowState.Working => MailingListRowAction.None,
        MailingListRowState.AskingUser => MailingListRowAction.ConfirmDone,
        _ when IsReceiving => RouteAction,
        _ => Info.IsStillSending ? MailingListRowAction.BlockSender : MailingListRowAction.None
    };

    public MailingListRowAction SecondaryAction => State switch
    {
        MailingListRowState.Working => MailingListRowAction.None,
        MailingListRowState.AskingUser => MailingListRowAction.ConfirmNotDone,
        MailingListRowState.NotAccepted when RouteAction == MailingListRowAction.Unsubscribe && !string.IsNullOrEmpty(List.WebUrl) => MailingListRowAction.OpenWebsite,
        MailingListRowState.Idle when Info.IsStillSending => RouteAction,
        _ => MailingListRowAction.None
    };

    public string PrimaryText => State == MailingListRowState.NotAccepted && PrimaryAction == MailingListRowAction.Unsubscribe
        ? Translator.Buttons_TryAgain
        : GetText(PrimaryAction);

    public string SecondaryText => SecondaryAction == MailingListRowAction.Unsubscribe
        ? Translator.MailingLists_UnsubscribeAgain
        : GetText(SecondaryAction);

    public bool HasPrimary => PrimaryAction != MailingListRowAction.None;

    public bool HasSecondary => SecondaryAction != MailingListRowAction.None;

    public string PrimaryAutomationName => $"{PrimaryText}, {Name}";

    public string SecondaryAutomationName => $"{SecondaryText}, {Name}";

    public string SelectAutomationName => string.Format(CultureInfo.CurrentCulture, Translator.MailingLists_SelectSender, Name);

    private MailingListRowAction RouteAction => Route switch
    {
        MailingListUnsubscribeRoute.Website => MailingListRowAction.OpenWebsite,
        MailingListUnsubscribeRoute.ComposeEmail => MailingListRowAction.WriteEmail,
        _ => MailingListRowAction.Unsubscribe
    };

    /// <param name="accountName">Null when the user has one mail account.</param>
    /// <param name="showsListId">The sender has several lists, so its mail counts say nothing about one of them.</param>
    public void Update(MailingListInfo info, MailingListUnsubscribeRoute route, string? accountName, bool showsListId)
    {
        Info = info;
        Route = route;

        var parts = new List<string?> { List.SenderAddress, GetDetail(info, showsListId), accountName };
        Caption = string.Join(" · ", parts.Where(static part => !string.IsNullOrWhiteSpace(part)));

        if (!CanSelect)
            IsSelected = false;

        // Everything but the caption is derived from what was just replaced.
        OnPropertyChanged(string.Empty);
    }

    private static string GetDetail(MailingListInfo info, bool showsListId)
    {
        var culture = CultureInfo.CurrentCulture;
        var list = info.Subscription;

        if (!info.IsReceiving)
        {
            var date = (list.UnsubscribedAtUtc ?? list.LastMailDateUtc).ToLocalTime().ToString("d", culture);
            return string.Format(culture, list.Status == MailingListStatus.AskedByEmail ? Translator.MailingLists_AskedByEmailOn : Translator.MailingLists_UnsubscribedOn, date);
        }

        if (showsListId && list.ListId.Length > 0)
            return GetListName(list.ListId);

        if (info.RecentMailCount == 0)
            return string.Format(culture, Translator.MailingLists_LastMail, list.LastMailDateUtc.ToLocalTime().ToString("d", culture));

        var read = info.RecentMailCount - info.RecentUnreadCount;
        if (info.RecentMailCount == 1)
            return read == 0 ? Translator.MailingLists_OneMailUnread : Translator.MailingLists_OneMailRead;

        return read == 0
            ? string.Format(culture, Translator.MailingLists_MailsNoneRead, info.RecentMailCount)
            : string.Format(culture, Translator.MailingLists_MailsRead, info.RecentMailCount, read);
    }

    // RFC 2919: an optional name, then the identifier in angle brackets.
    private static string GetListName(string listId)
    {
        var name = listId.Split('<')[0].Trim().Trim('"');
        return name.Length > 0 ? name : listId.Trim('<', '>');
    }

    private static string GetText(MailingListRowAction action) => action switch
    {
        MailingListRowAction.Unsubscribe => Translator.Unsubscribe,
        MailingListRowAction.OpenWebsite => Translator.MailingLists_OpenWebsite,
        MailingListRowAction.WriteEmail => Translator.MailingLists_WriteEmail,
        MailingListRowAction.ConfirmDone => Translator.MailingLists_Done,
        MailingListRowAction.ConfirmNotDone => Translator.MailingLists_NotDone,
        MailingListRowAction.BlockSender => Translator.MailingLists_BlockSender,
        _ => string.Empty
    };

    public override string ToString() => Name;
}

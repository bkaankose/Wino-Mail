#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Messaging.Server;
using Wino.Mail.ViewModels.Links;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>A task or an event the user chose on a chip in a draft.</summary>
public sealed record AfterSendSuggestionAction(MailSuggestionActionKind Kind, DateTime Start, DateTime End, bool IsAllDay, string? Title, string? Location);

/// <summary>
/// Holds what the user chose on the chips of a draft until the server took the message, then creates it in the
/// defaults of the sending account. The composer is usually closed by then, so this outlives it. Held in memory only:
/// a send that fails or is undone creates nothing, and nothing is tried again.
/// </summary>
public sealed class AfterSendSuggestionActions
{
    private readonly ConnectedItemsCoordinator _connectedItems;
    private readonly Dictionary<Guid, (MailCopy Mail, List<AfterSendSuggestionAction> Actions)> _waiting = [];

    public AfterSendSuggestionActions(ConnectedItemsCoordinator connectedItems, IMessenger messenger)
    {
        _connectedItems = connectedItems;
        messenger.Register<AfterSendSuggestionActions, MailSendAttempted>(this, static (recipient, message) => recipient.OnSendAttempted(message));
    }

    public void RunWhenSent(MailCopy mail, List<AfterSendSuggestionAction> actions)
    {
        ArgumentNullException.ThrowIfNull(mail);
        ArgumentNullException.ThrowIfNull(actions);

        lock (_waiting)
        {
            if (actions.Count == 0)
                _waiting.Remove(mail.UniqueId);
            else
                _waiting[mail.UniqueId] = (mail, actions);
        }
    }

    /// <summary>For a message that is sent later: the provider may send it without Wino, so its choices run at once.</summary>
    public Task RunNowAsync(MailCopy mail, List<AfterSendSuggestionAction> actions)
    {
        lock (_waiting)
            _waiting.Remove(mail.UniqueId);

        return RunAsync(mail, actions);
    }

    private void OnSendAttempted(MailSendAttempted message)
    {
        (MailCopy Mail, List<AfterSendSuggestionAction> Actions) waiting;

        lock (_waiting)
        {
            if (!_waiting.Remove(message.MailUniqueId, out waiting))
                return;
        }

        if (message.Succeeded)
            _ = RunAsync(waiting.Mail, waiting.Actions);
    }

    private async Task RunAsync(MailCopy mail, List<AfterSendSuggestionAction> actions)
    {
        foreach (var action in actions)
        {
            try
            {
                if (action.Kind == MailSuggestionActionKind.CreateTask)
                    await _connectedItems.CreateTaskInDefaultListAsync(mail, action.Start, action.Title).ConfigureAwait(false);
                else if (action.Kind == MailSuggestionActionKind.AddToCalendar)
                    await _connectedItems.CreateEventInDefaultCalendarAsync(mail, action.Start, action.End, action.IsAllDay, action.Title, action.Location).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Creating what a draft's suggestion chose failed after the message was sent.");
            }
        }
    }
}

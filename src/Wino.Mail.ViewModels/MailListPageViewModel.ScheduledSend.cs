using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

public partial class MailListPageViewModel : IRecipient<ScheduledSendChanged>
{
    private readonly IScheduledSendService _scheduledSends;

    private void ApplyScheduledSendState(MailItemViewModel item)
    {
        if (_scheduledSends == null || item?.MailCopy is not { IsDraft: true } draft) return;

        item.ApplyScheduledSend(_scheduledSends.Find(draft.UniqueId));
    }

    public async void Receive(ScheduledSendChanged message)
    {
        if (message.Reason == ScheduledSendChangeReason.Due || message.Rows.Count == 0) return;

        try
        {
            var draftIds = message.Rows.Select(row => row.MailUniqueId).ToHashSet();

            await ExecuteUIThread(() =>
            {
                foreach (var item in ((IEnumerable<MailItemViewModel>)MailCollection.Items).ToList())
                {
                    if (item.MailCopy is { } mail && draftIds.Contains(mail.UniqueId))
                        item.ApplyScheduledSend(_scheduledSends?.Find(mail.UniqueId));
                }
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not show a scheduled send change in the mail list.");
        }
    }
}

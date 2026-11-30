using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

/// <summary>Shows on each sent mail of a loaded list whether a reminder waits for a reply to it.</summary>
public partial class MailListPageViewModel : IRecipient<MailFollowUpChanged>
{
    private readonly IMailFollowUpService _followUps;

    private void ApplyFollowUpState(MailItemViewModel item)
    {
        if (_followUps == null || item?.MailCopy == null || !_followUps.HasAny) return;

        item.ApplyFollowUp(_followUps.Find(item.MailCopy));
    }

    public async void Receive(MailFollowUpChanged message)
    {
        if (message.Rows.Count == 0) return;

        try
        {
            await ExecuteUIThread(() =>
            {
                foreach (var item in ((IEnumerable<MailItemViewModel>)MailCollection.Items).ToList())
                {
                    if (item.MailCopy is not { } mail) continue;

                    var accountId = MailConversationIdentity.AccountId(mail);
                    if (message.Rows.Any(row => row.Matches(accountId, mail)))
                        item.ApplyFollowUp(_followUps?.Find(mail));
                }
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not show a follow-up reminder change in the mail list.");
        }
    }
}

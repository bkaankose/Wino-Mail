using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

/// <summary>Marks rows whose sender is on the organization's sender warning list. Nothing is moved or hidden.</summary>
public partial class MailListPageViewModel : IRecipient<OrganizationStateChangedMessage>
{
    private readonly IOrganizationPolicyProvider _organizationPolicy;

    // Built once per organization state so each row costs one set lookup and a short domain loop.
    private FlaggedSenderMatcher _flaggedSenderMatcher = FlaggedSenderMatcher.Empty;
    private string _senderWarningText = string.Empty;

    private void RebuildSenderWarnings(OrganizationState state)
    {
        _flaggedSenderMatcher = state.FlaggedSenders.Count > 0 ? new FlaggedSenderMatcher(state.FlaggedSenders) : FlaggedSenderMatcher.Empty;
        _senderWarningText = _flaggedSenderMatcher.IsEmpty
            ? string.Empty
            : string.Format(Translator.Business_FlaggedSender_ListTooltip, state.OrganizationName);
    }

    private void ApplySenderWarning(MailItemViewModel item)
    {
        if (item?.MailCopy is null) return;

        var warn = !_flaggedSenderMatcher.IsEmpty && _flaggedSenderMatcher.Matches(item.MailCopy.FromAddress);
        item.SenderWarningText = warn ? _senderWarningText : string.Empty;
        item.HasSenderWarning = warn;
    }

    public async void Receive(OrganizationStateChangedMessage message)
    {
        try
        {
            var wasEmpty = _flaggedSenderMatcher.IsEmpty;
            RebuildSenderWarnings(message.State);
            if (wasEmpty && _flaggedSenderMatcher.IsEmpty) return;

            await ExecuteUIThread(() =>
            {
                foreach (var item in ((IEnumerable<MailItemViewModel>)MailCollection.Items).ToList())
                    ApplySenderWarning(item);
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Organization] Sender warnings could not be applied to the message list.");
        }
    }
}

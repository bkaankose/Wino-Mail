#nullable enable
using System;
using System.Threading;
using Microsoft.Exchange.WebServices.Data;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AutomaticReplies;
using System.Threading.Tasks;

namespace Wino.Providers.Exchange.Synchronizers.Exchange;

// Automatic replies over EWS (MS-OXWSOOF GetUserOofSettings 3.1.4.1, SetUserOofSettings 3.1.4.2). MAPI accounts use the
// same EWS endpoint, which their setup stored as the server URL. SetUserOofSettings replaces the whole setting, so the
// current one is read first and every part the user did not change is sent back as the server reported it.
public partial class ExchangeSynchronizer : IProviderAutomaticReplySynchronizer
{
    public async Task<AutomaticReplySettings> GetAutomaticRepliesAsync(CancellationToken cancellationToken = default)
    {
        var service = await CreateServiceAsync(cancellationToken, TimeZoneInfo.Utc).ConfigureAwait(false);
        var settings = await service.GetUserOofSettings(GetOofMailbox(), cancellationToken).ConfigureAwait(false);

        return ToAutomaticReplySettings(settings);
    }

    public async Task<AutomaticReplySettings> SetAutomaticRepliesAsync(AutomaticReplyUpdate update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        var mailbox = GetOofMailbox();
        var service = await CreateServiceAsync(cancellationToken, TimeZoneInfo.Utc).ConfigureAwait(false);
        var settings = await service.GetUserOofSettings(mailbox, cancellationToken).ConfigureAwait(false);

        settings.State = update.Status switch
        {
            AutomaticReplyStatus.AlwaysEnabled => OofState.Enabled,
            AutomaticReplyStatus.Scheduled => OofState.Scheduled,
            _ => OofState.Disabled
        };

        if (update.Status == AutomaticReplyStatus.Scheduled)
        {
            if (update.ScheduledStartUtc is not { } start || update.ScheduledEndUtc is not { } end)
                throw new ArgumentException("A scheduled automatic reply needs a start and an end.", nameof(update));

            settings.Duration = new TimeWindow(start.UtcDateTime, end.UtcDateTime);
        }

        if (update.ExternalAudience is { } audience)
        {
            settings.ExternalAudience = audience switch
            {
                AutomaticReplyExternalAudience.All => OofExternalAudience.All,
                AutomaticReplyExternalAudience.ContactsOnly => OofExternalAudience.Known,
                _ => OofExternalAudience.None
            };
        }

        if (update.InternalMessageHtml != null)
            settings.InternalReply = WithMessage(settings.InternalReply, update.InternalMessageHtml);

        if (update.ExternalMessageHtml != null)
            settings.ExternalReply = WithMessage(settings.ExternalReply, update.ExternalMessageHtml);

        await service.SetUserOofSettings(mailbox, settings, cancellationToken).ConfigureAwait(false);

        var saved = await service.GetUserOofSettings(mailbox, cancellationToken).ConfigureAwait(false);
        return ToAutomaticReplySettings(saved);
    }

    private string GetOofMailbox()
        => string.IsNullOrWhiteSpace(Account.Address)
            ? throw new InvalidOperationException("The Exchange account has no mailbox address.")
            : Account.Address;

    // Keeps the reply's culture (MS-OXWSOOF ReplyMessage xml:lang) when only the text changes.
    private static OofReply WithMessage(OofReply? reply, string message)
    {
        if (reply == null)
            return new OofReply(message);

        reply.Message = message;
        return reply;
    }

    private static AutomaticReplySettings ToAutomaticReplySettings(OofSettings settings)
    {
        // AllowExternalOof is the organization's limit: None means no reply may leave the organization.
        var allowsExternal = settings.AllowExternalOof != OofExternalAudience.None;

        return new AutomaticReplySettings
        {
            Status = settings.State switch
            {
                OofState.Enabled => AutomaticReplyStatus.AlwaysEnabled,
                OofState.Scheduled => AutomaticReplyStatus.Scheduled,
                _ => AutomaticReplyStatus.Disabled
            },
            ExternalAudience = settings.ExternalAudience switch
            {
                OofExternalAudience.All => AutomaticReplyExternalAudience.All,
                OofExternalAudience.Known => AutomaticReplyExternalAudience.ContactsOnly,
                _ => AutomaticReplyExternalAudience.None
            },
            InternalMessageHtml = settings.InternalReply?.Message ?? string.Empty,
            ExternalMessageHtml = settings.ExternalReply?.Message ?? string.Empty,
            ScheduledStartUtc = ToUtc(settings.Duration?.StartTime),
            ScheduledEndUtc = ToUtc(settings.Duration?.EndTime),
            SupportsExternalAudience = allowsExternal,
            SupportsSeparateExternalMessage = allowsExternal
        };
    }

    private static DateTimeOffset? ToUtc(DateTime? value)
    {
        if (value is not { } moment)
            return null;

        var utc = moment.Kind switch
        {
            DateTimeKind.Local => moment.ToUniversalTime(),
            _ => DateTime.SpecifyKind(moment, DateTimeKind.Utc)
        };

        return new DateTimeOffset(utc, TimeSpan.Zero);
    }
}

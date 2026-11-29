#nullable enable
using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Graph.Models;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.AutomaticReplies;

namespace Wino.Providers.Outlook.Synchronizers;

/// <summary>
/// Automatic replies through Graph mailboxSettings.automaticRepliesSetting, on the client that carries the mailbox
/// settings permission. PATCH keeps every property it does not send, so an unedited message is never sent back.
/// </summary>
public partial class OutlookSynchronizer
{
    private const string AutomaticRepliesSettingProperty = "automaticRepliesSetting";
    private const string GraphUtcTimeZone = "UTC";

    private bool _unknownAutomaticReplyTimeZoneLogged;

    public async Task<AutomaticReplySettings> GetAutomaticRepliesAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _providerFeatureGraphClient.Me.MailboxSettings
            .GetAsync(configuration => configuration.QueryParameters.Select = [AutomaticRepliesSettingProperty], cancellationToken)
            .ConfigureAwait(false);

        return ToAutomaticReplySettings(settings?.AutomaticRepliesSetting);
    }

    public async Task<AutomaticReplySettings> SetAutomaticRepliesAsync(AutomaticReplyUpdate update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        var setting = new AutomaticRepliesSetting
        {
            Status = update.Status switch
            {
                AutomaticReplyStatus.AlwaysEnabled => AutomaticRepliesStatus.AlwaysEnabled,
                AutomaticReplyStatus.Scheduled => AutomaticRepliesStatus.Scheduled,
                _ => AutomaticRepliesStatus.Disabled
            }
        };

        if (update.Status == AutomaticReplyStatus.Scheduled)
        {
            if (update.ScheduledStartUtc is not { } start || update.ScheduledEndUtc is not { } end)
                throw new ArgumentException("A scheduled automatic reply needs a start and an end.", nameof(update));

            setting.ScheduledStartDateTime = ToGraphUtc(start);
            setting.ScheduledEndDateTime = ToGraphUtc(end);
        }

        if (update.ExternalAudience is { } audience)
        {
            setting.ExternalAudience = audience switch
            {
                AutomaticReplyExternalAudience.All => ExternalAudienceScope.All,
                AutomaticReplyExternalAudience.ContactsOnly => ExternalAudienceScope.ContactsOnly,
                _ => ExternalAudienceScope.None
            };
        }

        if (update.InternalMessageHtml != null)
            setting.InternalReplyMessage = update.InternalMessageHtml;

        if (update.ExternalMessageHtml != null)
            setting.ExternalReplyMessage = update.ExternalMessageHtml;

        await _providerFeatureGraphClient.Me.MailboxSettings
            .PatchAsync(new MailboxSettings { AutomaticRepliesSetting = setting }, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // The PATCH response echoes only what was sent; the editor and the notice need the whole setting.
        return await GetAutomaticRepliesAsync(cancellationToken).ConfigureAwait(false);
    }

    private AutomaticReplySettings ToAutomaticReplySettings(AutomaticRepliesSetting? setting)
    {
        if (setting == null)
            return new AutomaticReplySettings();

        return new AutomaticReplySettings
        {
            Status = setting.Status switch
            {
                AutomaticRepliesStatus.AlwaysEnabled => AutomaticReplyStatus.AlwaysEnabled,
                AutomaticRepliesStatus.Scheduled => AutomaticReplyStatus.Scheduled,
                _ => AutomaticReplyStatus.Disabled
            },
            ExternalAudience = setting.ExternalAudience switch
            {
                ExternalAudienceScope.All => AutomaticReplyExternalAudience.All,
                ExternalAudienceScope.ContactsOnly => AutomaticReplyExternalAudience.ContactsOnly,
                _ => AutomaticReplyExternalAudience.None
            },
            InternalMessageHtml = setting.InternalReplyMessage ?? string.Empty,
            ExternalMessageHtml = setting.ExternalReplyMessage ?? string.Empty,
            ScheduledStartUtc = FromGraphDateTime(setting.ScheduledStartDateTime),
            ScheduledEndUtc = FromGraphDateTime(setting.ScheduledEndDateTime)
        };
    }

    private static DateTimeTimeZone ToGraphUtc(DateTimeOffset value)
        => new()
        {
            DateTime = value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            TimeZone = GraphUtcTimeZone
        };

    private DateTimeOffset? FromGraphDateTime(DateTimeTimeZone? value)
    {
        if (string.IsNullOrEmpty(value?.DateTime)
            || !DateTime.TryParse(value.DateTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return null;

        var zone = TimeZoneInfo.Utc;
        if (!string.IsNullOrWhiteSpace(value.TimeZone))
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(value.TimeZone, out var found))
                zone = found;
            else if (!_unknownAutomaticReplyTimeZoneLogged)
            {
                _unknownAutomaticReplyTimeZoneLogged = true;
                _logger.Information("Outlook returned the unknown time zone {TimeZone} for automatic replies; it is read as UTC.", value.TimeZone);
            }
        }

        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified), zone);
        return new DateTimeOffset(utc, TimeSpan.Zero);
    }
}

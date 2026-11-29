#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.AutomaticReplies;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// The server-side automatic reply (out of office) of an account. Nothing is stored: every read goes to the server, and
/// the last known state of each account is kept in memory for the mail list notice.
/// </summary>
public interface IAutomaticReplyService
{
    Task<AutomaticReplyAvailability> GetAvailabilityAsync(MailAccount account, CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks the user to grant the opt-in permission the provider needs (an interactive sign-in). Throws
    /// <see cref="Exceptions.AccountSetupCanceledException"/> when the user closes it.
    /// </summary>
    Task RequestPermissionAsync(MailAccount account, CancellationToken cancellationToken = default);

    Task<AutomaticReplySettings> GetAsync(MailAccount account, CancellationToken cancellationToken = default);

    /// <summary>Changes the server's automatic reply and returns what the server reports afterwards.</summary>
    Task<AutomaticReplySettings> SaveAsync(MailAccount account, AutomaticReplyUpdate update, CancellationToken cancellationToken = default);

    Task<AutomaticReplySettings> TurnOffAsync(MailAccount account, CancellationToken cancellationToken = default);

    bool TryGetCachedSettings(Guid accountId, out AutomaticReplySettings? settings);

    /// <summary>Reads the state again for an account that already granted access. Failures are logged, never thrown.</summary>
    Task RefreshCachedStateAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>The provider's web settings page for accounts whose automatic reply Wino cannot change; null otherwise.</summary>
    Uri? GetWebSettingsUri(MailAccount account);
}

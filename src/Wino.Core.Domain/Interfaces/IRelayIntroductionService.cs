#nullable enable
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Decides, once per install, how the relay is introduced. A fresh install silently starts on relay-based sync with the
/// current privacy policy recorded. An install that already had accounts keeps timer-based sync until the user turns
/// instant push on in Settings > Notifications, which goes through the policy.
/// </summary>
public interface IRelayIntroductionService
{
    /// <summary>
    /// Runs the first-launch decision when no sync method is stored yet. Mobile platforms, which have no sync method
    /// choice, always start on the relay.
    /// </summary>
    Task EnsureSyncMethodDecidedAsync(CancellationToken cancellationToken = default);

    /// <summary>The recorded policy version is missing or older than the current one; choosing relay-based sync must show the policy first.</summary>
    bool IsPolicyAcceptanceRequired { get; }

    /// <summary>Records the current policy version.</summary>
    void AcceptPolicy();
}

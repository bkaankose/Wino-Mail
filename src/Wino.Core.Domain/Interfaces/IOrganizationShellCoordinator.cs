#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// What every head's shell does for a Wino Team or Wino Business organization: when to refresh the state, whether the
/// app lock is required, and which one-time notices are due. A head owns only its timer, its lifecycle calls and how
/// it shows the results. Everything returns at once without a request when
/// <see cref="IPlatformCapabilities.OrganizationSettings"/> is off or no Wino Account is signed in.
/// </summary>
public interface IOrganizationShellCoordinator
{
    /// <summary>The head shows organization features. A head may skip creating its refresh timer when this is false.</summary>
    bool IsEnabled { get; }

    OrganizationState Current { get; }

    /// <summary>How often a head's timer calls <see cref="OnRefreshTimerTick"/>.</summary>
    TimeSpan RefreshTimerInterval { get; }

    /// <summary>How long a head waits after <see cref="StateChanged"/> before it calls <see cref="TakeDueNotices"/>.</summary>
    TimeSpan NoticeDelay { get; }

    /// <summary>
    /// Raised on the UI thread after the start refresh and after every organization state change, once the managed
    /// preferences were applied. The head re-checks the app lock requirement, prompts and then takes the notices.
    /// </summary>
    event EventHandler? StateChanged;

    /// <summary>The shell window or scene is ready: reads the state once and raises <see cref="StateChanged"/>.</summary>
    Task StartAsync();

    /// <summary>The app came to the foreground: refreshes when the state is older than 15 minutes.</summary>
    void OnForeground();

    /// <summary>Called by the head's timer every <see cref="RefreshTimerInterval"/> while a shell is open.</summary>
    void OnRefreshTimerTick();

    /// <summary>The organization blocks the shell until the app lock is set up on this device.</summary>
    bool IsAppLockSetupRequired { get; }

    /// <summary>The organization asks for the app lock and the shell should offer to set it up, once per window.</summary>
    bool ShouldPromptForAppLock { get; }

    /// <summary>Signs the Wino Account out from the app lock setup screen.</summary>
    Task SignOutFromAppLockSetupAsync();

    /// <summary>The notices due now, each marked as seen with the configuration keys the Windows shell has always used.</summary>
    IReadOnlyList<OrganizationNotice> TakeDueNotices();
}

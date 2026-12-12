#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Reads the signed-in user's Wino Business organization from the API and applies it on this device. Admin editing
/// happens on the website; the app only shows the state and opens <see cref="ManagementUri"/>.
/// </summary>
public interface IWinoOrganizationService
{
    OrganizationState Current { get; }

    /// <summary>The last refresh could not reach the API; <see cref="Current"/> is the cached state.</summary>
    bool LastRefreshFailed { get; }

    /// <summary>The website's Business admin panel.</summary>
    Uri ManagementUri { get; }

    /// <summary>The Billing page of the website's Business admin panel.</summary>
    Uri BillingUri => new(ManagementUri.AbsoluteUri.TrimEnd('/') + "/billing");

    /// <summary>Asks the API for the state. Without <paramref name="force"/> a refresh already running is joined.</summary>
    Task<OrganizationState> RefreshAsync(bool force, CancellationToken cancellationToken = default);

    /// <summary>Refreshes only when the last successful refresh is older than <paramref name="maxAge"/>.</summary>
    Task RefreshIfStaleAsync(TimeSpan maxAge, CancellationToken cancellationToken = default);

    /// <summary>Makes the company signature the signature for new messages and replies on every mail account.</summary>
    Task<int> ApplyCompanySignatureToAllAccountsAsync(CancellationToken cancellationToken = default);

    /// <summary>Set after this Wino Account left an organization, until the user decides about its mail accounts.</summary>
    OrganizationOffboardingNotice? Offboarding => null;

    /// <summary>Forgets <see cref="Offboarding"/>; nothing on the device is changed.</summary>
    void DismissOffboarding() { }

    /// <summary>Records that the shell already announced <see cref="Offboarding"/>.</summary>
    void MarkOffboardingShown() { }

    /// <summary>When the state was last read from the API; null before the first successful refresh.</summary>
    DateTimeOffset? LastRefreshedUtc => null;

    /// <summary>The device report this installation last sent; null until one was accepted.</summary>
    OrganizationDeviceStatus? DeviceStatus => null;

    /// <summary>Managed settings that changed in the last refresh of the same organization; memory only, never queued.</summary>
    OrganizationPolicyChange? PendingPolicyChange => null;

    /// <summary>Forgets <see cref="PendingPolicyChange"/> once it was shown.</summary>
    void MarkPolicyChangeShown() { }

    /// <summary>The last named change, kept after the notice was shown until the app closes or the membership ends.</summary>
    OrganizationPolicyChange? LastPolicyChange => null;

    /// <summary>
    /// <see cref="OrganizationState.OverdueInvoice"/> is set and the shell hasn't announced it in this app session; memory only.
    /// </summary>
    bool IsOverdueInvoiceNoticeDue => false;

    /// <summary>Records that the shell announced the overdue invoice; a state without one allows the next announcement.</summary>
    void MarkOverdueInvoiceNoticeShown() { }

    /// <summary>The website's page that starts a Wino Team.</summary>
    Uri TeamStartUri => new(ManagementUri, "/team/start");

    /// <summary>
    /// Joins, or asks to join, the organization of the Wino Account's verified domain. The state is read again only after
    /// the server confirmed; nothing is queued or retried.
    /// </summary>
    Task<OrganizationJoinResult> JoinAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(OrganizationJoinResult.Failure(Current, null, null));

    /// <summary>Withdraws the pending request to join; the state is read again after the server confirmed.</summary>
    Task<OrganizationJoinResult> CancelJoinRequestAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(OrganizationJoinResult.Failure(Current, null, null));

    /// <summary>Accepts one of <see cref="OrganizationState.PendingInvites"/>; the state is read again after the server confirmed.</summary>
    Task<OrganizationJoinResult> AcceptInviteAsync(Guid inviteId, CancellationToken cancellationToken = default)
        => Task.FromResult(OrganizationJoinResult.Failure(Current, null, null));
}

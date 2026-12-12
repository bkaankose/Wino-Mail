#nullable enable
using System;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// What this installation last sent to its organization in the device report, so the member can see exactly what
/// admins see. <see cref="AppLock"/> holds an <see cref="OrganizationDeviceAppLock"/> value.
/// </summary>
public sealed record OrganizationDeviceStatus(
    string Platform,
    string AppVersion,
    string AppLock,
    int DisallowedAccountCount,
    DateTimeOffset ReportedUtc);

public enum OrganizationDeviceReportResult
{
    Accepted,

    /// <summary>The API's daily limit for this member's installations was reached (HTTP 429).</summary>
    RateLimited,

    Failed
}

#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// Recorded when the signed-in Wino Account stops being a member of an organization, so the app can offer to remove
/// the mail accounts on that organization's domains. Nothing is removed without the user's confirmation.
/// </summary>
public sealed class OrganizationOffboardingNotice
{
    public Guid OrganizationId { get; init; }

    public string? OrganizationName { get; init; }

    public List<string>? Domains { get; init; }

    public Guid WinoAccountId { get; init; }

    public DateTimeOffset DetectedUtc { get; init; }

    public bool IsShownInShell { get; set; }
}

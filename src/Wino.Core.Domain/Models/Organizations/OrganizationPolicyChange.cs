#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>Which managed settings an organization turned on and off since the last state the member saw.</summary>
public sealed record OrganizationPolicyChange(
    string OrganizationName,
    int TurnedOn,
    int TurnedOff,
    IReadOnlyList<string>? TurnedOnKeys = null,
    IReadOnlyList<string>? TurnedOffKeys = null,
    DateTimeOffset? ChangedUtc = null);

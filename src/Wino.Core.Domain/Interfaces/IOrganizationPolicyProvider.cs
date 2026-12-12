#nullable enable
using System;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Holds the Wino Business state the app last received, so preferences, the app lock and the Intelligence gate can read
/// the organization's policies without waiting on the network.
/// </summary>
public interface IOrganizationPolicyProvider
{
    OrganizationState Current { get; }

    event EventHandler? Changed;
}

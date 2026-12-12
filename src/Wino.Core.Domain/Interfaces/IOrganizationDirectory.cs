#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// The Wino Business company directory, held in memory only while the organization shares it.
/// </summary>
public interface IOrganizationDirectory
{
    string OrganizationName { get; }

    int Count { get; }

    /// <summary>Colleagues whose name or address matches <paramref name="query"/>, case-insensitively.</summary>
    IReadOnlyList<OrganizationDirectoryEntryDto> Search(string query, int limit);

    /// <summary>Groups whose name matches <paramref name="query"/>, each with at least one member who has an address.</summary>
    IReadOnlyList<OrganizationDirectoryGroup> SearchGroups(string query, int limit) => Array.Empty<OrganizationDirectoryGroup>();

    /// <summary>Every colleague in the directory.</summary>
    IReadOnlyList<OrganizationDirectoryEntryDto> Entries => Array.Empty<OrganizationDirectoryEntryDto>();

    /// <summary>Every group with at least one member who has an address.</summary>
    IReadOnlyList<OrganizationDirectoryGroup> Groups => Array.Empty<OrganizationDirectoryGroup>();
}

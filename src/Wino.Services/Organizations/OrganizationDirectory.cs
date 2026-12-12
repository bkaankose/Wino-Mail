#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Services.Organizations;

/// <summary>
/// Holds the company directory in memory while the organization shares it. Nothing is written to disk, so the
/// directory is gone at sign-out and after a restart until the next refresh fetches it.
/// </summary>
public sealed class OrganizationDirectory : IOrganizationDirectory
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    private readonly IWinoAccountApiClient _apiClient;
    private readonly IMessenger? _messenger;
    private readonly ILogger _logger = Log.ForContext<OrganizationDirectory>();
    private readonly object _gate = new();
    private IReadOnlyList<OrganizationDirectoryEntryDto> _entries = Array.Empty<OrganizationDirectoryEntryDto>();
    private IReadOnlyList<OrganizationDirectoryGroup> _groups = Array.Empty<OrganizationDirectoryGroup>();
    private string _organizationName = string.Empty;
    private Guid? _organizationId;
    private long _revision;
    private DateTimeOffset _fetchedUtc = DateTimeOffset.MinValue;

    public OrganizationDirectory(IWinoAccountApiClient apiClient, IMessenger? messenger = null)
    {
        _apiClient = apiClient;
        _messenger = messenger;
    }

    public IReadOnlyList<OrganizationDirectoryEntryDto> Entries
    {
        get
        {
            lock (_gate)
                return _entries;
        }
    }

    public IReadOnlyList<OrganizationDirectoryGroup> Groups
    {
        get
        {
            lock (_gate)
                return _groups;
        }
    }

    public string OrganizationName
    {
        get
        {
            lock (_gate)
                return _organizationName;
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
                return _entries.Count;
        }
    }

    public IReadOnlyList<OrganizationDirectoryEntryDto> Search(string query, int limit)
    {
        var q = query?.Trim();
        if (string.IsNullOrEmpty(q))
            return Array.Empty<OrganizationDirectoryEntryDto>();

        IReadOnlyList<OrganizationDirectoryEntryDto> entries;
        lock (_gate)
            entries = _entries;

        // Ranked before the limit, so an exact or prefix match in a large directory is never cut.
        return entries
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Email))
            .Select(entry => (Entry: entry, Rank: MatchRank(entry, q)))
            .Where(item => item.Rank < int.MaxValue)
            .OrderBy(item => item.Rank)
            .ThenBy(item => item.Entry.DisplayName ?? item.Entry.Email, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(1, limit))
            .Select(item => item.Entry)
            .ToList();
    }

    private static int MatchRank(OrganizationDirectoryEntryDto entry, string query)
    {
        var name = entry.DisplayName ?? string.Empty;
        var email = entry.Email ?? string.Empty;

        if (name.Equals(query, StringComparison.OrdinalIgnoreCase) || email.Equals(query, StringComparison.OrdinalIgnoreCase))
            return 0;

        if (name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            return 1;

        if (name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(word => word.StartsWith(query, StringComparison.OrdinalIgnoreCase)))
            return 2;

        if (email.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            return 3;

        if (name.Contains(query, StringComparison.OrdinalIgnoreCase) || email.Contains(query, StringComparison.OrdinalIgnoreCase))
            return 4;

        return int.MaxValue;
    }

    public IReadOnlyList<OrganizationDirectoryGroup> SearchGroups(string query, int limit)
    {
        var q = query?.Trim();
        if (string.IsNullOrEmpty(q))
            return Array.Empty<OrganizationDirectoryGroup>();

        IReadOnlyList<OrganizationDirectoryGroup> groups;
        lock (_gate)
            groups = _groups;

        return groups
            .Where(group => group.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Take(Math.Max(1, limit))
            .ToList();
    }

    private static List<OrganizationDirectoryGroup> ResolveGroups(IReadOnlyList<OrganizationDirectoryEntryDto> entries, List<OrganizationDirectoryGroupDto>? groups)
    {
        if (groups is not { Count: > 0 })
            return [];

        var byId = entries
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Email))
            .GroupBy(entry => entry.Id)
            .ToDictionary(group => group.Key, group => group.First());

        var resolved = new List<OrganizationDirectoryGroup>();
        foreach (var group in groups)
        {
            if (string.IsNullOrWhiteSpace(group.Name))
                continue;

            var members = (group.MemberIds ?? new List<Guid>())
                .Distinct()
                .Select(id => byId.TryGetValue(id, out var entry) ? entry : null)
                .OfType<OrganizationDirectoryEntryDto>()
                .ToList();

            if (members.Count > 0)
                resolved.Add(new OrganizationDirectoryGroup(group.Id, group.Name.Trim(), group.Description, members));
        }

        return resolved;
    }

    /// <summary>Fetches the directory when its revision moved or the copy is a day old; clears it when it is no longer shared.</summary>
    public async Task SyncAsync(OrganizationState state, CancellationToken cancellationToken = default)
    {
        if (!state.DirectoryEnabled || state.Organization is null)
        {
            Clear();
            return;
        }

        lock (_gate)
        {
            if (_organizationId == state.Organization.Id
                && _revision == state.DirectoryRevision
                && DateTimeOffset.UtcNow - _fetchedUtc < MaxAge)
                return;
        }

        var envelope = await _apiClient.GetOrganizationDirectoryAsync(cancellationToken).ConfigureAwait(false);
        if (!envelope.IsSuccess || envelope.Result is null)
        {
            _logger.Warning("[Organization] The company directory could not be read: {Error}.", envelope.ErrorCode ?? "no result");
            return;
        }

        var entries = envelope.Result.Entries ?? new List<OrganizationDirectoryEntryDto>();
        var groups = ResolveGroups(entries, envelope.Result.Groups);
        lock (_gate)
        {
            _entries = entries;
            _groups = groups;
            _organizationName = state.OrganizationName;
            _organizationId = state.Organization.Id;
            _revision = envelope.Result.Revision;
            _fetchedUtc = DateTimeOffset.UtcNow;
        }

        _logger.Information("[Organization] Company directory loaded: {Count} colleagues, {Groups} groups, revision {Revision}.", entries.Count, groups.Count, envelope.Result.Revision);
        _messenger?.Send(new OrganizationDirectoryChangedMessage());
    }

    public void Clear()
    {
        bool hadEntries;
        lock (_gate)
        {
            hadEntries = _entries.Count > 0 || _groups.Count > 0;
            _entries = Array.Empty<OrganizationDirectoryEntryDto>();
            _groups = Array.Empty<OrganizationDirectoryGroup>();
            _organizationName = string.Empty;
            _organizationId = null;
            _revision = 0;
            _fetchedUtc = DateTimeOffset.MinValue;
        }

        if (hadEntries)
            _messenger?.Send(new OrganizationDirectoryChangedMessage());
    }
}

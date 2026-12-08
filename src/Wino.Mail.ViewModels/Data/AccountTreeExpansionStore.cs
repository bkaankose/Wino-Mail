using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.ViewModels.Data;

/// <summary>
/// The accounts expanded in the Mail folder tree. It is state of this device, not a preference, so it is kept in the
/// local configuration and never synchronized.
/// </summary>
public sealed class AccountTreeExpansionStore
{
    private const string ExpandedAccountsKey = "MailFolderTreeExpandedAccounts";

    private readonly Lock _gate = new();
    private readonly IConfigurationService _configurationService;
    private HashSet<Guid>? _expandedAccountIds;

    public AccountTreeExpansionStore(IConfigurationService configurationService)
    {
        _configurationService = configurationService;
    }

    public bool IsExpanded(Guid accountId)
    {
        lock (_gate)
        {
            return Load().Contains(accountId);
        }
    }

    public void SetExpanded(Guid accountId, bool isExpanded)
    {
        string value;

        lock (_gate)
        {
            var expandedAccountIds = Load();
            var changed = isExpanded ? expandedAccountIds.Add(accountId) : expandedAccountIds.Remove(accountId);

            if (!changed)
                return;

            value = string.Join(",", expandedAccountIds.Select(static id => id.ToString("N")));
        }

        _configurationService.Set(ExpandedAccountsKey, value);
    }

    private HashSet<Guid> Load()
    {
        if (_expandedAccountIds != null)
            return _expandedAccountIds;

        var stored = _configurationService.Get(ExpandedAccountsKey, string.Empty) ?? string.Empty;

        _expandedAccountIds = stored
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static part => Guid.TryParse(part, out var id) ? id : Guid.Empty)
            .Where(static id => id != Guid.Empty)
            .ToHashSet();

        return _expandedAccountIds;
    }
}

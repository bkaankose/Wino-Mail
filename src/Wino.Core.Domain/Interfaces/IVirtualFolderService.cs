#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Folders;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Virtual folders: saved queries over local mail. Every write sends <see cref="Messaging.UI.VirtualFoldersChanged"/>.
/// </summary>
public interface IVirtualFolderService
{
    /// <summary>Every virtual folder in the shared order.</summary>
    Task<List<VirtualFolderDefinition>> GetAllAsync();

    Task<VirtualFolderDefinition?> GetAsync(Guid id);

    /// <summary>Stores the folder and replaces its conditions and sources. A new folder goes to the end of the order.</summary>
    Task SaveAsync(VirtualFolderDefinition definition);

    Task DeleteAsync(Guid id);

    Task UpdateOrderAsync(IReadOnlyList<Guid> orderedIds);

    Task SetAccountStateAsync(Guid virtualFolderId, Guid accountId, bool isHidden, bool isInFolderList, int pinnedIndex);

    /// <summary>Puts every virtual folder back in the shared block of the account and shows it again.</summary>
    Task ResetAccountStatesAsync(Guid accountId);

    /// <summary>The folders the virtual folder searches now. Folders named by the folder are matched again on every call.</summary>
    Task<VirtualFolderResolution> ResolveAsync(VirtualFolderDefinition definition);

    /// <summary>Resolves several virtual folders, reading each account's folders once.</summary>
    Task<Dictionary<Guid, VirtualFolderResolution>> ResolveAllAsync(IReadOnlyList<VirtualFolderDefinition> definitions);
}

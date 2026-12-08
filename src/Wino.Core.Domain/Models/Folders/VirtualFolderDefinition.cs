#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Folders;

public sealed record VirtualFolderDefinition(
    VirtualFolder Folder,
    List<VirtualFolderCondition> Conditions,
    List<VirtualFolderSource> Sources,
    List<VirtualFolderAccountState> AccountStates)
{
    /// <summary>Whether the virtual folder searches <paramref name="accountId"/>.</summary>
    public bool DrawsFrom(Guid accountId)
        => Folder.IsAllAccounts || Sources.Exists(source => source.AccountId == accountId);

    public VirtualFolderAccountState? GetAccountState(Guid accountId)
        => AccountStates.Find(state => state.AccountId == accountId);

    public VirtualFolderQuery CreateQuery(IReadOnlyList<Guid>? allFolderAccountIds)
        => new(Folder.MatchMode,
               Conditions,
               Folder.SourceKind == VirtualFolderSourceKind.AllFolders ? allFolderAccountIds : null,
               Folder.IncludeJunkDeletedDrafts);
}

/// <summary>The folders a virtual folder searches now. <see cref="AccountIds"/> are the existing chosen accounts.</summary>
public sealed record VirtualFolderResolution(
    IReadOnlyList<MailItemFolder> Folders,
    IReadOnlyList<Guid> AccountIds,
    IReadOnlyList<VirtualFolderMissingSource> MissingSources)
{
    public static VirtualFolderResolution Empty { get; } = new(Array.Empty<MailItemFolder>(), Array.Empty<Guid>(), Array.Empty<VirtualFolderMissingSource>());
}

public sealed record VirtualFolderMissingSource(string FolderName, string AccountName);

/// <summary>
/// The conditions of a virtual folder for the mail list query. <see cref="AllFolderAccountIds"/> is set for "All folders":
/// the query then selects the folders of those accounts itself instead of listing each folder.
/// </summary>
public sealed record VirtualFolderQuery(
    MailFilterMatchMode MatchMode,
    IReadOnlyList<VirtualFolderCondition> Conditions,
    IReadOnlyList<Guid>? AllFolderAccountIds,
    bool IncludeJunkDeletedDrafts);

/// <summary>The icon and colors of a virtual folder; a null color follows the theme.</summary>
public sealed record VirtualFolderAppearance(AccountGroupIcon Icon, string? TextColorHex, string? BackgroundColorHex);

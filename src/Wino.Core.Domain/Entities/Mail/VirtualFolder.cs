#nullable enable
using System;
using SQLite;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>
/// A saved query over the local mail of several folders and accounts. It is stored on this device only and is not
/// part of Wino Account settings sync.
/// </summary>
public class VirtualFolder
{
    [PrimaryKey]
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public AccountGroupIcon Icon { get; set; }

    public string? TextColorHex { get; set; }

    public string? BackgroundColorHex { get; set; }

    /// <summary>The one order shared by every account.</summary>
    public int Order { get; set; }

    public bool IsAllAccounts { get; set; }

    public VirtualFolderSourceKind SourceKind { get; set; }

    public string? FolderNameMatch { get; set; }

    public bool IncludeSubfolders { get; set; }

    public bool IncludeJunkDeletedDrafts { get; set; }

    public MailFilterMatchMode MatchMode { get; set; }
}

public class VirtualFolderCondition
{
    [PrimaryKey]
    public Guid Id { get; set; }

    [Indexed]
    public Guid VirtualFolderId { get; set; }

    public int Order { get; set; }

    public MailFilterConditionField Field { get; set; }

    public MailFilterConditionOperator Operator { get; set; }

    /// <summary>
    /// Canonical invariant operand: true/false for yes-or-no fields, the enum name for importance and a
    /// <see cref="Presentation.VirtualFolderConditions"/> period name for Received.
    /// </summary>
    public string Value { get; set; } = string.Empty;
}

/// <summary>
/// A chosen account (<see cref="FolderId"/> null) or a picked folder of a virtual folder. <see cref="FolderName"/> is the
/// folder's name when it was picked, so a missing folder can still be named.
/// </summary>
public class VirtualFolderSource
{
    [PrimaryKey]
    public Guid Id { get; set; }

    [Indexed]
    public Guid VirtualFolderId { get; set; }

    public Guid AccountId { get; set; }

    public Guid? FolderId { get; set; }

    public string? FolderName { get; set; }
}

/// <summary>How one account shows a virtual folder: hidden, or placed in its folder list at a row index.</summary>
public class VirtualFolderAccountState
{
    [PrimaryKey]
    public Guid Id { get; set; }

    [Indexed]
    public Guid VirtualFolderId { get; set; }

    public Guid AccountId { get; set; }

    public bool IsHidden { get; set; }

    public bool IsInFolderList { get; set; }

    /// <summary>Row index in the account's pinned folders, virtual folders placed there included.</summary>
    public int PinnedIndex { get; set; }
}

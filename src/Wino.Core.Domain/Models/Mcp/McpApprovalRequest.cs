#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Mcp;

/// <summary>
/// One question for the user from the MCP server, with everything the small approval window shows. The answer counts for
/// exactly this content.
/// </summary>
public sealed record McpApprovalRequest(Guid Id, McpApprovalKind Kind, string AppName, string Title, string AcceptText, string DeclineText)
{
    /// <summary>Wino is locked: the user proves who they are after they accept.</summary>
    public bool NeedsUnlock { get; init; }

    public string Detail { get; init; } = string.Empty;

    public McpApprovalMail? Mail { get; init; }

    public IReadOnlyList<McpApprovalFact> Facts { get; init; } = Array.Empty<McpApprovalFact>();

    public IReadOnlyList<McpApprovalWarning> Warnings { get; init; } = Array.Empty<McpApprovalWarning>();
}

/// <summary>The mail as it goes out: <paramref name="Html"/> is the final body with its pictures inside.</summary>
public sealed record McpApprovalMail(
    string From,
    IReadOnlyList<string> To,
    IReadOnlyList<string> Cc,
    IReadOnlyList<string> Bcc,
    string Subject,
    string Html,
    IReadOnlyList<McpApprovalAttachment> Attachments,
    bool CanSendSeparately,
    bool SendsSeparately);

/// <param name="Folder">The folder the file comes from; empty for a file that is already in a draft.</param>
public sealed record McpApprovalAttachment(string Name, string Folder);

public sealed record McpApprovalFact(string Label, string Value);

public sealed record McpApprovalWarning(string Title, string Detail, bool CanAttach);

public sealed record McpApprovalAnswer(bool IsApproved)
{
    public static readonly McpApprovalAnswer Declined = new(false);

    /// <summary>The user wants to finish the mail in the composer; nothing is sent.</summary>
    public bool EditInWino { get; init; }

    public bool SendsSeparately { get; init; }

    /// <summary>Files the user attached in the window.</summary>
    public IReadOnlyList<string> AddedFiles { get; init; } = Array.Empty<string>();
}

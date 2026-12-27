namespace Wino.Core.Domain.Enums;

/// <summary>What an MCP approval asks the user for.</summary>
public enum McpApprovalKind
{
    /// <summary>Wino is locked and an AI app wants to use it; only the unlock is asked.</summary>
    Unlock,
    SendMail,

    /// <summary>A change with many mails.</summary>
    LargeChange,

    /// <summary>An event or an answer that other people get.</summary>
    Event
}

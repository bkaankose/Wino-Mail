namespace Wino.Core.Domain.Enums;

/// <summary>What MCP clients may do with the user's mail.</summary>
public enum AgentServerAccess
{
    /// <summary>Read and search mail, calendars, To Do and contacts.</summary>
    ReadOnly,

    /// <summary>Also change mail in the user's own mailboxes and create drafts. Nothing reaches other people.</summary>
    Organize
}

namespace Wino.Core.Domain.Enums;

/// <summary>What the connected AI apps may do through the MCP server.</summary>
public enum McpServerAccess
{
    ReadOnly,

    /// <summary>Also change mail, events and tasks. Anything that reaches another person asks the user first.</summary>
    ReadAndChange
}

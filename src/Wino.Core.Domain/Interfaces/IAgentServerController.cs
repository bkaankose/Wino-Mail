#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Agents;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Runs the in-process MCP server while <see cref="IAgentServerSettings.IsEnabled"/> is on and the platform supports it.
/// While it is off nothing is listening and nothing of the server is allocated.
/// </summary>
public interface IAgentServerController
{
    AgentServerStatus Status { get; }

    /// <summary>The address MCP clients connect to while <see cref="Status"/> is <see cref="AgentServerStatus.Running"/>.</summary>
    string? Endpoint { get; }

    /// <summary>Why the server could not start, in the user's words.</summary>
    string? LastError { get; }

    /// <summary>The latest tool calls, newest first; empty while the server is off.</summary>
    IReadOnlyList<AgentActivityEntry> RecentActivity { get; }

    event EventHandler? StatusChanged;

    event EventHandler? ActivityChanged;

    /// <summary>Starts, restarts or stops the server to match the settings.</summary>
    Task ApplyAsync();
}

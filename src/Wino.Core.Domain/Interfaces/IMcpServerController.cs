#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Mcp;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Runs the local MCP server while <see cref="IMcpServerSettings.IsEnabled"/> is on, the platform supports it and the
/// user has Plus or Pro. While it is off nothing is listening.
/// </summary>
public interface IMcpServerController
{
    McpServerStatus Status { get; }

    /// <summary>The address AI apps connect to.</summary>
    string Endpoint { get; }

    /// <summary>Why the server could not start, in the user's words.</summary>
    string? LastError { get; }

    /// <summary>The latest changes AI apps made, newest first; kept until the app closes.</summary>
    IReadOnlyList<McpActivityEntry> RecentChanges { get; }

    event EventHandler? StatusChanged;

    event EventHandler? RecentChangesChanged;

    /// <summary>The user's plan has the MCP server: Plus or Pro.</summary>
    Task<bool> IsInPlanAsync();

    /// <summary>Opens Claude Desktop with the file that adds Wino; the user confirms there. False when it is not on this computer.</summary>
    Task<bool> ConnectClaudeDesktopAsync(string key);

    /// <summary>Adds Wino to Claude Code. False when it is not on this computer or refused.</summary>
    Task<bool> ConnectClaudeCodeAsync(string key);

    /// <summary>Adds Wino to the settings that ChatGPT desktop and Codex share. False when they are not on this computer.</summary>
    Task<bool> ConnectCodexAsync(string key);

    /// <summary>Starts or stops the server to match the settings and the plan.</summary>
    Task ApplyAsync();
}

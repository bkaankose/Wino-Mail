#nullable enable
using System;
using Wino.Core.Domain.Models.Mcp;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// The questions the MCP server has for the user, one after another. The backend adds them and waits; an app that has a
/// window for them follows <see cref="CurrentChanged"/> and answers. The backend never shows anything itself.
/// </summary>
public interface IMcpApprovalQueue
{
    McpApprovalRequest? Current { get; }

    /// <summary>Raised on any thread.</summary>
    event EventHandler? CurrentChanged;

    /// <summary>True while an app can show the questions. Without one, whatever needs an answer is refused.</summary>
    bool IsAttended { get; set; }

    /// <summary>Answers one request; ignored when it is gone.</summary>
    void Answer(Guid requestId, McpApprovalAnswer answer);
}

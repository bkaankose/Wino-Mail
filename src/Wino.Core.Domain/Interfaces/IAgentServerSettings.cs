#nullable enable
using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// The MCP server's settings. They stay on this device: they are not preferences, so Wino Account sync and backups
/// never turn the server on somewhere else. The access token lives in <see cref="ISecureItemStore"/>.
/// </summary>
public interface IAgentServerSettings
{
    /// <summary>Off by default. Turning it on starts the server; turning it off stops it and drops every connection.</summary>
    bool IsEnabled { get; set; }

    /// <summary>The loopback port the server listens on.</summary>
    int Port { get; set; }

    AgentServerAccess Access { get; set; }

    /// <summary>Off by default. Sending tools exist only while this is on and <see cref="Access"/> lets agents change mail.</summary>
    bool IsSendingAllowed { get; set; }

    /// <summary>The token MCP clients send as <c>Authorization: Bearer</c>; created on first use.</summary>
    string GetOrCreateToken();

    /// <summary>Replaces the token; clients that still send the old one are refused.</summary>
    string RegenerateToken();

    /// <summary>Raised with the name of the setting that changed, the token included.</summary>
    event EventHandler<string>? Changed;
}

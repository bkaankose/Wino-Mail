#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Mcp;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// The MCP server's settings. They stay on this device: they are not preferences, so Wino Account sync and backups never
/// turn the server on somewhere else. The key of each app lives in <see cref="ISecureItemStore"/>.
/// </summary>
public interface IMcpServerSettings
{
    bool IsEnabled { get; set; }

    McpServerAccess Access { get; set; }

    bool IsAccountShared(Guid accountId);

    void SetAccountShared(Guid accountId, bool isShared);

    IReadOnlyList<McpConnectedApp> ConnectedApps { get; }

    /// <summary>Connects an app and returns the new key. The key is only given out here.</summary>
    string AddApp(string name);

    void RemoveApp(Guid appId);

    /// <summary>The app a key belongs to, or null.</summary>
    McpConnectedApp? FindApp(string key);

    /// <summary>Raised with the name of the setting that changed.</summary>
    event EventHandler<string>? Changed;
}

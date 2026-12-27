#nullable enable
using System;

namespace Wino.Core.Domain.Models.Mcp;

/// <summary>One AI app the user connected. Its key is not part of this record; it stays in the secure store.</summary>
public sealed record McpConnectedApp(Guid Id, string Name, DateTimeOffset AddedAt);

#nullable enable
using System;

namespace Wino.Core.Domain.Models.Agents;

/// <summary>One MCP tool call: which client, which tool, whether it succeeded, and a short result line without mail content.</summary>
public sealed record AgentActivityEntry(DateTimeOffset At, string Client, string Tool, bool Succeeded, string Summary);

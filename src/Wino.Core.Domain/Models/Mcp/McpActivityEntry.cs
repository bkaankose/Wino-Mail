#nullable enable
using System;

namespace Wino.Core.Domain.Models.Mcp;

/// <summary>One change an AI app made, in the user's words, for example "Claude Code moved mail to Receipts".</summary>
public sealed record McpActivityEntry(DateTimeOffset At, string Text, string Detail);

using System;
using SQLite;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Entities.Shared;

/// <summary>How often and how recently a command palette item ran, and whether the user pinned it.</summary>
public class CommandPaletteUsage
{
    [PrimaryKey]
    public string CommandId { get; set; } = string.Empty;

    public CommandPaletteItemKind Kind { get; set; }

    public int UseCount { get; set; }

    public DateTime? LastUsedUtc { get; set; }

    public bool IsPinned { get; set; }

    public int PinOrder { get; set; }
}

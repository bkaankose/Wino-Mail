using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Interfaces;

/// <summary>The command palette's usage history and pins, kept in the local database.</summary>
public interface ICommandPaletteUsageService
{
    /// <summary>How many items can be pinned at once.</summary>
    const int MaximumPins = 8;

    Task<List<CommandPaletteUsage>> GetAllAsync();

    Task RecordUseAsync(string commandId, CommandPaletteItemKind kind);

    /// <summary>False when pinning was refused because <see cref="MaximumPins"/> items are already pinned.</summary>
    Task<bool> SetPinnedAsync(string commandId, CommandPaletteItemKind kind, bool isPinned);

    /// <summary>Moves a pinned item <paramref name="delta"/> places in the pin order; nothing happens at either end.</summary>
    Task MovePinAsync(string commandId, int delta);

    /// <summary>Forgets the usage history. Pinned items stay pinned.</summary>
    Task ClearHistoryAsync();
}

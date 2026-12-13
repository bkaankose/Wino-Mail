#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Services;

public sealed class CommandPaletteUsageService(IDatabaseService databaseService, IMessenger messenger)
    : BaseDatabaseService(databaseService, messenger), ICommandPaletteUsageService
{
    // Pins are counted and reordered across rows, so concurrent writes from quick key presses must not interleave.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Task<List<CommandPaletteUsage>> GetAllAsync() => Connection.Table<CommandPaletteUsage>().ToListAsync();

    public async Task RecordUseAsync(string commandId, CommandPaletteItemKind kind)
    {
        if (string.IsNullOrEmpty(commandId))
            return;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var usage = await FindAsync(commandId).ConfigureAwait(false) ?? new CommandPaletteUsage { CommandId = commandId };
            usage.Kind = kind;
            usage.UseCount++;
            usage.LastUsedUtc = DateTime.UtcNow;
            await Connection.InsertOrReplaceAsync(usage, typeof(CommandPaletteUsage)).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> SetPinnedAsync(string commandId, CommandPaletteItemKind kind, bool isPinned)
    {
        if (string.IsNullOrEmpty(commandId))
            return false;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var usage = await FindAsync(commandId).ConfigureAwait(false);
            if ((usage?.IsPinned ?? false) == isPinned)
                return true;

            var pinned = await GetPinnedAsync().ConfigureAwait(false);

            if (isPinned)
            {
                if (pinned.Count >= ICommandPaletteUsageService.MaximumPins)
                    return false;

                usage ??= new CommandPaletteUsage { CommandId = commandId };
                usage.Kind = kind;
                usage.IsPinned = true;
                usage.PinOrder = pinned.Count == 0 ? 0 : pinned.Max(item => item.PinOrder) + 1;
                await Connection.InsertOrReplaceAsync(usage, typeof(CommandPaletteUsage)).ConfigureAwait(false);
                return true;
            }

            if (usage is null)
                return true;

            if (usage.UseCount == 0)
            {
                await Connection.DeleteAsync<CommandPaletteUsage>(commandId).ConfigureAwait(false);
            }
            else
            {
                usage.IsPinned = false;
                usage.PinOrder = 0;
                await Connection.UpdateAsync(usage, typeof(CommandPaletteUsage)).ConfigureAwait(false);
            }

            await RenumberAsync(pinned.Where(item => item.CommandId != commandId).ToList()).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MovePinAsync(string commandId, int delta)
    {
        if (delta == 0)
            return;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var pinned = await GetPinnedAsync().ConfigureAwait(false);
            var index = pinned.FindIndex(item => item.CommandId == commandId);
            var target = index + delta;
            if (index < 0 || target < 0 || target >= pinned.Count)
                return;

            var moved = pinned[index];
            pinned.RemoveAt(index);
            pinned.Insert(target, moved);
            await RenumberAsync(pinned).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearHistoryAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Connection.ExecuteAsync(
                $"DELETE FROM {nameof(CommandPaletteUsage)} WHERE {nameof(CommandPaletteUsage.IsPinned)} = 0").ConfigureAwait(false);
            await Connection.ExecuteAsync(
                $"UPDATE {nameof(CommandPaletteUsage)} SET {nameof(CommandPaletteUsage.UseCount)} = 0, {nameof(CommandPaletteUsage.LastUsedUtc)} = NULL").ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<CommandPaletteUsage?> FindAsync(string commandId)
        => await Connection.FindAsync<CommandPaletteUsage>(commandId).ConfigureAwait(false);

    private async Task<List<CommandPaletteUsage>> GetPinnedAsync()
        => (await Connection.Table<CommandPaletteUsage>().Where(item => item.IsPinned).ToListAsync().ConfigureAwait(false))
            .OrderBy(item => item.PinOrder)
            .ToList();

    private async Task RenumberAsync(List<CommandPaletteUsage> pinned)
    {
        for (var order = 0; order < pinned.Count; order++)
        {
            if (pinned[order].PinOrder == order)
                continue;

            pinned[order].PinOrder = order;
            await Connection.UpdateAsync(pinned[order], typeof(CommandPaletteUsage)).ConfigureAwait(false);
        }
    }
}

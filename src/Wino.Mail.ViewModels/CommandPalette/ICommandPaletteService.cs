#nullable enable
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;

namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>
/// Builds, ranks and runs the command palette's rows: folders, settings pages and settings, modes, quick actions,
/// create items, dates and the Wino Assistant fallback. Every action calls the real service, shell host or message.
/// </summary>
public interface ICommandPaletteService
{
    /// <summary>The platform hosts the palette and the user has not turned it off.</summary>
    bool IsEnabled { get; }

    /// <summary>The stored shortcut, or <see cref="DefaultGesture"/> when none is stored.</summary>
    HotKeyGesture Gesture { get; }

    /// <summary>O with the platform's primary command modifier and Shift (Ctrl+Shift+O, ⌘⇧O).</summary>
    HotKeyGesture DefaultGesture { get; }

    /// <summary>The head's palette window, set by <see cref="CommandPaletteController"/>; used for the head's own key conflicts.</summary>
    ICommandPaletteHost? Host { get; set; }

    /// <summary>Reads accounts, folders, settings and usage again. Called each time the palette opens.</summary>
    Task RefreshIndexAsync(CancellationToken cancellationToken = default);

    /// <summary>The rows for <paramref name="text"/>, headers included, in display order.</summary>
    Task<List<CommandPaletteRowViewModel>> QueryAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs the row. A toggle flips in place (<see cref="CommandPaletteOutcome.KeepOpen"/>), a choice asks for its
    /// value (<see cref="CommandPaletteOutcome.EditChoice"/>, nothing runs), anything else runs and closes.
    /// </summary>
    Task<CommandPaletteOutcome> ExecuteAsync(CommandPaletteRowViewModel row);

    /// <summary>Applies a choice value at once and records the use.</summary>
    Task SetChoiceAsync(CommandPaletteRowViewModel row, string optionValue);

    /// <summary>Pins or unpins the row. False when a ninth pin was refused.</summary>
    Task<bool> TogglePinAsync(CommandPaletteRowViewModel row);

    Task MovePinAsync(CommandPaletteRowViewModel row, int delta);

    /// <summary>Forgets recent items and use counts; pins stay.</summary>
    Task ClearHistoryAsync();

    /// <summary>Null when <paramref name="gesture"/> can open the palette, otherwise the message that explains why not.</summary>
    Task<string?> GetShortcutConflictAsync(HotKeyGesture gesture);

    /// <summary>True when the palette is on and <paramref name="key"/> with <paramref name="modifiers"/> is its shortcut.</summary>
    bool IsPaletteGesture(string key, ModifierKeys modifiers);

    /// <summary>The gesture as the platform writes it: Ctrl+Shift+O, or ⇧⌘O where the primary modifier is Command.</summary>
    string FormatGesture(HotKeyGesture gesture);
}

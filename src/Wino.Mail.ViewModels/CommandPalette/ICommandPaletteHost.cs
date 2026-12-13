#nullable enable
using System;
using Wino.Core.Domain.Models;

namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>The head's palette window. One implementation per head; <see cref="CommandPaletteController"/> drives it.</summary>
public interface ICommandPaletteHost
{
    void Show();

    void Hide();

    /// <summary>False while the app is locked or there is no main window to act on.</summary>
    bool CanOpen { get; }

    /// <summary>The name of the head's fixed command that already uses <paramref name="gesture"/>, or null.</summary>
    string? FindPlatformConflict(HotKeyGesture gesture);

    /// <summary>The palette window lost focus; the palette closes (light dismiss).</summary>
    event EventHandler Deactivated;
}

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using WinUIEx;
using Wino.Core.Domain.Enums;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Models;

namespace Wino.Mail.WinUI.Services;

/// <summary>
/// The live shell windows of the process. Each mode can be shown by at most one of them; <see cref="Current"/> is
/// the shell that process-wide requests (navigation without a window, info bars, back) act on.
/// </summary>
public sealed class ShellWindowRegistry
{
    public const string FirstSlotName = "Shell";

    private readonly IWinoWindowManager _windowManager;
    private ShellWindow? _lastActiveShell;

    /// <summary>Raised when <see cref="Current"/> may have changed. Handlers re-read it.</summary>
    public event EventHandler? CurrentChanged;

    public ShellWindowRegistry(IWinoWindowManager windowManager)
    {
        _windowManager = windowManager;
        _windowManager.ActiveWindowChanged += WindowManagerActiveWindowChanged;
        _windowManager.WindowRemoved += WindowManagerWindowRemoved;
    }

    /// <summary>Shell windows that are open and not closing.</summary>
    public IReadOnlyList<ShellWindow> All
        => _windowManager.GetWindows()
            .OfType<ShellWindow>()
            .Where(window => !window.IsPreparedForClose)
            .ToList();

    public bool HasAny => All.Count > 0;

    /// <summary>The active shell window, else the last activated one that is still open, else the first one.</summary>
    public ShellWindow? Current
    {
        get
        {
            var windows = All;

            if (_windowManager.ActiveWindow is ShellWindow active && windows.Contains(active))
                return active;

            if (_lastActiveShell != null && windows.Contains(_lastActiveShell))
                return _lastActiveShell;

            return windows.FirstOrDefault();
        }
    }

    public ShellWindow? Find(WinoApplicationMode mode)
        => All.FirstOrDefault(window => window.State.Mode == mode);

    /// <summary>The window that shows the mode, else the window that shows Settings and came from that mode.</summary>
    public ShellWindow? FindHome(WinoApplicationMode mode)
        => Find(mode) ?? All.FirstOrDefault(window => window.State.Mode == WinoApplicationMode.Settings && window.State.HomeMode == mode);

    public ShellWindow? FindFor(XamlRoot? xamlRoot)
        => xamlRoot == null ? null : All.FirstOrDefault(window => ReferenceEquals(window.Content?.XamlRoot, xamlRoot));

    public bool HasOther(ShellWindow window)
        => All.Any(other => !ReferenceEquals(other, window));

    /// <summary>The window manager name of a new shell window. The first slot keeps the name of the only window.</summary>
    public string NextSlotName()
    {
        for (var index = 1; ; index++)
        {
            var name = index == 1 ? FirstSlotName : $"{FirstSlotName}.{index}";

            if (_windowManager.GetWindow(WinoWindowKind.Shell, name) == null)
                return name;
        }
    }

    /// <summary>
    /// The name a shell window saves its position under. With separate mode windows every mode has its own place.
    /// Without them the first window keeps one place for all modes, and an extra window uses the place of its mode.
    /// </summary>
    public static string GetPersistenceId(string slotName, WinoApplicationMode mode, bool isSeparateModeWindowsEnabled)
    {
        var usesMainPlace = isSeparateModeWindowsEnabled ? mode == WinoApplicationMode.Mail : slotName == FirstSlotName;
        return usesMainPlace ? "WinoShellWindow" : $"WinoShellWindow.{mode}";
    }

    private void WindowManagerActiveWindowChanged(object? sender, WindowEx? window)
    {
        if (window is ShellWindow shellWindow)
            _lastActiveShell = shellWindow;

        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void WindowManagerWindowRemoved(object? sender, WindowEx window)
    {
        if (ReferenceEquals(_lastActiveShell, window))
            _lastActiveShell = null;

        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }
}

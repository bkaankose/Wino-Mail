using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WinUIEx;
using Wino.Mail.WinUI.Models;

namespace Wino.Mail.WinUI.Interfaces;

public interface IWinoWindowManager
{
    event EventHandler<WindowEx?> ActiveWindowChanged;
    event EventHandler<WindowEx> WindowRemoved;

    WindowEx? ActiveWindow { get; }
    WindowEx CreateWindow(WinoWindowKind kind, Func<WindowEx> factory, string? name = null);

    /// <summary>
    /// Brings the window of the given kind to the front, creating it through <paramref name="factory"/>
    /// when it does not exist yet. A new window gets the active theme applied before it is shown,
    /// so it never flashes with the wrong resources or backdrop.
    /// </summary>
    Task<WindowEx> ShowThemedWindowAsync(WinoWindowKind kind, Func<WindowEx> factory, string? name = null);
    WindowEx? GetWindow(WinoWindowKind kind, string? name = null);
    WindowEx? GetWindow(string name);
    IReadOnlyList<WindowEx> GetWindows();
    IReadOnlyList<WindowEx> GetWindows(WinoWindowKind kind);

    /// <summary>Moves a tracked window to a new name. Returns false when another window already has that name.</summary>
    bool RenameWindow(WindowEx window, string name);
    void ActivateWindow(WindowEx window);
    bool ActivateWindow(WinoWindowKind kind, string? name = null);
    void HideWindow(WindowEx window);
    bool HideWindow(WinoWindowKind kind, string? name = null);
}

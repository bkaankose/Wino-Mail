using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Navigation;

namespace Wino.Mail.WinUI.Interfaces;

/// <summary>
/// Window-explicit navigation for the shell windows. <see cref="ActivateMode"/> is the one place that keeps each mode
/// in at most one window: a mode another window shows is focused there instead of being switched to here.
/// </summary>
public interface IShellWindowNavigation
{
    /// <summary>
    /// Shows <paramref name="mode"/> in <paramref name="window"/>, or focuses the window that already shows it and
    /// hands it the activation parameter. Returns false while <paramref name="window"/> shows the app lock.
    /// </summary>
    bool ActivateMode(ShellWindow window, WinoApplicationMode mode, ShellModeActivationContext? activationContext);

    bool CanGoBack(ShellWindow window);

    Task<bool> GoBackAsync(ShellWindow window, NavigationTransitionEffect effect);
}

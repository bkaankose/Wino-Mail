using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Interfaces;

public interface IShortcutPlatformService
{
    ModifierKeys PrimaryCommandModifier { get; }
    bool IsShiftKeyPressed();

    /// <summary>
    /// The operating system or UI framework takes this key before the app sees it, so no shortcut may use it.
    /// </summary>
    bool IsReservedByPlatform(string key, ModifierKeys modifierKeys) => false;
}

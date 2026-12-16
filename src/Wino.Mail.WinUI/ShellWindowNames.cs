using Wino.Core.Domain.Enums;

namespace Wino.Mail.WinUI;

/// <summary>
/// Names of shell windows when each mode has its own window. The single-window shell keeps the
/// window manager's default name.
/// </summary>
internal static class ShellWindowNames
{
    public static string For(WinoApplicationMode mode) => mode switch
    {
        WinoApplicationMode.Calendar => "Calendar",
        WinoApplicationMode.Contacts => "Contacts",
        WinoApplicationMode.Tasks => "Tasks",
        _ => "Mail"
    };
}

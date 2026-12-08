using Wino.Presentation.Linux;
using Wino.Tuval.Primitives;

namespace Wino.Mail.Linux.Rendering;

/// <summary>One row of an engine menu. A null row in the list is a separator.</summary>
internal sealed record EngineMenuEntry(string Text, Action Run, bool IsEnabled = true);

/// <summary>
/// The menu over a mail view in the reader and the composer (Windows and Android EngineContextMenu): the engine's
/// <c>ContextMenuRequest</c> becomes the head's <see cref="WinoMenu"/>, shown at the pressed point of the view's focus widget.
/// </summary>
internal static class EngineContextMenu
{
#if DEBUG
    /// <summary>The rows of the menu shown last, for diagnostics.</summary>
    public static string LastMenu { get; private set; } = string.Empty;
#endif

    public static WinoMenuPopover? Show(Gtk.Widget anchor, PxPoint? point, IReadOnlyList<EngineMenuEntry?> entries)
    {
        var builder = WinoMenus.Create();
        var hasItems = false;
        var separatorPending = false;
        foreach (var entry in entries)
        {
            if (entry is null)
            {
                separatorPending = hasItems;
                continue;
            }
            if (separatorPending) builder.Separator();
            separatorPending = false;
            builder.Item(entry.Text, entry.Run, entry.IsEnabled);
            hasItems = true;
        }
        var menu = builder.Build();
#if DEBUG
        LastMenu = string.Join(" | ", entries.Select(static entry => entry is null ? "-" : entry.Text + (entry.IsEnabled ? string.Empty : "[disabled]")));
#endif
        if (menu.IsEmpty)
        {
            menu.Dispose();
            return null;
        }
        return ContextMenu.Show(anchor, menu, point?.X, point?.Y);
    }
}

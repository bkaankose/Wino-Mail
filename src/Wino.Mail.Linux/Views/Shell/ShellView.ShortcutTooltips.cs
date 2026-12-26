using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Views.Mail;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Shell;

/// <summary>
/// The New mail, New event and New contact rows of the sidebar name their shortcut in a tooltip (Windows
/// <c>ShortcutToolTip</c> on the same items), and follow the shortcuts set in Settings.
/// </summary>
internal sealed partial class ShellView
{
    private void WireShortcutTooltips()
    {
        if (_services.GetService<IKeyboardShortcutService>() is not { } shortcuts) return;
        _sidebar.ShortcutTooltip = item => item switch
        {
            NewCalendarEventMenuItem => ShortcutTooltip(shortcuts, Translator.CalendarEventCompose_NewEventButton, KeyboardShortcutAction.NewEvent, WinoApplicationMode.Calendar),
            NewMailMenuItem => ShortcutTooltip(shortcuts, Translator.MenuNewMail, KeyboardShortcutAction.NewMail, WinoApplicationMode.Mail),
            NewContactMenuItem => ShortcutTooltip(shortcuts, Translator.ContactsPane_NewContact, KeyboardShortcutAction.NewContact, WinoApplicationMode.Contacts),
            _ => null,
        };
        var self = new WeakReference<ShellView>(this);
        EventHandler changed = (_, _) =>
        {
            if (self.TryGetTarget(out var view)) view.RunOnUI(() => view._sidebar.Reload());
        };
        shortcuts.KeyboardShortcutsChanged += changed;
        Bindings.Own(new ActionDisposable(() => shortcuts.KeyboardShortcutsChanged -= changed));
    }

    private static string? ShortcutTooltip(IKeyboardShortcutService shortcuts, string title, KeyboardShortcutAction action, WinoApplicationMode mode)
        => MailShortcutHints.Accelerator(shortcuts, action, mode, KeyboardShortcutInputContext.List) is { } accelerator
            ? $"{title} ({WinoMenus.AcceleratorLabel(accelerator)})"
            : null;
}

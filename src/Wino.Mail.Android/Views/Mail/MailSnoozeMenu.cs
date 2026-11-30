using Android.Views;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Reminders;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>
/// The Snooze submenu of the list's More menu and the reader's More menu (Windows MailContextFlyoutBuilder.CreateSnoozeItem):
/// Unsnooze for a snoozed conversation, the presets with their computed time, and "Pick a date and time", which opens the
/// Snooze until dialog at its pickers. A popup menu row has no trailing slot, so the time follows the name.
/// </summary>
internal static class MailSnoozeMenu
{
    /// <param name="register">Stores an action and returns the menu item id that runs it.</param>
    /// <param name="snooze">Snoozes until the given UTC time; null asks for a date and time.</param>
    public static void Add(IMenu menu, int groupId, int order, bool enabled, bool offerUnsnooze, Func<Action, int> register,
        Action unsnooze, Action<DateTime?> snooze)
    {
        if (menu.AddSubMenu(groupId, register(static () => { }), order, Translator.MailOperation_Snooze) is not { } submenu) return;
        submenu.Item?.SetEnabled(enabled);
        submenu.SetHeaderTitle(Translator.MailOperation_Snooze);

        const int UnsnoozeGroup = 1, PresetGroup = 2, CustomGroup = 3;
        int childOrder = 0;
        if (offerUnsnooze) submenu.Add(UnsnoozeGroup, register(unsnooze), childOrder++, Translator.MailOperation_Unsnooze);

        var now = DateTime.Now;
        foreach (var preset in SnoozePresets.ForMail(now))
        {
            var untilUtc = DateTime.SpecifyKind(preset.Local, DateTimeKind.Local).ToUniversalTime();
            submenu.Add(PresetGroup, register(() => snooze(untilUtc)), childOrder++, $"{preset.Title} · {SnoozePresets.FormatShort(preset.Local, now)}");
        }
        submenu.Add(CustomGroup, register(() => snooze(null)), childOrder, Translator.ToDoPage_ReminderPickDateTime);
        AndroidX.Core.View.MenuCompat.SetGroupDividerEnabled(submenu, true);
    }

    /// <summary>
    /// The Remind me if no reply submenu (Windows MailContextFlyoutBuilder.CreateFollowUpItem): Cancel reminder for a
    /// message that has one, the waiting times with their moment, and "Pick a date and time", which opens the reminder
    /// dialog at its pickers.
    /// </summary>
    /// <param name="register">Stores an action and returns the menu item id that runs it.</param>
    /// <param name="followUp">Reminds at the given UTC time; null asks for a date and time.</param>
    public static void AddFollowUp(IMenu menu, int groupId, int order, bool enabled, bool offerCancel, Func<Action, int> register,
        Action cancel, Action<DateTime?> followUp)
    {
        if (menu.AddSubMenu(groupId, register(static () => { }), order, Translator.MailOperation_FollowUp) is not { } submenu) return;
        submenu.Item?.SetEnabled(enabled);
        submenu.SetHeaderTitle(Translator.MailOperation_FollowUp);

        const int CancelGroup = 1, PresetGroup = 2, CustomGroup = 3;
        int childOrder = 0;
        if (offerCancel) submenu.Add(CancelGroup, register(cancel), childOrder++, Translator.MailOperation_CancelFollowUp);

        var now = DateTime.Now;
        foreach (var preset in FollowUpPresets.For(now))
        {
            var dueUtc = DateTime.SpecifyKind(preset.Local, DateTimeKind.Local).ToUniversalTime();
            submenu.Add(PresetGroup, register(() => followUp(dueUtc)), childOrder++, $"{preset.Title} · {SnoozePresets.FormatShort(preset.Local, now)}");
        }
        submenu.Add(CustomGroup, register(() => followUp(null)), childOrder, Translator.ToDoPage_ReminderPickDateTime);
        AndroidX.Core.View.MenuCompat.SetGroupDividerEnabled(submenu, true);
    }
}

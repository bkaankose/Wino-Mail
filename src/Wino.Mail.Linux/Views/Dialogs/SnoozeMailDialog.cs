using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Reminders;
using Wino.Mail.Controls.Linux.Calendar;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// Snooze until, Send later and Remind me if no reply (Windows SnoozeMailDialog, macOS SnoozeMailSheet): the presets with
/// their time, which close the dialog at once, then a date and a time that the confirm button takes and that must lie
/// in the future. Cancel and the confirm button, the confirm button the default.
/// </summary>
internal static class SnoozeMailDialog
{
    /// <summary>The chosen wake time in UTC, or null when the user cancels. Main thread.</summary>
    public static async Task<DateTime?> ShowAsync(Gtk.Widget owner, bool startAtCustomTime, string? dialogTitle = null, string? confirmText = null,
        bool isFollowUp = false)
    {
        var now = DateTime.Now;
        var title = dialogTitle ?? Translator.MailSnooze_DialogTitle;
        var form = new FormDialog(title, null, confirmText ?? Translator.MailOperation_Snooze);
        DateTime? chosenLocal = null;

        var presets = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        presets.AddCssClass("card");
        WinoA11y.Label(presets, title);
        var presetButtons = new List<(string Kind, Gtk.Button Button)>();
        var presetTimes = isFollowUp
            ? FollowUpPresets.For(now).Select(static preset => (Kind: preset.Kind.ToString(), preset.Title, preset.Local))
            : SnoozePresets.ForMail(now).Select(static preset => (Kind: preset.Kind.ToString(), preset.Title, preset.Local));
        var glyph = isFollowUp ? WinoIconGlyph.Reminder : WinoIconGlyph.Clock;
        foreach (var preset in presetTimes)
        {
            var timeText = SnoozePresets.FormatShort(preset.Local, now);
            var icon = WinoIcons.Label(glyph, 16);
            icon.SetCanTarget(false);
            var presetTitle = Gtk.Label.New(preset.Title);
            presetTitle.SetXalign(0);
            presetTitle.SetHexpand(true);
            var time = Gtk.Label.New(timeText);
            time.AddCssClass("caption");
            time.AddCssClass("dim-label");
            time.AddCssClass("numeric");
            var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
            content.SetMarginTop(6);
            content.SetMarginBottom(6);
            content.Append(icon);
            content.Append(presetTitle);
            content.Append(time);
            var button = Gtk.Button.New();
            button.AddCssClass("flat");
            button.SetChild(content);
            WinoA11y.Label(button, $"{preset.Title}, {timeText}");
            var local = preset.Local;
            form.Own(GtkSignals.OnClicked(button, () =>
            {
                chosenLocal = local;
                form.Close(true);
            }));
            presets.Append(button);
            presetButtons.Add((preset.Kind, button));
        }
        form.Add(presets);

        var pickCaption = Gtk.Label.New(Translator.ToDoPage_ReminderPickDateTime);
        pickCaption.SetXalign(0);
        pickCaption.AddCssClass("heading");
        form.Add(pickCaption);

        var initial = isFollowUp
            ? now.AddDays(3).AddSeconds(-now.Second)
            : SnoozePresets.Resolve(SnoozePresetKind.TomorrowMorning, now) ?? now.AddDays(1);
        var calendar = Gtk.Calendar.New();
        // Day 1 first: moving 31 January to February must never pass through an invalid date. The month is 0-based.
        calendar.SetDay(1);
        calendar.SetYear(initial.Year);
        calendar.SetMonth(initial.Month - 1);
        calendar.SetDay(initial.Day);
        WinoA11y.Label(calendar, Translator.ToDoPage_ReminderPickDateTime);
        var timePicker = new WinoTimePicker(Translator.ToDoPage_ReminderPickDateTime) { Time = initial.TimeOfDay };
        timePicker.Root.SetHalign(Gtk.Align.Start);
        form.Own(timePicker);
        form.Add(calendar);
        form.Add(timePicker.Root);

        form.Own(GtkSignals.Connect<Gtk.Calendar>(h => calendar.OnDaySelected += h, h => calendar.OnDaySelected -= h, (_, _) => form.ShowError(null)));
        EventHandler<TimeSpan> timeChanged = (_, _) => form.ShowError(null);
        timePicker.TimeChanged += timeChanged;

        DateTime Picked()
        {
            var date = calendar.GetDate();
            return new DateTime(date.GetYear(), date.GetMonth(), date.GetDayOfMonth()).Add(timePicker.Time);
        }

        form.Validate = () => Picked() <= DateTime.Now ? Translator.MailSnooze_PastTimeError : null;
        form.SetInitialFocus(startAtCustomTime || presetButtons.Count == 0 ? calendar : presetButtons[0].Button);

#if DEBUG
        Debug = new DebugForm(form, () => $"presets=[{string.Join(", ", presetButtons.Select(pair => pair.Kind))}] picked={Picked():yyyy-MM-ddTHH:mm} error='{form.ErrorText}'",
            kind => presetButtons.FirstOrDefault(pair => string.Equals(pair.Kind, kind, StringComparison.OrdinalIgnoreCase)).Button?.Activate(),
            value =>
            {
                calendar.SetDay(1);
                calendar.SetYear(value.Year);
                calendar.SetMonth(value.Month - 1);
                calendar.SetDay(value.Day);
                timePicker.SetFromUser(value.TimeOfDay);
            });
#endif
        try
        {
            if (!await form.PresentAsync(owner)) return null;
            var local = chosenLocal ?? Picked();
            return DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();
        }
        finally
        {
            timePicker.TimeChanged -= timeChanged;
#if DEBUG
            if (ReferenceEquals(Debug?.Form, form)) Debug = null;
#endif
        }
    }

#if DEBUG
    /// <param name="PickPreset">Clicks the preset of that <see cref="SnoozePresetKind"/> or <see cref="FollowUpPresetKind"/> name.</param>
    /// <param name="SetCustom">Sets the date and the time as the user does.</param>
    internal sealed record DebugForm(FormDialog Form, Func<string> Describe, Action<string> PickPreset, Action<DateTime> SetCustom);

    internal static DebugForm? Debug { get; private set; }
#endif
}

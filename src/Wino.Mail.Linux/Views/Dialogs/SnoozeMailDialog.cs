using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Reminders;
using Wino.Mail.Controls.Linux.Calendar;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.Linux;
using Wino.Services.Interfaces;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// Snooze until, Send later and Remind me if no reply (Windows SnoozeMailDialog, macOS SnoozeMailSheet): the presets with
/// their time, which close the dialog at once, then a date and a time that the confirm button takes and that must lie
/// in the future. Cancel and the confirm button, the confirm button the default. With AI Features on, a typed date or
/// time ("friday 9am", "in 2 hours") fills the date and the time at once (<see cref="TypedTimeSuggestion"/>, the
/// AutoFill style: the pickers show the result, so no line repeats it); Esc in the box takes it back first.
/// </summary>
internal static class SnoozeMailDialog
{
    /// <summary>The chosen wake time in UTC, or null when the user cancels. Main thread.</summary>
    public static async Task<DateTime?> ShowAsync(Gtk.Widget owner, bool startAtCustomTime, string? dialogTitle = null, string? confirmText = null,
        bool isFollowUp = false, ILocalAiService? localAi = null)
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

        // The typed date or time box sits above the pickers it fills; it is built with them below.
        var typedSlot = Adw.Bin.New();
        typedSlot.SetVisible(false);
        form.Add(typedSlot);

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

        var typed = new TypedTimeSuggestion(localAi, RunOnMainLoopAsync, () => TimeOnly.FromTimeSpan(timePicker.Time));
        (DateTime Date, TimeSpan Time)? beforeTyped = null;
        var isFillingTyped = false;

        void PickerChanged()
        {
            form.ShowError(null);
            // A time picked by hand is the user's: Esc in the box no longer puts the earlier one back.
            if (!isFillingTyped) beforeTyped = null;
        }

        form.Own(GtkSignals.Connect<Gtk.Calendar>(h => calendar.OnDaySelected += h, h => calendar.OnDaySelected -= h, (_, _) => PickerChanged()));
        EventHandler<TimeSpan> timeChanged = (_, _) => PickerChanged();
        timePicker.TimeChanged += timeChanged;

        DateTime Picked()
        {
            var date = calendar.GetDate();
            return new DateTime(date.GetYear(), date.GetMonth(), date.GetDayOfMonth()).Add(timePicker.Time);
        }

        void SetPickers(DateTime local)
        {
            isFillingTyped = true;
            try
            {
                calendar.SetDay(1);
                calendar.SetYear(local.Year);
                calendar.SetMonth(local.Month - 1);
                calendar.SetDay(local.Day);
                timePicker.SetFromUser(local.TimeOfDay);
            }
            finally { isFillingTyped = false; }
        }

        bool RestorePickers()
        {
            if (beforeTyped is not { } before) return false;
            beforeTyped = null;
            SetPickers(before.Date.Add(before.Time));
            return true;
        }

        var typedEntry = Gtk.Entry.New();
        var typedCaption = Gtk.Button.New();
        if (typed.IsActive)
        {
            var typedHeader = Gtk.Label.New(Translator.TypedTime_Header);
            typedHeader.SetXalign(0);
            typedHeader.AddCssClass("heading");
            typedEntry.SetPlaceholderText(Translator.TypedTime_Placeholder);
            WinoA11y.Label(typedEntry, Translator.TypedTime_Header);
            // The caption asks about an unsure time ("Did you mean …?"); a click fills it. A past time only says so.
            typedCaption.AddCssClass("flat");
            typedCaption.AddCssClass("caption");
            typedCaption.SetHalign(Gtk.Align.Start);
            typedCaption.SetVisible(false);
            var typedBox = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
            typedBox.Append(typedHeader);
            typedBox.Append(typedEntry);
            typedBox.Append(typedCaption);
            typedSlot.SetChild(typedBox);
            typedSlot.SetVisible(true);

            EventHandler<TypedTime> resolved = (_, time) =>
            {
                beforeTyped ??= (Picked().Date, Picked().TimeOfDay);
                SetPickers(time.Local);
                typedEntry.Announce(string.Format(System.Globalization.CultureInfo.CurrentCulture, Translator.TypedTime_FilledFormat, time.ValueText),
                    Gtk.AccessibleAnnouncementPriority.Medium);
            };
            EventHandler cleared = (_, _) => RestorePickers();
            System.ComponentModel.PropertyChangedEventHandler resultChanged = (_, args) =>
            {
                if (args.PropertyName != nameof(TypedTimeSuggestion.Message)) return;
                typedCaption.SetLabel(typed.Message);
                typedCaption.SetSensitive(typed.IsUnsure);
                WinoA11y.Label(typedCaption, typed.Message);
                typedCaption.SetVisible(typed.HasMessage);
            };
            typed.Resolved += resolved;
            typed.Cleared += cleared;
            typed.PropertyChanged += resultChanged;
            form.Own(new ActionDisposable(() =>
            {
                typed.Resolved -= resolved;
                typed.Cleared -= cleared;
                typed.PropertyChanged -= resultChanged;
            }));
            form.Own(GtkSignals.OnChanged(typedEntry, () => typed.TextChanged(typedEntry.GetText())));
            form.Own(GtkSignals.OnClicked(typedCaption, typed.AcceptUnsure));
            form.Own(GtkSignals.Connect<Gtk.Entry>(h => typedEntry.OnActivate += h, h => typedEntry.OnActivate -= h, (_, _) => _ = SubmitTypedAsync()));
            var keys = Gtk.EventControllerKey.New();
            keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
            typedEntry.AddController(keys);
            // The first Esc takes the filled time back and keeps the text; the next one closes the dialog.
            form.Own(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
                h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h,
                (_, args) => args.Keyval == Gdk.Constants.KEY_Escape && RestorePickers(), false));
        }

        // Enter uses a sure time at once; an unsure or past one stays in the dialog with its caption.
        async Task SubmitTypedAsync()
        {
            if (string.IsNullOrWhiteSpace(typedEntry.GetText())) return;
            var result = await typed.ResolveNowAsync(typedEntry.GetText());
            if (result is { IsPast: false, Band: SuggestionConfidenceBand.Sure })
            {
                chosenLocal = result.Local;
                form.Close(true);
            }
        }

        form.ValidateAsync = async () =>
        {
            // Text typed faster than the pause is read before the pickers are taken.
            if (typed.IsActive && !string.IsNullOrWhiteSpace(typedEntry.GetText()) && typed.Result is null)
                await typed.ResolveNowAsync(typedEntry.GetText());
            return Picked() <= DateTime.Now ? Translator.MailSnooze_PastTimeError : null;
        };
        form.SetInitialFocus(startAtCustomTime || presetButtons.Count == 0 ? calendar : presetButtons[0].Button);

#if DEBUG
        Debug = new DebugForm(form, () => $"presets=[{string.Join(", ", presetButtons.Select(pair => pair.Kind))}] picked={Picked():yyyy-MM-ddTHH:mm} error='{form.ErrorText}' " +
                                          $"typed={(typed.IsActive ? $"'{typedEntry.GetText()}' result={typed.Result?.ValueText ?? "-"} ({typed.Result?.Confidence:0.00}) caption='{typed.Message}' canRestore={beforeTyped is not null}" : "off")}",
            kind => presetButtons.FirstOrDefault(pair => string.Equals(pair.Kind, kind, StringComparison.OrdinalIgnoreCase)).Button?.Activate(),
            value =>
            {
                calendar.SetDay(1);
                calendar.SetYear(value.Year);
                calendar.SetMonth(value.Month - 1);
                calendar.SetDay(value.Day);
                timePicker.SetFromUser(value.TimeOfDay);
            },
            text =>
            {
                typedEntry.SetText(text);
                typedEntry.SetPosition(-1);
            },
            () => RestorePickers(),
            () => _ = SubmitTypedAsync());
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

    private static Task RunOnMainLoopAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        MainLoop.Post(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        });
        return completion.Task;
    }

#if DEBUG
    /// <param name="PickPreset">Clicks the preset of that <see cref="SnoozePresetKind"/> or <see cref="FollowUpPresetKind"/> name.</param>
    /// <param name="SetCustom">Sets the date and the time as the user does.</param>
    /// <param name="TypeText">Sets the typed date or time box's text; the real text-changed path runs.</param>
    /// <param name="TypedEscape">Esc in the box: takes a filled time back.</param>
    /// <param name="TypedEnter">Enter in the box.</param>
    internal sealed record DebugForm(FormDialog Form, Func<string> Describe, Action<string> PickPreset, Action<DateTime> SetCustom, Action<string> TypeText,
        Action TypedEscape, Action TypedEnter);

    internal static DebugForm? Debug { get; private set; }
#endif
}

using System.Globalization;
using Android.Content;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using Google.Android.Material.CheckBox;
using Google.Android.Material.DatePicker;
using Google.Android.Material.TimePicker;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reminders;
using Wino.Mail.Controls.Android.Settings;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Infrastructure;

/// <summary>
/// The mail triage dialogs (Windows SnoozeMailDialog and BlockSenderDialog): Snooze until with the presets and the
/// Material date and time pickers, and the Block sender confirmation with Block sender as the positive button.
/// </summary>
public sealed partial class AndroidDialogService
{
    public Task<DateTime?> ShowSnoozeDialogAsync(bool startAtCustomTime)
        => ShowTimePickerDialogAsync(startAtCustomTime, Translator.MailSnooze_DialogTitle, Translator.MailOperation_Snooze, false);

    public Task<DateTime?> ShowSendLaterDialogAsync()
        => ShowTimePickerDialogAsync(false, Translator.SendLater_DialogTitle, Translator.SendLater_DialogConfirm, false);

    public Task<DateTime?> ShowFollowUpDialogAsync(bool startAtCustomTime)
        => ShowTimePickerDialogAsync(startAtCustomTime, Translator.MailFollowUp_DialogTitle, Translator.MailFollowUp_DialogPrimaryButton, true);

    /// <summary>Snooze until, Send later and Remind me if no reply share one form: presets, then a date and a time picker.</summary>
    private Task<DateTime?> ShowTimePickerDialogAsync(bool startAtCustomTime, string title, string confirmText, bool isFollowUp)
        => FormAsync<DateTime?>(activity =>
        {
            var now = DateTime.Now;
            var form = new AndroidFormDialog<DateTime?>(activity, title, null, confirmText);

            // From the menu's "Pick a date and time" the presets were just offered, so only the pickers show.
            if (!startAtCustomTime)
            {
                var presets = isFollowUp
                    ? FollowUpPresets.For(now).Select(static preset => (preset.Title, preset.Local))
                    : SnoozePresets.ForMail(now).Select(static preset => (preset.Title, preset.Local));
                foreach (var (presetTitle, local) in presets)
                {
                    form.Add(SnoozePresetRow(activity, presetTitle, SnoozePresets.FormatShort(local, now),
                        () => form.Finish(DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime())), Resource.Dimension.wino_space_hairline);
                }
            }

            var picked = isFollowUp
                ? new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Local).AddDays(3)
                : SnoozePresets.Resolve(SnoozePresetKind.TomorrowMorning, now) ?? now.Date.AddDays(1).AddHours(9);
            form.Add(WinoTokens.Style(new TextView(activity) { Text = Translator.ToDoPage_ReminderPickDateTime }, WinoTextStyle.BodyStrong),
                startAtCustomTime ? 0 : Resource.Dimension.wino_space_l);

            var pickers = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            var date = SettingsBinder.CreateDropdown(activity, 0);
            var time = SettingsBinder.CreateDropdown(activity, 0);
            pickers.AddView(date, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            pickers.AddView(time, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                MarginStart = WinoTokens.Px(activity, Resource.Dimension.wino_space_s)
            });
            form.Add(pickers, Resource.Dimension.wino_space_s);

            void Render()
            {
                date.Text = picked.ToString("D", CultureInfo.CurrentCulture);
                time.Text = picked.ToString("t", CultureInfo.CurrentCulture);
            }
            Render();

            date.Click += (_, _) => PickSnoozeDate(activity, picked, day =>
            {
                picked = day.Date + picked.TimeOfDay;
                form.ShowError(null);
                Render();
            });
            time.Click += (_, _) => PickSnoozeTime(activity, picked, clock =>
            {
                picked = picked.Date + clock;
                form.ShowError(null);
                Render();
            });

            form.Primary = () =>
            {
                if (picked <= DateTime.Now) form.ShowError(Translator.MailSnooze_PastTimeError);
                else form.Finish(DateTime.SpecifyKind(picked, DateTimeKind.Local).ToUniversalTime());
                return Task.CompletedTask;
            };
            return form;
        }, null);

    public Task<BlockSenderConfirmation> ShowBlockSenderDialogAsync(string address, string deletedFolderName, bool runsOnServer)
        => FormAsync(activity =>
        {
            var culture = CultureInfo.CurrentCulture;
            var form = new AndroidFormDialog<BlockSenderConfirmation>(activity,
                string.Format(culture, Translator.BlockSender_DialogTitle, address),
                string.Format(culture, Translator.BlockSender_DialogMessage, deletedFolderName),
                Translator.MailOperation_BlockSender);
            form.Add(WinoTokens.Style(new TextView(activity) { Text = runsOnServer ? Translator.BlockSender_RunsOnServer : Translator.BlockSender_RunsInWino },
                WinoTextStyle.Caption)).SetTextColor(WinoColors.SecondaryText(activity));
            var moveExisting = form.Add(new MaterialCheckBox(activity) { Text = string.Format(culture, Translator.BlockSender_DeleteExisting, deletedFolderName) });
            form.Primary = () =>
            {
                form.Finish(new BlockSenderConfirmation(true, moveExisting.Checked));
                return Task.CompletedTask;
            };
            return form;
        }, new BlockSenderConfirmation(false, false));

    /// <summary>A preset: the clock glyph, its name and the computed time at the trailing edge; a tap snoozes until then.</summary>
    private static View SnoozePresetRow(Context context, string title, string timeText, Action chosen)
    {
        var row = new LinearLayout(context) { Orientation = Orientation.Horizontal, Clickable = true, Focusable = true };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(WinoUnits.Dp(context, 48));
        row.ContentDescription = $"{title}, {timeText}";
        var attributes = context.ObtainStyledAttributes([global::Android.Resource.Attribute.SelectableItemBackground]);
        row.Background = attributes.GetDrawable(0);
        attributes.Recycle();

        var glyph = new TextView(context) { ImportantForAccessibility = ImportantForAccessibility.No };
        WinoIcons.Apply(glyph, WinoIconGlyph.Clock, 20);
        glyph.SetTextColor(WinoColors.SecondaryText(context));
        row.AddView(glyph, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            MarginEnd = WinoTokens.Px(context, Resource.Dimension.wino_space_l)
        });

        var label = WinoTokens.Style(new TextView(context) { Text = title, ImportantForAccessibility = ImportantForAccessibility.No }, WinoTextStyle.Body);
        row.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var value = WinoTokens.Style(new TextView(context) { Text = timeText, ImportantForAccessibility = ImportantForAccessibility.No }, WinoTextStyle.Caption);
        value.SetTextColor(WinoColors.SecondaryText(context));
        row.AddView(value);

        row.Click += (_, _) => chosen();
        return row;
    }

    private static void PickSnoozeDate(AppCompatActivity activity, DateTime current, Action<DateTime> picked)
    {
        if (activity.SupportFragmentManager is not { IsStateSaved: false } manager) return;
        long Midnight(DateTime day) => new DateTimeOffset(day.Year, day.Month, day.Day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        // The picker works in UTC midnights; today stays selectable in every time zone.
        var constraints = new CalendarConstraints.Builder()
            .SetValidator(DateValidatorPointForward.From(Midnight(DateTime.Today)))
            .Build();
        var picker = MaterialDatePicker.Builder.DatePicker()
            .SetTitleText(Translator.ToDoPage_ReminderPickDateTime)
            .SetSelection(Java.Lang.Long.ValueOf(Midnight(current)))
            .SetCalendarConstraints(constraints)
            .Build();
        picker.AddOnPositiveButtonClickListener(new SnoozeDateListener(milliseconds =>
        {
            var utc = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime;
            picked(new DateTime(utc.Year, utc.Month, utc.Day, 0, 0, 0, DateTimeKind.Local));
        }));
        picker.Show(manager, "wino.snooze.date");
    }

    private static void PickSnoozeTime(AppCompatActivity activity, DateTime current, Action<TimeSpan> picked)
    {
        if (activity.SupportFragmentManager is not { IsStateSaved: false } manager) return;
        var picker = new MaterialTimePicker.Builder()
            .SetTimeFormat(global::Android.Text.Format.DateFormat.Is24HourFormat(activity) ? TimeFormat.Clock24h : TimeFormat.Clock12h)
            .SetHour(current.Hour)
            .SetMinute(current.Minute)
            .SetTitleText(Translator.ToDoPage_ReminderPickDateTime)
            .Build();
        picker.AddOnPositiveButtonClickListener(new SnoozeClickListener(() => picked(new TimeSpan(picker.Hour, picker.Minute, 0))));
        picker.Show(manager, "wino.snooze.time");
    }

    private sealed class SnoozeDateListener(Action<long> picked) : Java.Lang.Object, IMaterialPickerOnPositiveButtonClickListener
    {
        public void OnPositiveButtonClick(Java.Lang.Object? selection)
        {
            if (selection is Java.Lang.Long value) picked(value.LongValue());
        }
    }

    private sealed class SnoozeClickListener(Action action) : Java.Lang.Object, View.IOnClickListener
    {
        public void OnClick(View? v) => action();
    }
}

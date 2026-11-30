using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Reminders;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>One preset row of the snooze dialog.</summary>
public sealed partial class SnoozeDialogPreset
{
    public SnoozeDialogPreset(string title, DateTime local, DateTime nowLocal)
    {
        Title = title;
        Local = local;
        TimeText = SnoozePresets.FormatShort(local, nowLocal);
    }

    public string Title { get; }
    public DateTime Local { get; }
    public string TimeText { get; }
    public string AccessibleName => $"{Title}, {TimeText}";
}

/// <summary>
/// Asks until when a conversation is snoozed, when a draft is sent later, or by when a sent message should get a reply.
/// A preset row closes the dialog at once; the primary button takes the picked date and time, which must lie in the
/// future.
/// </summary>
public sealed partial class SnoozeMailDialog : ContentDialog
{
    private readonly bool _startAtCustomTime;

    public SnoozeMailDialog(bool startAtCustomTime, string? dialogTitle = null, string? confirmButtonText = null, bool isFollowUp = false)
    {
        _startAtCustomTime = startAtCustomTime;
        DialogTitle = dialogTitle ?? Translator.MailSnooze_DialogTitle;
        ConfirmButtonText = confirmButtonText ?? Translator.MailOperation_Snooze;

        var now = DateTime.Now;
        if (isFollowUp)
        {
            foreach (var preset in FollowUpPresets.For(now))
            {
                Presets.Add(new SnoozeDialogPreset(preset.Title, preset.Local, now));
            }
        }
        else
        {
            foreach (var preset in SnoozePresets.ForMail(now))
            {
                Presets.Add(new SnoozeDialogPreset(preset.Title, preset.Local, now));
            }
        }

        InitializeComponent();

        var initial = isFollowUp
            ? now.AddDays(3)
            : SnoozePresets.Resolve(SnoozePresetKind.TomorrowMorning, now) ?? now.AddDays(1);
        SnoozeDatePicker.Date = new DateTimeOffset(initial.Date);
        SnoozeTimePicker.Time = isFollowUp ? new TimeSpan(initial.Hour, initial.Minute, 0) : initial.TimeOfDay;
    }

    internal List<SnoozeDialogPreset> Presets { get; } = [];

    internal string DialogTitle { get; }

    internal string ConfirmButtonText { get; }

    /// <summary>The chosen wake time in UTC; null when the dialog was cancelled.</summary>
    public DateTime? SelectedUntilUtc { get; private set; }

    private void DialogOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (_startAtCustomTime)
        {
            SnoozeDatePicker.Focus(FocusState.Programmatic);
        }
        else
        {
            PresetList.Focus(FocusState.Programmatic);
        }
    }

    private void PresetClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not SnoozeDialogPreset preset) return;

        SelectedUntilUtc = DateTime.SpecifyKind(preset.Local, DateTimeKind.Local).ToUniversalTime();
        Hide();
    }

    private void SnoozeClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var picked = SnoozeDatePicker.Date.Date + SnoozeTimePicker.Time;
        if (picked <= DateTime.Now)
        {
            args.Cancel = true;
            PastTimeErrorText.Visibility = Visibility.Visible;
            return;
        }

        SelectedUntilUtc = DateTime.SpecifyKind(picked, DateTimeKind.Local).ToUniversalTime();
    }

    private void PickedDateChanged(object sender, DatePickerValueChangedEventArgs e)
        => PastTimeErrorText.Visibility = Visibility.Collapsed;

    private void PickedTimeChanged(object sender, TimePickerValueChangedEventArgs e)
        => PastTimeErrorText.Visibility = Visibility.Collapsed;
}

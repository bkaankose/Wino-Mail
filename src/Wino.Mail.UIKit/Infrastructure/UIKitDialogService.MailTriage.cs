using System.Globalization;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reminders;
using Wino.Mail.Controls.UIKit.Extras;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Infrastructure;

/// <summary>
/// The questions behind Snooze and Block sender (Windows SnoozeMailDialog and BlockSenderDialog, Mac
/// AppKitDialogService.MailTriage) as form sheets: Cancel leading, the action trailing as the preferred button.
/// </summary>
public sealed partial class UIKitDialogService
{
    /// <summary>
    /// "Snooze until": a tap on a preset closes the sheet with its time; Snooze takes the picked date and time, which must
    /// lie in the future. "Pick a date and time" opens with the calendar shown.
    /// </summary>
    public Task<DateTime?> ShowSnoozeDialogAsync(bool startAtCustomTime)
        => ShowSnoozePickerAsync(startAtCustomTime, Translator.MailSnooze_DialogTitle, Translator.MailOperation_Snooze, false);

    public Task<DateTime?> ShowSendLaterDialogAsync()
        => ShowSnoozePickerAsync(false, Translator.SendLater_DialogTitle, Translator.SendLater_DialogConfirm, false);

    public Task<DateTime?> ShowFollowUpDialogAsync(bool startAtCustomTime)
        => ShowSnoozePickerAsync(startAtCustomTime, Translator.MailFollowUp_DialogTitle, Translator.MailFollowUp_DialogPrimaryButton, true);

    private Task<DateTime?> ShowSnoozePickerAsync(bool startAtCustomTime, string title, string confirmText, bool isFollowUp)
        => PresentAsync<DateTime?>(async presenter =>
        {
            DateTime? chosen = null;
            var now = DateTime.Now;
            var form = new FormSheet(title, null, confirmText) { PrefersLargeDetent = startAtCustomTime };

            var presetTimes = isFollowUp
                ? FollowUpPresets.For(now).Select(static preset => (preset.Title, preset.Local)).ToList()
                : SnoozePresets.ForMail(now).Select(static preset => (preset.Title, preset.Local)).ToList();

            var presets = WinoLayout.VStack(0);
            presets.Alignment = UIStackViewAlignment.Fill;
            foreach (var preset in presetTimes)
            {
                if (presets.ArrangedSubviews.Length > 0) presets.AddArrangedSubview(new WinoSeparator(leadingInset: 46));
                var untilUtc = DateTime.SpecifyKind(preset.Local, DateTimeKind.Local).ToUniversalTime();
                var row = SnoozePresetRow(preset.Title, SnoozePresets.FormatShort(preset.Local, now), isFollowUp ? WinoIconGlyph.Reminder : WinoIconGlyph.Clock);
                row.Clicked += (_, _) =>
                {
                    chosen = untilUtc;
                    form.Close(true);
                };
                presets.AddArrangedSubview(row);
            }
            var presetCard = new WinoSurfaceView { CornerRadius = 10, Fill = UIColor.SecondarySystemGroupedBackground };
            WinoLayout.Fill(presets, presetCard);
            form.AddRow(null, presetCard);

            var initial = isFollowUp
                ? now.AddDays(3)
                : SnoozePresets.Resolve(SnoozePresetKind.TomorrowMorning, now) ?? now.AddDays(1);
            var picker = new UIDatePicker
            {
                Mode = UIDatePickerMode.DateAndTime,
                PreferredDatePickerStyle = startAtCustomTime ? UIDatePickerStyle.Inline : UIDatePickerStyle.Compact,
                MinuteInterval = 5,
                MinimumDate = (NSDate)now,
                Date = (NSDate)DateTime.SpecifyKind(initial, DateTimeKind.Local),
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            picker.AccessibilityLabel = Translator.ToDoPage_ReminderPickDateTime;
            picker.ValueChanged += (_, _) => form.ShowError(null);
            var pickerRow = WinoLayout.HStack(0, picker, WinoLayout.Spacer());
            pickerRow.Alignment = UIStackViewAlignment.Center;
            var pickerCard = new WinoSurfaceView { CornerRadius = 10, Fill = UIColor.SecondarySystemGroupedBackground };
            WinoLayout.Fill(pickerRow, pickerCard, 8, 12, 8, 12);
            form.AddRow(Translator.ToDoPage_ReminderPickDateTime, pickerCard);

            form.Validate = () => PickedUtc(picker) <= DateTime.UtcNow ? Translator.MailSnooze_PastTimeError : null;

            var confirmed = await form.PresentAsync(presenter);
            if (!confirmed) return null;
            return chosen ?? PickedUtc(picker);
        }, null);

    private static DateTime PickedUtc(UIDatePicker picker) => DateTime.SpecifyKind((DateTime)picker.Date, DateTimeKind.Utc);

    private static WinoPressableView SnoozePresetRow(string title, string time, WinoIconGlyph glyph)
    {
        var icon = new WinoIconView(glyph, 18, WinoStyle.Accent);
        var titleLabel = WinoStyle.Label(title, WinoStyle.Body, WinoStyle.PrimaryText);
        var timeLabel = WinoStyle.Label(time, WinoStyle.Body, WinoStyle.SecondaryText);
        WinoLayout.Priorities(timeLabel, UILayoutConstraintAxis.Horizontal, 1000, 1000);
        var content = WinoLayout.HStack(12, icon, titleLabel, WinoLayout.Spacer(), timeLabel);
        content.Alignment = UIStackViewAlignment.Center;
        var row = new WinoPressableView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(content, row, 12, 16, 12, 16);
        row.HeightAnchor.ConstraintGreaterThanOrEqualTo(48).Active = true;
        row.AccessibilityLabel = $"{title}, {time}";
        return row;
    }

    /// <summary>
    /// "Block {address}?": where the sender's new mail goes, who runs the block, and the "also move" switch (the Windows
    /// checkbox). Block sender is the preferred, trailing button.
    /// </summary>
    public Task<BlockSenderConfirmation> ShowBlockSenderDialogAsync(string address, string deletedFolderName, bool runsOnServer)
        => PresentAsync(async presenter =>
        {
            var form = new FormSheet(Translator.MailOperation_BlockSender, null, Translator.MailOperation_BlockSender);

            var heading = WinoStyle.Label(string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DialogTitle, address), WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
            heading.AccessibilityTraits = UIAccessibilityTrait.Header;
            var message = WinoStyle.Label(string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DialogMessage, deletedFolderName),
                WinoStyle.Subheadline, WinoStyle.PrimaryText, 0);
            var scope = WinoStyle.Label(runsOnServer ? Translator.BlockSender_RunsOnServer : Translator.BlockSender_RunsInWino,
                WinoStyle.Description, WinoStyle.SecondaryText, 0);
            var text = WinoLayout.VStack(WinoStyle.Space2, heading, message, scope);
            text.Alignment = UIStackViewAlignment.Fill;
            form.AddRow(null, text);

            var moveExisting = form.AddSwitch(string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DeleteExisting, deletedFolderName), false);

            var confirmed = await form.PresentAsync(presenter);
            return new BlockSenderConfirmation(confirmed, confirmed && moveExisting.On);
        }, new BlockSenderConfirmation(false, false));
}

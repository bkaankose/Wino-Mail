using System;
using System.Linq;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Reminders;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Dialogs;

/// <summary>
/// "Snooze until", "Send later" and "Remind me if no reply" (Windows SnoozeMailDialog) as a window sheet: the presets
/// with their time close the sheet at once; the confirm button takes the picked date and time, which must lie in the
/// future. Escape cancels, Return confirms, closing the parent cancels.
/// </summary>
internal sealed class SnoozeMailSheet
{
    private const double SheetWidth = 380;

    private readonly NSWindow _sheet;
    private readonly NSDatePicker _picker;
    private readonly NSTextField _error;
    private readonly NSButton _confirm;
    private readonly NSButton _cancel;
    private readonly NSButton? _firstPreset;
    private readonly bool _startAtCustomTime;
    private Action<DateTime?>? _finish;

    public SnoozeMailSheet(bool startAtCustomTime, string? dialogTitle = null, string? confirmButtonText = null, bool isFollowUp = false)
    {
        _startAtCustomTime = startAtCustomTime;
        var title = dialogTitle ?? Translator.MailSnooze_DialogTitle;
        _sheet = new NSWindow(new CGRect(0, 0, SheetWidth, 300), NSWindowStyle.Titled, NSBackingStore.Buffered, false);
        _sheet.ReleaseWhenClosed(false);
        _sheet.Title = title;

        var heading = WinoStyle.Label(title, WinoStyle.Heading);

        var now = DateTime.Now;
        var presets = isFollowUp
            ? FollowUpPresets.For(now).Select(static preset => (preset.Title, preset.Local)).ToList()
            : SnoozePresets.ForMail(now).Select(static preset => (preset.Title, preset.Local)).ToList();
        var presetStack = WinoLayout.VStack(2);
        presetStack.Alignment = NSLayoutAttribute.Leading;
        WinoAccessibility.Label(presetStack, title);
        var font = NSFont.SystemFontOfSize(NSFont.SystemFontSize);
        foreach (var preset in presets)
        {
            var timeText = SnoozePresets.FormatShort(preset.Local, now);
            var local = preset.Local;
            var button = new NSButton
            {
                Title = preset.Title,
                AttributedTitle = TitleWithDetail(preset.Title, timeText, font, SheetWidth - 40 - 40),
                Image = WinoIcons.Image(isFollowUp ? WinoIconGlyph.Reminder : WinoIconGlyph.Clock, 16),
                ImagePosition = NSCellImagePosition.ImageLeading,
                BezelStyle = NSBezelStyle.Recessed,
                ShowsBorderOnlyWhileMouseInside = true,
                Alignment = NSTextAlignment.Left,
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            WinoAccessibility.Label(button, $"{preset.Title}, {timeText}");
            button.HeightAnchor.ConstraintEqualTo(28).Active = true;
            button.Activated += (_, _) => _finish?.Invoke(DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime());
            presetStack.AddArrangedSubview(button);
            _firstPreset ??= button;
        }

        var pickHeading = WinoStyle.Label(Translator.ToDoPage_ReminderPickDateTime, WinoStyle.BodyStrong);
        var initial = isFollowUp
            ? now.AddDays(3).AddSeconds(-now.Second)
            : SnoozePresets.Resolve(SnoozePresetKind.TomorrowMorning, now) ?? now.AddDays(1);
        _picker = new NSDatePicker
        {
            DatePickerStyle = NSDatePickerStyle.TextFieldAndStepper,
            DatePickerElements = NSDatePickerElementFlags.YearMonthDateDay | NSDatePickerElementFlags.HourMinute,
            Bezeled = true,
            DateValue = (NSDate)DateTime.SpecifyKind(initial, DateTimeKind.Local),
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(_picker, Translator.ToDoPage_ReminderPickDateTime);
        _picker.Activated += (_, _) => ShowError(false);

        _error = WinoStyle.Label(Translator.MailSnooze_PastTimeError, WinoStyle.Description, WinoStyle.Critical, 0);
        _error.Hidden = true;
        _error.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 40);

        _cancel = new NSButton { Title = Translator.Buttons_Cancel, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\u001b" };
        _confirm = new NSButton { Title = confirmButtonText ?? Translator.MailOperation_Snooze, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\r" };
        var buttons = WinoLayout.HStack(WinoStyle.Space2, WinoLayout.Spacer(), _cancel, _confirm);

        var stack = WinoLayout.VStack(WinoStyle.Space3, heading, presetStack, pickHeading, _picker, _error, buttons);
        stack.Alignment = NSLayoutAttribute.Leading;
        stack.EdgeInsets = new NSEdgeInsets(18, 20, 16, 20);
        foreach (var view in new NSView[] { presetStack, buttons, _error })
            view.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -40).Active = true;
        foreach (var view in presetStack.ArrangedSubviews)
            view.WidthAnchor.ConstraintEqualTo(presetStack.WidthAnchor).Active = true;
        stack.WidthAnchor.ConstraintEqualTo((nfloat)SheetWidth).Active = true;
        WinoLayout.Fill(stack, _sheet.ContentView!);
        _sheet.SetContentSize(stack.FittingSize);
    }

    /// <summary>A menu or button title with a right-aligned secondary detail (the preset's time).</summary>
    public static NSAttributedString TitleWithDetail(string title, string detail, NSFont font, double tabLocation)
    {
        var paragraph = new NSMutableParagraphStyle
        {
            TabStops = [new NSTextTab(NSTextAlignment.Right, (nfloat)tabLocation, new NSDictionary())]
        };
        var text = new NSMutableAttributedString($"{title}\t{detail}", new NSStringAttributes { Font = font, ParagraphStyle = paragraph }.Dictionary);
        text.AddAttribute(NSStringAttributeKey.ForegroundColor, NSColor.SecondaryLabel, new NSRange(title.Length + 1, detail.Length));
        return text;
    }

    /// <summary>The trailing tab position that fits the longest title and detail of a menu.</summary>
    public static double DetailTabLocation(NSFont font, System.Collections.Generic.IEnumerable<(string Title, string Detail)> rows)
    {
        var attributes = new NSStringAttributes { Font = font };
        double titleWidth = 0, detailWidth = 0;
        foreach (var (title, detail) in rows)
        {
            titleWidth = Math.Max(titleWidth, new NSAttributedString(title, attributes).Size.Width);
            detailWidth = Math.Max(detailWidth, new NSAttributedString(detail, attributes).Size.Width);
        }
        return Math.Ceiling(titleWidth + 32 + detailWidth);
    }

    private void ShowError(bool visible) => _error.Hidden = !visible;

    /// <summary>The chosen wake time in UTC; null when the sheet was cancelled.</summary>
    public Task<DateTime?> PresentAsync(NSWindow parent)
    {
        var completion = new TaskCompletionSource<DateTime?>(TaskCreationOptions.RunContinuationsAsynchronously);

        _finish = result =>
        {
            if (!completion.TrySetResult(result)) return;
            parent.EndSheet(_sheet);
        };

        _cancel.Activated += (_, _) => _finish?.Invoke(null);
        _confirm.Activated += (_, _) =>
        {
            var picked = ((DateTime)_picker.DateValue).ToUniversalTime();
            if (picked <= DateTime.UtcNow)
            {
                ShowError(true);
                return;
            }
            _finish?.Invoke(picked);
        };

        _sheet.InitialFirstResponder = _startAtCustomTime || _firstPreset is null ? _picker : _firstPreset;

        NSObject? closing = null;
        closing = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.WillCloseNotification, _ => _finish?.Invoke(null), parent);
        parent.BeginSheet(_sheet, _ =>
        {
            if (closing is not null) { NSNotificationCenter.DefaultCenter.RemoveObserver(closing); closing.Dispose(); closing = null; }
            completion.TrySetResult(null);
            _finish = null;
            _sheet.Dispose();
        });
        return completion.Task;
    }
}

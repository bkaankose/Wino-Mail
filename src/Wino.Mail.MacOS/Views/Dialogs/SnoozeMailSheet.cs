using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Reminders;
using Wino.Mail.MacOS.Views.Suggestions;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.AppKit;
using Wino.Services.Interfaces;

namespace Wino.Mail.MacOS.Views.Dialogs;

/// <summary>
/// "Snooze until", "Send later" and "Remind me if no reply" (Windows SnoozeMailDialog) as a window sheet: the presets
/// with their time close the sheet at once; the confirm button takes the picked date and time, which must lie in the
/// future. Escape cancels, Return confirms, closing the parent cancels. With AI Features on, a typed date or time
/// ("friday 9am") fills the picker at once (<see cref="TypedTimeSuggestion"/>); the picker shows the result, so no line
/// repeats it. An unsure reading is only offered, a time that passed is never used, and the first Esc in the box puts
/// the earlier time back.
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
    private readonly TypedTimeSuggestion _typedTime;
    private readonly NSTextField _typedBox;
    private readonly NSButton _typedUnsure;
    private readonly NSTextField _typedPast;
    private Action<DateTime?>? _finish;
    private DateTime? _beforeTypedTime;
    private bool _isFillingTypedTime;

    public SnoozeMailSheet(bool startAtCustomTime, string? dialogTitle = null, string? confirmButtonText = null, bool isFollowUp = false, ILocalAiService? localAi = null)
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
        _picker.Activated += (_, _) => PickerChanged();

        _typedTime = new TypedTimeSuggestion(localAi, RunOnUiThreadAsync, () => TimeOnly.FromDateTime(((DateTime)_picker.DateValue).ToLocalTime()));
        _typedTime.Resolved += TypedTimeResolved;
        _typedTime.Cleared += (_, _) => RestorePicker();
        _typedTime.PropertyChanged += TypedTimePropertyChanged;

        var typedHeading = WinoStyle.Label(Translator.TypedTime_Header, WinoStyle.Body);
        _typedBox = new NSTextField { PlaceholderString = Translator.TypedTime_Placeholder, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoAccessibility.Label(_typedBox, Translator.TypedTime_Header);
        _typedBox.Changed += (_, _) => _typedTime.TextChanged(_typedBox.StringValue);
        _typedBox.DoCommandBySelector = (_, _, selector) => TypedBoxCommand(selector.Name);
        _typedUnsure = new NSButton
        {
            Bordered = false,
            Title = string.Empty,
            ContentTintColor = NSColor.Link,
            Font = WinoStyle.Caption,
            Hidden = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _typedUnsure.Activated += (_, _) => _typedTime.AcceptUnsure();
        _typedPast = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        _typedPast.Hidden = true;
        _typedPast.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 40);
        // The caption keeps its height, so the picker under it never moves.
        var typedCaption = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        typedCaption.AddSubview(_typedUnsure);
        typedCaption.AddSubview(_typedPast);
        NSLayoutConstraint.ActivateConstraints(
        [
            typedCaption.HeightAnchor.ConstraintGreaterThanOrEqualTo(18),
            _typedUnsure.LeadingAnchor.ConstraintEqualTo(typedCaption.LeadingAnchor),
            _typedUnsure.TopAnchor.ConstraintEqualTo(typedCaption.TopAnchor),
            _typedPast.LeadingAnchor.ConstraintEqualTo(typedCaption.LeadingAnchor),
            _typedPast.TrailingAnchor.ConstraintEqualTo(typedCaption.TrailingAnchor),
            _typedPast.TopAnchor.ConstraintEqualTo(typedCaption.TopAnchor),
            _typedPast.BottomAnchor.ConstraintLessThanOrEqualTo(typedCaption.BottomAnchor)
        ]);
        var typedPanel = WinoLayout.VStack(4, typedHeading, _typedBox, typedCaption);
        typedPanel.Alignment = NSLayoutAttribute.Leading;
        _typedBox.WidthAnchor.ConstraintEqualTo(typedPanel.WidthAnchor).Active = true;
        typedCaption.WidthAnchor.ConstraintEqualTo(typedPanel.WidthAnchor).Active = true;
        typedPanel.Hidden = !_typedTime.IsActive;

        _error = WinoStyle.Label(Translator.MailSnooze_PastTimeError, WinoStyle.Description, WinoStyle.Critical, 0);
        _error.Hidden = true;
        _error.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 40);

        _cancel = new NSButton { Title = Translator.Buttons_Cancel, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\u001b" };
        _confirm = new NSButton { Title = confirmButtonText ?? Translator.MailOperation_Snooze, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\r" };
        var buttons = WinoLayout.HStack(WinoStyle.Space2, WinoLayout.Spacer(), _cancel, _confirm);

        var stack = WinoLayout.VStack(WinoStyle.Space3, heading, presetStack, pickHeading, typedPanel, _picker, _error, buttons);
        stack.Alignment = NSLayoutAttribute.Leading;
        stack.DetachesHiddenViews = true;
        stack.EdgeInsets = new NSEdgeInsets(18, 20, 16, 20);
        foreach (var view in new NSView[] { presetStack, buttons, _error, typedPanel })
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

    /// <summary>
    /// Esc in the box takes the filled time back and keeps the text; the next one cancels the sheet. Return uses a sure
    /// time at once.
    /// </summary>
    private bool TypedBoxCommand(string selector)
    {
        switch (selector)
        {
            case "cancelOperation:":
                if (_beforeTypedTime is not null) RestorePicker();
                else _finish?.Invoke(null);
                return true;
            case "insertNewline:":
                _ = ConfirmAsync(fromTypedBox: true);
                return true;
            default:
                return false;
        }
    }

    private async Task ConfirmAsync(bool fromTypedBox)
    {
        var text = _typedBox.StringValue;
        if (_typedTime.IsActive && !string.IsNullOrWhiteSpace(text))
        {
            if (fromTypedBox)
            {
                // Return in the box uses a sure time at once; an unsure or past one stays in the sheet with its caption.
                var result = await _typedTime.ResolveNowAsync(text);
                if (result is { IsPast: false, Band: SuggestionConfidenceBand.Sure })
                    _finish?.Invoke(DateTime.SpecifyKind(result.Local, DateTimeKind.Local).ToUniversalTime());
                return;
            }

            // Text typed faster than the pause is read before the picker is taken.
            if (_typedTime.Result is null)
                await _typedTime.ResolveNowAsync(text);
        }

        var picked = ((DateTime)_picker.DateValue).ToUniversalTime();
        if (picked <= DateTime.UtcNow)
        {
            ShowError(true);
            return;
        }
        _finish?.Invoke(picked);
    }

    /// <summary>The key that triggered a button came while the typed-time box was being edited.</summary>
    private bool IsKeyInTypedBox()
        => NSApplication.SharedApplication.CurrentEvent is { Type: NSEventType.KeyDown }
           && _sheet.FirstResponder is NSText { WeakDelegate: NSTextField field } && ReferenceEquals(field, _typedBox);

    private void PickerChanged()
    {
        ShowError(false);

        // A time picked by hand is the user's: Esc in the box no longer puts the earlier one back.
        if (!_isFillingTypedTime)
            _beforeTypedTime = null;
    }

    private void TypedTimeResolved(object? sender, TypedTime time)
    {
        _beforeTypedTime ??= (DateTime)_picker.DateValue;
        SetPicker(time.Local);
        ShowError(false);
        SuggestionPresenter.Flash(_picker);
        SuggestionPresenter.Announce(_typedBox, string.Format(CultureInfo.CurrentCulture, Translator.TypedTime_FilledFormat, time.ValueText));
    }

    private void RestorePicker()
    {
        if (_beforeTypedTime is not { } before)
            return;

        _beforeTypedTime = null;
        SetPicker(before.ToLocalTime());
    }

    private void SetPicker(DateTime local)
    {
        _isFillingTypedTime = true;
        try
        {
            _picker.DateValue = (NSDate)DateTime.SpecifyKind(local, DateTimeKind.Local);
        }
        finally
        {
            _isFillingTypedTime = false;
        }
    }

    private void TypedTimePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TypedTimeSuggestion.Message))
            return;

        var message = _typedTime.Message;
        _typedUnsure.Hidden = !_typedTime.IsUnsure;
        _typedPast.Hidden = !_typedTime.IsPast;
        _typedUnsure.Title = _typedTime.IsUnsure ? message : string.Empty;
        _typedPast.StringValue = _typedTime.IsPast ? message : string.Empty;
        WinoAccessibility.Label(_typedUnsure, message);

        if (message.Length > 0)
            SuggestionPresenter.Announce(_typedBox, message);
    }

    private static Task RunOnUiThreadAsync(Action action)
    {
        if (NSThread.IsMain)
        {
            action();
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception exception) { completion.SetException(exception); }
        });
        return completion.Task;
    }

    /// <summary>The typed-time box, for the debug bridge.</summary>
    internal NSTextField TypedBox => _typedBox;

    internal NSDatePicker Picker => _picker;

    internal static SnoozeMailSheet? Current { get; private set; }

    /// <summary>The chosen wake time in UTC; null when the sheet was cancelled.</summary>
    public Task<DateTime?> PresentAsync(NSWindow parent)
    {
        var completion = new TaskCompletionSource<DateTime?>(TaskCreationOptions.RunContinuationsAsynchronously);

        _finish = result =>
        {
            if (!completion.TrySetResult(result)) return;
            parent.EndSheet(_sheet);
        };

        _cancel.Activated += (_, _) =>
        {
            // Esc reaches the Cancel button before the box: the first one takes the filled time back and keeps the text.
            if (IsKeyInTypedBox() && _beforeTypedTime is not null)
            {
                RestorePicker();
                return;
            }
            _finish?.Invoke(null);
        };
        _confirm.Activated += (_, _) => _ = ConfirmAsync(fromTypedBox: IsKeyInTypedBox());

        _sheet.InitialFirstResponder = _startAtCustomTime || _firstPreset is null ? (_typedTime.IsActive ? _typedBox : _picker) : _firstPreset;
        Current = this;

        NSObject? closing = null;
        closing = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.WillCloseNotification, _ => _finish?.Invoke(null), parent);
        parent.BeginSheet(_sheet, _ =>
        {
            if (closing is not null) { NSNotificationCenter.DefaultCenter.RemoveObserver(closing); closing.Dispose(); closing = null; }
            completion.TrySetResult(null);
            _finish = null;
            if (ReferenceEquals(Current, this)) Current = null;
            _typedTime.PropertyChanged -= TypedTimePropertyChanged;
            _sheet.Dispose();
        });
        return completion.Task;
    }
}

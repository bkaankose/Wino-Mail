using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Dialogs;

/// <summary>
/// The Wino Intelligence setup sheet (Windows IntelligenceSetupDialog) over the shared <see cref="IntelligenceSetupWizard"/>:
/// step 1 is a folder table with a Smart labels and a Briefing box per folder, step 2 the start pop-up, the custom date and the
/// quota estimate. Change folders shows step 1 with Save. Escape and Cancel close it without a result.
/// </summary>
internal sealed class IntelligenceSetupSheet
{
    private const double SheetWidth = 520;

    private readonly IntelligenceSetupWizard _wizard;
    private readonly NSWindow _sheet;
    private readonly NSView _foldersStep;
    private readonly NSView _startStep;
    private readonly WinoInfoBar _missingInboxSent;
    private readonly NSPopUpButton _start;
    private readonly NSDatePicker _customDate;
    private readonly NSStackView _customDateRow;
    private readonly NSTextField _estimateHeadline;
    private readonly NSTextField _estimateDetail;
    private readonly NSProgressIndicator _estimating;
    private readonly NSProgressIndicator _quota;
    private readonly NSButton _back;
    private readonly NSButton _cancel;
    private readonly NSButton _primary;
    private readonly List<(IntelligenceSetupFolderItem Item, NSButton SmartLabels, NSButton Briefing)> _rows = [];
    private TaskCompletionSource<IntelligenceSetupDialogResult?>? _completion;
    private NSWindow? _parent;
    private bool _confirming;

    public IntelligenceSetupSheet(IntelligenceSetupWizard wizard)
    {
        _wizard = wizard;
        _sheet = new NSWindow(new CGRect(0, 0, SheetWidth, 300), NSWindowStyle.Titled, NSBackingStore.Buffered, false) { Title = wizard.Title };
        _sheet.ReleaseWhenClosed(false);

        var heading = WinoStyle.Label(wizard.Title, WinoStyle.Heading, WinoStyle.PrimaryText, 0);
        heading.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 40);

        _missingInboxSent = new WinoInfoBar(WinoInfoBarSeverity.Warning, null, Translator.IntelligenceSetup_MissingInboxSent) { IsClosable = false };
        _foldersStep = BuildFoldersStep();

        _start = new NSPopUpButton { PullsDown = false, TranslatesAutoresizingMaskIntoConstraints = false };
        foreach (var option in wizard.StartOptions) _start.Menu!.AddItem(new NSMenuItem(option));
        WinoAccessibility.Label(_start, Translator.IntelligenceSetup_StartTitle);
        _start.Activated += (_, _) => _wizard.SelectedStartIndex = (int)_start.IndexOfSelectedItem;

        _customDate = new NSDatePicker
        {
            DatePickerStyle = NSDatePickerStyle.TextFieldAndStepper,
            DatePickerElements = NSDatePickerElementFlags.YearMonthDateDay,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(_customDate, Translator.IntelligenceSetup_CustomDateName);
        _customDate.Activated += (_, _) => _wizard.CustomDate = new DateTimeOffset(((DateTime)_customDate.DateValue).ToLocalTime().Date);
        var customLabel = WinoStyle.Label(Translator.IntelligenceSetup_CustomDateName, WinoStyle.Body, WinoStyle.SecondaryText);
        _customDateRow = WinoLayout.HStack(WinoStyle.Space2, customLabel, _customDate);
        _customDateRow.Alignment = NSLayoutAttribute.FirstBaseline;

        _estimating = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Spinning, ControlSize = NSControlSize.Small, IsDisplayedWhenStopped = false, Indeterminate = true, TranslatesAutoresizingMaskIntoConstraints = false };
        _estimateHeadline = WinoStyle.Label(string.Empty, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
        _estimateHeadline.AccessibilityRole = NSAccessibilityRoles.StaticTextRole;
        _estimateDetail = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        _estimateDetail.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 40);
        _quota = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Bar, Indeterminate = false, MinValue = 0, MaxValue = 100, TranslatesAutoresizingMaskIntoConstraints = false };
        _quota.AccessibilityLabel = Translator.IntelligenceSetup_EstimateQuotaUnknown;
        _startStep = BuildStartStep();

        _back = new NSButton { Title = Translator.Buttons_Back, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        _back.Activated += (_, _) => _wizard.GoToFoldersStep();
        _cancel = new NSButton { Title = Translator.Buttons_Cancel, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\u001b", TranslatesAutoresizingMaskIntoConstraints = false };
        _cancel.Activated += (_, _) => Finish(null);
        _primary = new NSButton { BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\r", TranslatesAutoresizingMaskIntoConstraints = false };
        _primary.Activated += async (_, _) => await PrimaryAsync();
        var buttons = WinoLayout.HStack(WinoStyle.Space2, _back, WinoLayout.Spacer(), _cancel, _primary);

        var stack = WinoLayout.VStack(WinoStyle.Space3, heading, _foldersStep, _startStep, buttons);
        stack.EdgeInsets = new NSEdgeInsets(18, 20, 16, 20);
        foreach (var view in new NSView[] { heading, _foldersStep, _startStep, buttons })
            view.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -40).Active = true;
        stack.WidthAnchor.ConstraintEqualTo((nfloat)SheetWidth).Active = true;
        WinoLayout.Fill(stack, _sheet.ContentView!);

        _wizard.PropertyChanged += WizardChanged;
        Apply();
    }

    private NSView BuildFoldersStep()
    {
        var title = WinoStyle.Label(Translator.IntelligenceSetup_FoldersTitle, WinoStyle.BodyStrong, WinoStyle.PrimaryText);
        var description = WinoStyle.Label(Translator.IntelligenceSetup_FoldersDescription, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        description.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 40);

        var grid = new NSGridView { TranslatesAutoresizingMaskIntoConstraints = false, RowSpacing = 8, ColumnSpacing = 16 };
        NSTextField Column(string text, NSTextAlignment alignment)
        {
            var label = WinoStyle.Label(text, WinoStyle.CaptionStrong, WinoStyle.SecondaryText);
            label.Alignment = alignment;
            return label;
        }
        grid.AddRow([Column(Translator.IntelligenceSetup_FolderColumn, NSTextAlignment.Left),
            Column(Translator.IntelligenceSetup_SmartLabelsColumn, NSTextAlignment.Center),
            Column(Translator.IntelligenceSetup_BriefingColumn, NSTextAlignment.Center)]);
        foreach (var item in _wizard.Folders)
        {
            var name = WinoStyle.Label(item.DisplayName, WinoStyle.Body, WinoStyle.PrimaryText);
            name.LineBreakMode = NSLineBreakMode.TruncatingTail;
            name.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            var smart = Box(item.SmartLabelsName, item.SmartLabels, on => item.SmartLabels = on);
            var briefing = Box(item.BriefingName, item.Briefing, on => item.Briefing = on);
            var row = grid.AddRow([name, smart, briefing]);
            row.RowAlignment = NSGridRowAlignment.FirstBaseline;
            _rows.Add((item, smart, briefing));
        }
        grid.GetColumn(1).Width = 96;
        grid.GetColumn(2).Width = 96;
        grid.GetColumn(1).X = NSGridCellPlacement.Center;
        grid.GetColumn(2).X = NSGridCellPlacement.Center;
        var header = grid.GetRow(0);
        header.BottomPadding = 2;

        var document = new FlippedView();
        document.AddSubview(grid);
        var scroll = new NSScrollView
        {
            DocumentView = document,
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = false,
            BorderType = NSBorderType.NoBorder,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        NSLayoutConstraint.ActivateConstraints(
        [
            grid.LeadingAnchor.ConstraintEqualTo(document.LeadingAnchor),
            grid.TrailingAnchor.ConstraintEqualTo(document.TrailingAnchor),
            grid.TopAnchor.ConstraintEqualTo(document.TopAnchor),
            grid.BottomAnchor.ConstraintEqualTo(document.BottomAnchor),
            document.WidthAnchor.ConstraintEqualTo(scroll.ContentView.WidthAnchor)
        ]);
        // The table grows with its folders up to 280 pt, then scrolls.
        var height = scroll.HeightAnchor.ConstraintEqualTo(grid.HeightAnchor);
        height.Priority = 500;
        height.Active = true;
        scroll.HeightAnchor.ConstraintLessThanOrEqualTo(280).Active = true;
        WinoAccessibility.Label(scroll, Translator.IntelligenceSetup_FoldersTitle);

        var empty = WinoStyle.Label(Translator.IntelligenceSetup_NoFolders, WinoStyle.Body, WinoStyle.SecondaryText, 0);
        empty.Hidden = _wizard.HasFolders;
        scroll.Hidden = !_wizard.HasFolders;

        var note = WinoStyle.Label(Translator.IntelligenceSetup_ChangeFoldersNote, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        note.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 40);
        note.Hidden = !_wizard.IsFoldersOnly;

        var step = WinoLayout.VStack(WinoStyle.Space2, title, description, scroll, empty, _missingInboxSent, note);
        foreach (var view in new NSView[] { description, scroll, _missingInboxSent, note })
            view.WidthAnchor.ConstraintEqualTo(step.WidthAnchor).Active = true;
        step.SetCustomSpacing((nfloat)WinoStyle.Space3, description);
        return step;
    }

    private NSButton Box(string accessibleName, bool value, Action<bool> changed)
    {
        var box = new NSButton { Title = string.Empty, TranslatesAutoresizingMaskIntoConstraints = false };
        box.SetButtonType(NSButtonType.Switch);
        box.State = value ? NSCellStateValue.On : NSCellStateValue.Off;
        WinoAccessibility.Label(box, accessibleName);
        box.Activated += (_, _) => changed(box.State == NSCellStateValue.On);
        return box;
    }

    private NSView BuildStartStep()
    {
        var title = WinoStyle.Label(Translator.IntelligenceSetup_StartTitle, WinoStyle.BodyStrong, WinoStyle.PrimaryText);
        var description = WinoStyle.Label(Translator.IntelligenceSetup_StartDescription, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        description.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 40);
        var headline = WinoLayout.HStack(WinoStyle.Space2, _estimating, _estimateHeadline);
        headline.Alignment = NSLayoutAttribute.CenterY;
        var step = WinoLayout.VStack(WinoStyle.Space2, title, description, _start, _customDateRow, headline, _quota, _estimateDetail);
        foreach (var view in new NSView[] { description, _quota, _estimateDetail })
            view.WidthAnchor.ConstraintEqualTo(step.WidthAnchor).Active = true;
        step.SetCustomSpacing((nfloat)WinoStyle.Space3, description);
        step.SetCustomSpacing((nfloat)WinoStyle.Space3, _customDateRow);
        return step;
    }

    private void WizardChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (NSThread.IsMain) Apply();
        else NSApplication.SharedApplication.BeginInvokeOnMainThread(Apply);
    }

    private void Apply()
    {
        var wizard = _wizard;
        _foldersStep.Hidden = !wizard.IsFoldersStep;
        _startStep.Hidden = wizard.IsFoldersStep;
        _missingInboxSent.Hidden = !wizard.HasFolders || !wizard.IsMissingInboxOrSent;
        foreach (var (item, smart, briefing) in _rows)
        {
            smart.State = item.SmartLabels ? NSCellStateValue.On : NSCellStateValue.Off;
            briefing.State = item.Briefing ? NSCellStateValue.On : NSCellStateValue.Off;
        }

        if (_start.IndexOfSelectedItem != wizard.SelectedStartIndex) _start.SelectItem(wizard.SelectedStartIndex);
        _customDateRow.Hidden = !wizard.IsCustomDateVisible;
        _customDate.MaxDate = (NSDate)DateTime.SpecifyKind(DateTime.Today.AddDays(1).AddSeconds(-1), DateTimeKind.Local).ToUniversalTime();
        if (wizard.CustomDate is { } date)
            _customDate.DateValue = (NSDate)DateTime.SpecifyKind(date.Date, DateTimeKind.Local).ToUniversalTime();

        if (wizard.IsEstimating) _estimating.StartAnimation(null); else _estimating.StopAnimation(null);
        _estimating.Hidden = !wizard.IsEstimating;
        _estimateHeadline.StringValue = wizard.EstimateHeadline;
        _estimateHeadline.Hidden = string.IsNullOrWhiteSpace(wizard.EstimateHeadline);
        _estimateDetail.StringValue = wizard.EstimateDetail;
        _estimateDetail.TextColor = wizard.IsOverQuota ? WinoStyle.Critical : WinoStyle.SecondaryText;
        _estimateDetail.Hidden = string.IsNullOrWhiteSpace(wizard.EstimateDetail);
        _quota.Hidden = !wizard.IsQuotaBarVisible;
        _quota.DoubleValue = wizard.ProjectedQuotaPercentage;
        _quota.AccessibilityLabel = wizard.EstimateDetail;

        _back.Hidden = string.IsNullOrEmpty(wizard.SecondaryActionText);
        _primary.Title = wizard.PrimaryActionText;
        _primary.Enabled = wizard.IsPrimaryActionEnabled && !_confirming;
        FitHeight();
    }

    private void FitHeight()
    {
        if (_sheet.ContentView is not { } content) return;
        content.LayoutSubtreeIfNeeded();
        var size = content.FittingSize;
        if (size.Height > 0 && Math.Abs(size.Height - content.Frame.Height) > 0.5)
            _sheet.SetContentSize(new CGSize(SheetWidth, size.Height));
    }

    private async Task PrimaryAsync()
    {
        var wizard = _wizard;
        if (wizard.IsFoldersOnly)
        {
            if (wizard.HasAnyChoice) Finish(wizard.BuildResult());
            return;
        }

        if (wizard.IsFoldersStep)
        {
            wizard.GoToStartStep();
            return;
        }

        _confirming = true;
        Apply();
        try
        {
            if (await wizard.ConfirmStartAsync()) Finish(wizard.BuildResult());
        }
        finally
        {
            _confirming = false;
            if (_completion is { Task.IsCompleted: false }) Apply();
        }
    }

    public Task<IntelligenceSetupDialogResult?> PresentAsync(NSWindow parent)
    {
        _parent = parent;
        _completion = new TaskCompletionSource<IntelligenceSetupDialogResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        FitHeight();
        NSObject? closing = null;
        closing = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.WillCloseNotification, _ => Finish(null), parent);
        parent.BeginSheet(_sheet, _ =>
        {
            if (closing is not null) { NSNotificationCenter.DefaultCenter.RemoveObserver(closing); closing.Dispose(); closing = null; }
            _wizard.PropertyChanged -= WizardChanged;
            _completion.TrySetResult(null);
            _sheet.Dispose();
        });
        return _completion.Task;
    }

    private void Finish(IntelligenceSetupDialogResult? result)
    {
        if (_completion is null || !_completion.TrySetResult(result)) return;
        _parent?.EndSheet(_sheet);
    }

    private sealed class FlippedView : NSView
    {
        public FlippedView() => TranslatesAutoresizingMaskIntoConstraints = false;
        public override bool IsFlipped => true;
    }
}

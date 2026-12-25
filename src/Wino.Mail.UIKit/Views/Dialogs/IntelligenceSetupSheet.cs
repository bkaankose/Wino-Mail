using System.ComponentModel;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Dialogs;

/// <summary>
/// The Wino Intelligence setup sheet (Windows IntelligenceSetupDialog, Mac IntelligenceSetupSheet) over the shared
/// <see cref="IntelligenceSetupWizard"/>. The folder step is the sheet's root page with Cancel and Next; Next pushes the
/// start step with Start, and the navigation bar's Back returns to the folders. Change folders shows the folder step
/// with Save. A swipe down cancels.
/// </summary>
internal sealed class IntelligenceSetupSheet
{
    private const double CheckColumnWidth = 88;

    private readonly IntelligenceSetupWizard _wizard;
    private readonly StepController _foldersPage;
    private readonly StepController _startPage;
    private readonly UINavigationController _navigation;
    private readonly WinoInfoBar _missingInboxSent;
    private readonly FormSheetPopUp _start;
    private readonly UIDatePicker _customDate;
    private readonly UIView _customDateCard;
    private readonly UIActivityIndicatorView _estimating = new(UIActivityIndicatorViewStyle.Medium) { HidesWhenStopped = true };
    private readonly UILabel _estimateHeadline;
    private readonly UILabel _estimateDetail;
    private readonly UIProgressView _quota;
    private readonly UIBarButtonItem _next;
    private readonly UIBarButtonItem _confirm;
    private readonly UIActivityIndicatorView _confirmSpinner = new(UIActivityIndicatorViewStyle.Medium);
    private readonly List<(IntelligenceSetupFolderItem Item, CheckButton SmartLabels, CheckButton Briefing)> _rows = [];
    private readonly DismissalDelegate _dismissal;
    private TaskCompletionSource<IntelligenceSetupDialogResult?>? _completion;
    private bool _confirming;

    public IntelligenceSetupSheet(IntelligenceSetupWizard wizard)
    {
        _wizard = wizard;
        _missingInboxSent = new WinoInfoBar(WinoInfoBarSeverity.Warning, null, Translator.IntelligenceSetup_MissingInboxSent) { IsClosable = false };

        _foldersPage = new StepController(BuildFoldersStep()) { Title = wizard.IsFoldersOnly ? wizard.Title : Translator.IntelligenceSetup_FoldersTitle };
        _foldersPage.NavigationItem.LeftBarButtonItem = new UIBarButtonItem(Translator.Buttons_Cancel, UIBarButtonItemStyle.Plain, (_, _) => Finish(null));
        _next = new UIBarButtonItem(wizard.PrimaryActionText, UIBarButtonItemStyle.Done, (_, _) => _ = PrimaryAsync());
        _foldersPage.NavigationItem.RightBarButtonItem = _next;
        _foldersPage.NavigationItem.BackButtonTitle = Translator.Buttons_Back;

        _start = new FormSheetPopUp(wizard.StartOptions.ToList(), wizard.SelectedStartIndex);
        WinoAccessibility.Label(_start, Translator.IntelligenceSetup_StartTitle);
        _start.Changed += (_, _) => _wizard.SelectedStartIndex = _start.SelectedIndex;

        _customDate = new UIDatePicker
        {
            Mode = UIDatePickerMode.Date,
            PreferredDatePickerStyle = UIDatePickerStyle.Compact,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _customDate.AccessibilityLabel = Translator.IntelligenceSetup_CustomDateName;
        _customDate.ValueChanged += (_, _) =>
            _wizard.CustomDate = new DateTimeOffset(((DateTime)_customDate.Date).ToLocalTime().Date);
        var customLabel = WinoStyle.Label(Translator.IntelligenceSetup_CustomDateName, WinoStyle.Body, WinoStyle.PrimaryText, 0);
        var customRow = WinoLayout.HStack(WinoStyle.Space3, customLabel, WinoLayout.Spacer(), _customDate);
        customRow.Alignment = UIStackViewAlignment.Center;
        _customDateCard = Card(customRow, 6, 16);

        _estimateHeadline = WinoStyle.Label(string.Empty, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
        _estimateDetail = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        _quota = new UIProgressView(UIProgressViewStyle.Default) { TranslatesAutoresizingMaskIntoConstraints = false };

        _startPage = new StepController(BuildStartStep()) { Title = Translator.IntelligenceSetup_StartTitle };
        _confirm = new UIBarButtonItem(Translator.IntelligenceSetup_Start, UIBarButtonItemStyle.Done, (_, _) => _ = PrimaryAsync());
        _startPage.NavigationItem.RightBarButtonItem = _confirm;
        _startPage.Leaving = () => _wizard.GoToFoldersStep();

        _navigation = new UINavigationController(_foldersPage)
        {
            ModalPresentationStyle = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Pad
                ? UIModalPresentationStyle.FormSheet
                : UIModalPresentationStyle.PageSheet
        };
        if (_navigation.SheetPresentationController is { } sheet)
        {
            sheet.Detents = [UISheetPresentationControllerDetent.CreateLargeDetent()];
            sheet.PrefersScrollingExpandsWhenScrolledToEdge = true;
        }
        _dismissal = new DismissalDelegate(() => Finish(null, dismiss: false));
        if (_navigation.PresentationController is { } presentation) presentation.Delegate = _dismissal;

        _wizard.PropertyChanged += WizardChanged;
        Apply();
    }

    private UIView BuildFoldersStep()
    {
        var heading = WinoStyle.Label(_wizard.Title, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
        heading.AccessibilityTraits = UIAccessibilityTrait.Header;
        heading.Hidden = _wizard.IsFoldersOnly;
        var description = WinoStyle.Label(Translator.IntelligenceSetup_FoldersDescription, WinoStyle.Description, WinoStyle.SecondaryText, 0);

        var table = WinoLayout.VStack(0);
        table.Alignment = UIStackViewAlignment.Fill;
        table.AddArrangedSubview(HeaderRow());
        foreach (var item in _wizard.Folders)
        {
            table.AddArrangedSubview(new WinoSeparator(leadingInset: 16));
            var smart = new CheckButton(item.SmartLabelsName, item.SmartLabels);
            smart.Toggled += (_, _) => item.SmartLabels = smart.IsChecked;
            var briefing = new CheckButton(item.BriefingName, item.Briefing);
            briefing.Toggled += (_, _) => item.Briefing = briefing.IsChecked;
            var name = WinoStyle.Label(item.DisplayName, WinoStyle.Body, WinoStyle.PrimaryText, 2);
            name.LineBreakMode = UILineBreakMode.TailTruncation;
            WinoLayout.Priorities(name, UILayoutConstraintAxis.Horizontal, 250, 250);
            var row = WinoLayout.HStack(0, name, Column(smart), Column(briefing));
            row.Alignment = UIStackViewAlignment.Center;
            var padded = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
            WinoLayout.Fill(row, padded, 0, 16, 0, 4);
            padded.HeightAnchor.ConstraintGreaterThanOrEqualTo(48).Active = true;
            table.AddArrangedSubview(padded);
            _rows.Add((item, smart, briefing));
        }
        var tableCard = Card(table, 0, 0);
        tableCard.AccessibilityLabel = Translator.IntelligenceSetup_FoldersTitle;
        tableCard.Hidden = !_wizard.HasFolders;

        var empty = WinoStyle.Label(Translator.IntelligenceSetup_NoFolders, WinoStyle.Body, WinoStyle.SecondaryText, 0);
        empty.Hidden = _wizard.HasFolders;

        var note = WinoStyle.Label(Translator.IntelligenceSetup_ChangeFoldersNote, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        note.Hidden = !_wizard.IsFoldersOnly;

        var step = WinoLayout.VStack(WinoStyle.Space3, heading, description, tableCard, empty, _missingInboxSent, note);
        step.Alignment = UIStackViewAlignment.Fill;
        return step;
    }

    private static UIView HeaderRow()
    {
        UILabel Caption(string text, UITextAlignment alignment)
        {
            var label = WinoStyle.Label(text, WinoStyle.CaptionStrong, WinoStyle.SecondaryText, 2);
            label.TextAlignment = alignment;
            return label;
        }
        var folder = Caption(Translator.IntelligenceSetup_FolderColumn, UITextAlignment.Left);
        WinoLayout.Priorities(folder, UILayoutConstraintAxis.Horizontal, 250, 250);
        var row = WinoLayout.HStack(0, folder,
            Column(Caption(Translator.IntelligenceSetup_SmartLabelsColumn, UITextAlignment.Center)),
            Column(Caption(Translator.IntelligenceSetup_BriefingColumn, UITextAlignment.Center)));
        row.Alignment = UIStackViewAlignment.Center;
        var padded = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(row, padded, 10, 16, 8, 4);
        row.AccessibilityElementsHidden = true;
        return padded;
    }

    private static UIView Column(UIView content)
    {
        var column = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        content.TranslatesAutoresizingMaskIntoConstraints = false;
        column.AddSubview(content);
        NSLayoutConstraint.ActivateConstraints(
        [
            column.WidthAnchor.ConstraintEqualTo((nfloat)CheckColumnWidth),
            content.CenterXAnchor.ConstraintEqualTo(column.CenterXAnchor),
            content.TopAnchor.ConstraintEqualTo(column.TopAnchor),
            content.BottomAnchor.ConstraintEqualTo(column.BottomAnchor),
            content.LeadingAnchor.ConstraintGreaterThanOrEqualTo(column.LeadingAnchor, 2)
        ]);
        return column;
    }

    private UIView BuildStartStep()
    {
        var description = WinoStyle.Label(Translator.IntelligenceSetup_StartDescription, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        var headline = WinoLayout.HStack(WinoStyle.Space2, _estimating, _estimateHeadline);
        headline.Alignment = UIStackViewAlignment.Center;
        var estimate = WinoLayout.VStack(WinoStyle.Space2, headline, _quota, _estimateDetail);
        estimate.Alignment = UIStackViewAlignment.Fill;
        var step = WinoLayout.VStack(WinoStyle.Space3, description, _start, _customDateCard, estimate);
        step.Alignment = UIStackViewAlignment.Fill;
        step.SetCustomSpacing((nfloat)WinoStyle.Space4, _customDateCard);
        return step;
    }

    private static UIView Card(UIView content, double vertical, double horizontal)
    {
        var card = new WinoSurfaceView { CornerRadius = 10, Fill = UIColor.SecondarySystemGroupedBackground, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(content, card, vertical, horizontal, vertical, horizontal);
        return card;
    }

    private void WizardChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (NSThread.IsMain) Apply();
        else _navigation.BeginInvokeOnMainThread(Apply);
    }

    private void Apply()
    {
        var wizard = _wizard;
        _missingInboxSent.Hidden = !wizard.HasFolders || !wizard.IsMissingInboxOrSent;
        foreach (var (item, smart, briefing) in _rows)
        {
            smart.IsChecked = item.SmartLabels;
            briefing.IsChecked = item.Briefing;
        }

        if (_start.SelectedIndex != wizard.SelectedStartIndex) _start.SelectedIndex = wizard.SelectedStartIndex;
        _customDateCard.Hidden = !wizard.IsCustomDateVisible;
        _customDate.MaximumDate = (NSDate)DateTime.SpecifyKind(DateTime.Today.AddDays(1).AddSeconds(-1), DateTimeKind.Local);
        if (wizard.CustomDate is { } date)
            _customDate.Date = (NSDate)DateTime.SpecifyKind(date.Date, DateTimeKind.Local);

        if (wizard.IsEstimating) _estimating.StartAnimating(); else _estimating.StopAnimating();
        _estimateHeadline.Text = wizard.EstimateHeadline;
        _estimateHeadline.Hidden = string.IsNullOrWhiteSpace(wizard.EstimateHeadline);
        _estimateDetail.Text = wizard.EstimateDetail;
        _estimateDetail.TextColor = wizard.IsOverQuota ? WinoStyle.Critical : WinoStyle.SecondaryText;
        _estimateDetail.Hidden = string.IsNullOrWhiteSpace(wizard.EstimateDetail);
        _quota.Hidden = !wizard.IsQuotaBarVisible;
        _quota.Progress = (float)(wizard.ProjectedQuotaPercentage / 100d);
        _quota.ProgressTintColor = wizard.IsOverQuota ? WinoStyle.Critical : WinoStyle.Accent;
        _quota.AccessibilityLabel = wizard.EstimateDetail;

        _next.Title = wizard.IsFoldersOnly ? Translator.Buttons_Save : Translator.IntelligenceSetup_Next;
        _next.Enabled = wizard.HasAnyChoice;
        _confirm.Enabled = wizard.CanStart;
        _startPage.NavigationItem.RightBarButtonItem = _confirming ? new UIBarButtonItem(_confirmSpinner) : _confirm;
        if (_confirming) _confirmSpinner.StartAnimating(); else _confirmSpinner.StopAnimating();
        _startPage.ModalInPresentation = _confirming;
        _startPage.NavigationItem.HidesBackButton = _confirming;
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
            if (!wizard.HasAnyChoice) return;
            wizard.GoToStartStep();
            if (_navigation.TopViewController != _startPage) _navigation.PushViewController(_startPage, true);
            return;
        }

        if (_confirming) return;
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

    public Task<IntelligenceSetupDialogResult?> PresentAsync(UIViewController presenter)
    {
        _completion = new TaskCompletionSource<IntelligenceSetupDialogResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        presenter.PresentViewController(_navigation, true, null);
        return _completion.Task;
    }

    private void Finish(IntelligenceSetupDialogResult? result, bool dismiss = true)
    {
        if (_completion is null || !_completion.TrySetResult(result)) return;
        _wizard.PropertyChanged -= WizardChanged;
        if (dismiss) _navigation.DismissViewController(true, null);
    }

    /// <summary>One step: a scrolling column on the grouped background, at most 560 pt wide.</summary>
    private sealed class StepController(UIView content) : UIViewController
    {
        public Action? Leaving { get; set; }

        public override void LoadView()
        {
            var scroll = new UIScrollView { BackgroundColor = UIColor.SystemGroupedBackground, AlwaysBounceVertical = true };
            content.TranslatesAutoresizingMaskIntoConstraints = false;
            scroll.AddSubview(content);
            var frame = scroll.FrameLayoutGuide;
            var guide = scroll.ContentLayoutGuide;
            var width = content.WidthAnchor.ConstraintEqualTo(frame.WidthAnchor, 1, -40);
            width.Priority = 750;
            NSLayoutConstraint.ActivateConstraints(
            [
                content.TopAnchor.ConstraintEqualTo(guide.TopAnchor, 16),
                content.BottomAnchor.ConstraintEqualTo(guide.BottomAnchor, -24),
                content.CenterXAnchor.ConstraintEqualTo(frame.CenterXAnchor),
                content.WidthAnchor.ConstraintLessThanOrEqualTo(560),
                content.LeadingAnchor.ConstraintGreaterThanOrEqualTo(frame.LeadingAnchor, 20),
                width
            ]);
            View = scroll;
        }

        public override void ViewWillDisappear(bool animated)
        {
            base.ViewWillDisappear(animated);
            if (IsMovingFromParentViewController) Leaving?.Invoke();
        }
    }

    /// <summary>A check circle in a 44 pt target (the desktop check box); VoiceOver reads it as a selected or unselected button.</summary>
    private sealed class CheckButton : UIButton
    {
        private bool _isChecked;

        // alloc/init: buttonWithType: returns a plain UIButton whose managed subclass peer the GC can drop.
        public CheckButton(string accessibleName, bool isChecked)
        {
            TranslatesAutoresizingMaskIntoConstraints = false;
            AccessibilityLabel = accessibleName;
            WidthAnchor.ConstraintEqualTo(44).Active = true;
            HeightAnchor.ConstraintEqualTo(44).Active = true;
            _isChecked = isChecked;
            PrimaryActionTriggered += (_, _) =>
            {
                IsChecked = !IsChecked;
                Toggled?.Invoke(this, EventArgs.Empty);
            };
            Apply();
        }

        public event EventHandler? Toggled;

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value) return;
                _isChecked = value;
                Apply();
            }
        }

        private void Apply()
        {
            var configuration = UIButtonConfiguration.PlainButtonConfiguration;
            configuration.Image = WinoIcons.Image(_isChecked ? WinoIconGlyph.CheckmarkCircleFilled : WinoIconGlyph.Circle, 24,
                _isChecked ? WinoStyle.Accent : UIColor.TertiaryLabel);
            Configuration = configuration;
            AccessibilityTraits = _isChecked ? UIAccessibilityTrait.Button | UIAccessibilityTrait.Selected : UIAccessibilityTrait.Button;
        }
    }

    private sealed class DismissalDelegate(Action dismissed) : UIAdaptivePresentationControllerDelegate
    {
        public override void DidDismiss(UIPresentationController presentationController) => dismissed();
    }
}

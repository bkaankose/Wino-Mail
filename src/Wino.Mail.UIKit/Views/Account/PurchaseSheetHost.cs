using CoreGraphics;
using Foundation;
using UIKit;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Account;

/// <summary>
/// The frame of the purchase sheets: scrolling content over a filled main button and an optional plain second one. The
/// sheet is as tall as its content where the screen allows it: a fitted detent on iPhone, a fitted form sheet on iPad.
/// </summary>
internal sealed class PurchaseSheetHost : UIViewController
{
    private const double SideInset = 20;
    private const double TopInset = 28;
    private const double FooterInset = 12;

    private readonly UIView _content;
    private readonly UIStackView _footer;
    private readonly Action _primary;
    private readonly Action<bool> _cancel;
    private readonly DismissalDelegate _dismissal;
    private double _fittedHeight = 400;
    private double _padWidth;
    private UIScrollView? _scroll;

    /// <param name="cancel">Runs for the second button and Escape with true, and after the sheet was swiped away with false.</param>
    public PurchaseSheetHost(UIView content, Action primary, Action<bool> cancel, double padWidth)
    {
        _content = content;
        _primary = primary;
        _cancel = cancel;
        _padWidth = padWidth;
        _dismissal = new DismissalDelegate(this);

        Primary = new UIButton(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false, AccessibilityIdentifier = "PurchaseSheetPrimaryButton" };
        var filled = UIButtonConfiguration.FilledButtonConfiguration;
        filled.ButtonSize = UIButtonConfigurationSize.Large;
        filled.CornerStyle = UIButtonConfigurationCornerStyle.Large;
        filled.BaseBackgroundColor = WinoStyle.Accent;
        Primary.Configuration = filled;
        Primary.HeightAnchor.ConstraintGreaterThanOrEqualTo(50).Active = true;
        Primary.PrimaryActionTriggered += (_, _) => _primary();

        Secondary = new UIButton(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false, AccessibilityIdentifier = "PurchaseSheetSecondaryButton" };
        Secondary.Configuration = UIButtonConfiguration.PlainButtonConfiguration;
        Secondary.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        Secondary.PrimaryActionTriggered += (_, _) => _cancel(true);

        _footer = WinoLayout.VStack(4, Primary, Secondary);
        _footer.Alignment = UIStackViewAlignment.Fill;
    }

    public UIButton Primary { get; }

    public UIButton Secondary { get; }

    /// <summary>Runs with the content's width before every layout.</summary>
    public Action<double>? WidthChanged { get; set; }

    /// <summary>Runs for the arrow keys of a hardware keyboard.</summary>
    public Action? ArrowPressed { get; set; }

    public static void SetTitle(UIButton button, string title)
    {
        if (button.Configuration is not { } configuration) return;
        configuration.Title = title;
        button.Configuration = configuration;
    }

    public void Present(UIViewController presenter)
    {
        var isPad = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Pad;
        ModalPresentationStyle = isPad ? UIModalPresentationStyle.FormSheet : UIModalPresentationStyle.PageSheet;
        if (isPad) PreferredContentSize = new CGSize(_padWidth, _fittedHeight);
        if (SheetPresentationController is { } sheet)
        {
            sheet.Detents = [UISheetPresentationControllerDetent.Create("content", context => (nfloat)Math.Min(_fittedHeight, (double)context.MaximumDetentValue))];
            sheet.PrefersGrabberVisible = !isPad;
        }
        if (PresentationController is { } presentation) presentation.Delegate = _dismissal;
        presenter.PresentViewController(this, true, null);
    }

    /// <summary>Call after the content changed: the sheet follows its height.</summary>
    public void ContentChanged(double? padWidth = null)
    {
        if (padWidth is { } width) _padWidth = width;
        View?.SetNeedsLayout();
    }

    public override void LoadView()
    {
        // UIKit replaces a system background with see-through glass while a sheet is not full height; the prices need a solid one.
        var root = new UIView { BackgroundColor = WinoStyle.Dynamic(UIColor.White, WinoStyle.Hex(0x1C1C1E)) };
        var scroll = _scroll = new UIScrollView { TranslatesAutoresizingMaskIntoConstraints = false };
        _content.TranslatesAutoresizingMaskIntoConstraints = false;
        scroll.AddSubview(_content);
        root.AddSubview(scroll);
        root.AddSubview(_footer);

        var frame = scroll.FrameLayoutGuide;
        var guide = scroll.ContentLayoutGuide;
        var safeArea = root.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints(
        [
            scroll.TopAnchor.ConstraintEqualTo(root.TopAnchor),
            scroll.LeadingAnchor.ConstraintEqualTo(safeArea.LeadingAnchor),
            scroll.TrailingAnchor.ConstraintEqualTo(safeArea.TrailingAnchor),
            scroll.BottomAnchor.ConstraintEqualTo(_footer.TopAnchor, (nfloat)(-FooterInset)),
            _footer.LeadingAnchor.ConstraintEqualTo(safeArea.LeadingAnchor, (nfloat)SideInset),
            _footer.TrailingAnchor.ConstraintEqualTo(safeArea.TrailingAnchor, (nfloat)(-SideInset)),
            _footer.BottomAnchor.ConstraintEqualTo(safeArea.BottomAnchor, (nfloat)(-FooterInset)),
            _content.TopAnchor.ConstraintEqualTo(guide.TopAnchor, (nfloat)TopInset),
            _content.BottomAnchor.ConstraintEqualTo(guide.BottomAnchor, (nfloat)(-FooterInset)),
            _content.LeadingAnchor.ConstraintEqualTo(guide.LeadingAnchor, (nfloat)SideInset),
            _content.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor, (nfloat)(-SideInset)),
            _content.WidthAnchor.ConstraintEqualTo(frame.WidthAnchor, 1, (nfloat)(-SideInset * 2))
        ]);
        View = root;
    }

    public override void ViewWillLayoutSubviews()
    {
        base.ViewWillLayoutSubviews();
        if (View is { } view) WidthChanged?.Invoke((double)view.SafeAreaLayoutGuide.LayoutFrame.Width - SideInset * 2);
    }

    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        if (View is not { } view || view.Bounds.Width <= SideInset * 2) return;
        var width = view.SafeAreaLayoutGuide.LayoutFrame.Width - (nfloat)(SideInset * 2);
        double Fitted(UIView part) => (double)part.SystemLayoutSizeFittingSize(new CGSize(width, UIView.UILayoutFittingCompressedSize.Height), (float)UILayoutPriority.Required, (float)UILayoutPriority.FittingSizeLevel).Height;
        var height = Math.Ceiling(TopInset + Fitted(_content) + FooterInset * 3 + Fitted(_footer));
        if (_scroll is { } scroll) scroll.AlwaysBounceVertical = scroll.ContentSize.Height > scroll.Bounds.Height + 1;
        if (Math.Abs(height - _fittedHeight) < 1 && (ModalPresentationStyle != UIModalPresentationStyle.FormSheet || PreferredContentSize.Width == _padWidth)) return;
        _fittedHeight = height;
        if (ModalPresentationStyle == UIModalPresentationStyle.FormSheet) PreferredContentSize = new CGSize(_padWidth, height);
        SheetPresentationController?.AnimateChanges(() => SheetPresentationController?.InvalidateDetents());
    }

    public override bool CanBecomeFirstResponder => true;

    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        BecomeFirstResponder();
    }

    // A dismissal from code (Settings closing over the sheet) skips the presentation delegate; it cancels here.
    public override void ViewDidDisappear(bool animated)
    {
        base.ViewDidDisappear(animated);
        if (IsBeingDismissed || PresentingViewController is null) _cancel(false);
    }

    public override UIKeyCommand[] KeyCommands =>
    [
        .. ArrowPressed is null ? [] : (UIKeyCommand[])
        [
            Command(UIKeyCommand.LeftArrow, "purchaseMove"),
            Command(UIKeyCommand.RightArrow, "purchaseMove"),
            Command(UIKeyCommand.UpArrow, "purchaseMove"),
            Command(UIKeyCommand.DownArrow, "purchaseMove")
        ],
        Command((NSString)"\r", "purchaseConfirm"),
        Command(UIKeyCommand.Escape, "purchaseCancel")
    ];

    [Export("purchaseMove")]
    private void Move() => ArrowPressed?.Invoke();

    [Export("purchaseConfirm")]
    private void Confirm() => _primary();

    [Export("purchaseCancel")]
    private void Cancel() => _cancel(true);

    private static UIKeyCommand Command(NSString input, string action)
    {
        var command = UIKeyCommand.Create(input, 0, new ObjCRuntime.Selector(action));
        command.WantsPriorityOverSystemBehavior = true;
        return command;
    }

    private sealed class DismissalDelegate(PurchaseSheetHost owner) : UIAdaptivePresentationControllerDelegate
    {
        public override void DidDismiss(UIPresentationController presentationController) => owner._cancel(false);
    }
}

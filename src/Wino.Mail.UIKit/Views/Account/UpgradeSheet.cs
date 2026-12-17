using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Views.Settings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Account;

/// <summary>
/// The Upgrade sheet (Windows UpgradeDialog, the Mac UpgradeSheet): Free, Wino Plus and Wino Pro as one single-choice
/// group, stacked on iPhone and side by side when the sheet is wide enough, Wino Intelligence below them and a large
/// Upgrade button pinned to the bottom. Cancel sits in the navigation bar; swiping the sheet away cancels too. Learn
/// more is left out: the Wino Pro page describes features iPhone and iPad do not have.
/// </summary>
internal sealed class UpgradeSheet
{
    private const double SideBySideWidth = 640;

    private readonly TaskCompletionSource<WinoUpgradeChoice> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly WinoUpgradePlans _plans;
    private readonly List<TierCard> _cards = [];
    private readonly UIStackView _cardStack;
    private readonly UIStackView _intelligenceStack;
    private readonly UIButton _upgrade;
    private UIButton? _getIntelligence;
    private readonly SheetController _controller;
    private readonly DismissalDelegate _dismissal;
    private TierCard? _selected;
    private bool _presented;
    private bool _finished;

    public UpgradeSheet(WinoUpgradePlans plans)
    {
        _plans = plans;

        var content = WinoLayout.VStack(16);
        content.Alignment = UIStackViewAlignment.Fill;
        if (plans.IsProOwned)
            content.AddArrangedSubview(new WinoInfoBar(WinoInfoBarSeverity.Success, null, Translator.WinoUpgradeDialog_AlreadyPro) { IsClosable = false, AccessibilityIdentifier = "UpgradeSheetAlreadyProInfoBar" });
        else
            content.AddArrangedSubview(WinoStyle.Label(Translator.WinoUpgradeDialog_Description, WinoStyle.Subheadline, WinoStyle.SecondaryText, 0));

        _cardStack = WinoLayout.VStack(12);
        _cardStack.Alignment = UIStackViewAlignment.Fill;
        _cardStack.Distribution = UIStackViewDistribution.Fill;
        foreach (var tier in plans.Tiers)
        {
            var card = new TierCard(tier);
            card.Tapped += (_, _) => Select(card);
            _cards.Add(card);
            _cardStack.AddArrangedSubview(card);
        }
        content.AddArrangedSubview(_cardStack);

        _intelligenceStack = WinoLayout.VStack(12);
        content.AddArrangedSubview(IntelligenceCard());

        _upgrade = new UIButton(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false, AccessibilityIdentifier = "UpgradeSheetUpgradeButton" };
        var configuration = UIButtonConfiguration.FilledButtonConfiguration;
        configuration.Title = Translator.WinoUpgradeButton;
        configuration.ButtonSize = UIButtonConfigurationSize.Large;
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Large;
        configuration.BaseBackgroundColor = WinoStyle.Accent;
        _upgrade.Configuration = configuration;
        _upgrade.HeightAnchor.ConstraintGreaterThanOrEqualTo(50).Active = true;
        _upgrade.PrimaryActionTriggered += (_, _) => Upgrade();

        _controller = new SheetController(this, content) { Title = Translator.WinoUpgradeDialog_Title };
        _controller.NavigationItem.LeftBarButtonItem = new UIBarButtonItem(Translator.Buttons_Cancel, UIBarButtonItemStyle.Plain, (_, _) => Finish(WinoUpgradeChoice.None, dismiss: true));
        _dismissal = new DismissalDelegate(this);

        if (plans.DefaultSelection is { } plan && _cards.FirstOrDefault(card => card.Tier.Plan == plan) is { } initial)
            Select(initial);
        else
            Refresh();
    }

    private bool CanUpgrade => _selected is { Tier.IsSelectable: true } selected && _plans.GetProduct(selected.Tier.Plan) is not null;

    public Task<WinoUpgradeChoice> PresentAsync(UIViewController presenter)
    {
        if (_presented) throw new InvalidOperationException("The Upgrade sheet is presented once.");
        _presented = true;
        var isPad = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Pad;
        var navigation = new UINavigationController(_controller)
        {
            ModalPresentationStyle = isPad ? UIModalPresentationStyle.FormSheet : UIModalPresentationStyle.PageSheet
        };
        // The iPad form sheet is widened so the three plans fit side by side.
        if (isPad) navigation.PreferredContentSize = new CoreGraphics.CGSize(780, 680);
        if (navigation.SheetPresentationController is { } sheet)
        {
            sheet.Detents = [UISheetPresentationControllerDetent.CreateLargeDetent()];
            sheet.PrefersGrabberVisible = !isPad;
        }
        if (navigation.PresentationController is { } presentation) presentation.Delegate = _dismissal;
#if DEBUG
        DebugCurrent = this;
#endif
        presenter.PresentViewController(navigation, true, null);
        return _completion.Task;
    }

#if DEBUG
    internal static UpgradeSheet? DebugCurrent { get; private set; }

    internal string DebugSelect(WinoPlan plan)
    {
        if (_cards.FirstOrDefault(card => card.Tier.Plan == plan) is not { } card) return "no card " + plan;
        if (!card.Tier.IsSelectable) return plan + " cannot be selected";
        Select(card);
        return "selected " + plan;
    }

    internal string DebugUpgrade()
    {
        if (!_upgrade.Enabled) return "upgrade is disabled";
        _upgrade.SendActionForControlEvents(UIControlEvent.PrimaryActionTriggered);
        return "pressed upgrade";
    }

    internal void DebugIntelligence() => Finish(WinoUpgradeChoice.Intelligence, dismiss: true);

    internal void DebugMove(int step) => Move(step);

    internal void DebugScrollToBottom() => _controller.ScrollToBottom();

    internal string DebugState()
        => $"selected={_selected?.Tier.Plan.ToString() ?? "none"} upgrade={(_upgrade.Enabled ? "enabled" : "disabled")} side-by-side={_cardStack.Axis == UILayoutConstraintAxis.Horizontal} "
            + string.Join(' ', _cards.Select(card => $"{card.Tier.Plan}:{(card.IsSelected ? "on" : "off")}{(card.Tier.IsSelectable ? "" : ",disabled")}"));
#endif

    private void Select(TierCard card)
    {
        if (!card.Tier.IsSelectable) return;
        _selected = card;
        foreach (var each in _cards) each.IsSelected = ReferenceEquals(each, card);
        Refresh();
    }

    private void Move(int step)
    {
        var selectable = _cards.Where(card => card.Tier.IsSelectable).ToList();
        if (selectable.Count == 0) return;
        var index = _selected is null ? -1 : selectable.IndexOf(_selected);
        Select(selectable[Math.Clamp(index < 0 ? 0 : index + step, 0, selectable.Count - 1)]);
    }

    private void Refresh() => _upgrade.Enabled = CanUpgrade;

    private void Upgrade()
    {
        if (CanUpgrade && _selected is { } selected) Finish(WinoUpgradeChoice.Buy(_plans.GetProduct(selected.Tier.Plan)), dismiss: true);
    }

    private void Finish(WinoUpgradeChoice choice, bool dismiss)
    {
        if (_finished) return;
        _finished = true;
#if DEBUG
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
#endif
        if (!dismiss)
        {
            _completion.TrySetResult(choice);
            return;
        }
        _controller.DismissViewController(true, () => _completion.TrySetResult(choice));
    }

    /// <summary>Stacked on a phone, side by side once the sheet is wide enough for three columns.</summary>
    private void ApplyWidth(nfloat width)
    {
        var wide = width >= SideBySideWidth;
        var axis = wide ? UILayoutConstraintAxis.Horizontal : UILayoutConstraintAxis.Vertical;
        if (_cardStack.Axis == axis && _cards[0].IsCompact != wide) return;
        _cardStack.Axis = axis;
        _cardStack.Distribution = wide ? UIStackViewDistribution.FillEqually : UIStackViewDistribution.Fill;
        _cardStack.Alignment = UIStackViewAlignment.Fill;
        foreach (var card in _cards) card.IsCompact = !wide;
        _intelligenceStack.Axis = wide ? UILayoutConstraintAxis.Horizontal : UILayoutConstraintAxis.Vertical;
        _intelligenceStack.Alignment = wide ? UIStackViewAlignment.Center : UIStackViewAlignment.Fill;
        // Side by side the button keeps its own width; stacked under the text it spans the card.
        _getIntelligence?.SetContentHuggingPriority(wide ? 1000 : 250, UILayoutConstraintAxis.Horizontal);
    }

    private UIView IntelligenceCard()
    {
        var mark = new BrandIconView(WinoIconGlyph.WinoIntelligence, 28);
        var title = WinoStyle.Label(Translator.WinoAddOn_AI_PACK_Name, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
        var description = WinoStyle.Label(Translator.WinoUpgradeDialog_IntelligenceDescription, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        var text = WinoLayout.VStack(2, title, description);
        text.Alignment = UIStackViewAlignment.Fill;
        WinoLayout.Priorities(title, UILayoutConstraintAxis.Horizontal, 1, 750);
        WinoLayout.Priorities(description, UILayoutConstraintAxis.Horizontal, 1, 750);
        var heading = WinoLayout.HStack(14, mark, text);
        heading.Alignment = UIStackViewAlignment.Center;
        WinoLayout.Priorities(heading, UILayoutConstraintAxis.Horizontal, 1, 750);

        var button = new UIButton(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false, AccessibilityIdentifier = "UpgradeSheetGetIntelligenceButton" };
        var configuration = UIButtonConfiguration.GrayButtonConfiguration;
        configuration.Title = Translator.WinoUpgradeDialog_GetIntelligence;
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Capsule;
        button.Configuration = configuration;
        button.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        WinoLayout.Priorities(button, UILayoutConstraintAxis.Horizontal, 250, 1000);
        _getIntelligence = button;
        button.PrimaryActionTriggered += (_, _) => Finish(WinoUpgradeChoice.Intelligence, dismiss: true);

        _intelligenceStack.AddArrangedSubview(heading);
        _intelligenceStack.AddArrangedSubview(button);
        _intelligenceStack.Alignment = UIStackViewAlignment.Fill;
        var surface = new WinoSurfaceView
        {
            TranslatesAutoresizingMaskIntoConstraints = false,
            Fill = WinoSettingsStyle.CardFill,
            Stroke = WinoSettingsStyle.CardStroke,
            StrokeWidth = 1,
            CornerRadius = WinoStyle.ControlRadius,
            AccessibilityIdentifier = "UpgradeSheetIntelligenceCard"
        };
        WinoLayout.Fill(_intelligenceStack, surface, 14, 16, 14, 16);
        return surface;
    }

    /// <summary>The scrolling plans with the Upgrade button pinned under them.</summary>
    private sealed class SheetController(UpgradeSheet owner, UIView content) : UIViewController
    {
        // The controller keeps its sheet object alive while it is on screen.
        private UIScrollView? _scroll;

        public UpgradeSheet Owner { get; } = owner;

#if DEBUG
        public void ScrollToBottom()
        {
            if (_scroll is not { } scroll) return;
            scroll.LayoutIfNeeded();
            var bottom = scroll.ContentSize.Height + scroll.AdjustedContentInset.Bottom - scroll.Bounds.Height;
            scroll.SetContentOffset(new CoreGraphics.CGPoint(0, (nfloat)Math.Max(-scroll.AdjustedContentInset.Top, bottom)), false);
        }
#endif

        public override void LoadView()
        {
            var root = new UIView { BackgroundColor = UIColor.SystemGroupedBackground };
            var scroll = _scroll = new UIScrollView { TranslatesAutoresizingMaskIntoConstraints = false, AlwaysBounceVertical = true };
            content.TranslatesAutoresizingMaskIntoConstraints = false;
            scroll.AddSubview(content);
            var footer = new UIView { TranslatesAutoresizingMaskIntoConstraints = false, BackgroundColor = UIColor.SystemGroupedBackground };
            footer.AddSubview(Owner._upgrade);
            root.AddSubview(scroll);
            root.AddSubview(footer);

            var frame = scroll.FrameLayoutGuide;
            var guide = scroll.ContentLayoutGuide;
            var width = content.WidthAnchor.ConstraintEqualTo(frame.WidthAnchor, 1, -40);
            // Below required only so the 760 cap wins; at 750 it tied with the labels' compression resistance and the column collapsed.
            width.Priority = 999;
            var buttonWidth = Owner._upgrade.WidthAnchor.ConstraintEqualTo(footer.WidthAnchor, 1, -40);
            buttonWidth.Priority = 999;
            NSLayoutConstraint.ActivateConstraints(
            [
                scroll.TopAnchor.ConstraintEqualTo(root.TopAnchor),
                scroll.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
                scroll.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
                scroll.BottomAnchor.ConstraintEqualTo(footer.TopAnchor),
                footer.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
                footer.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
                footer.BottomAnchor.ConstraintEqualTo(root.BottomAnchor),
                Owner._upgrade.TopAnchor.ConstraintEqualTo(footer.TopAnchor, 12),
                Owner._upgrade.BottomAnchor.ConstraintEqualTo(root.SafeAreaLayoutGuide.BottomAnchor, -12),
                Owner._upgrade.CenterXAnchor.ConstraintEqualTo(footer.CenterXAnchor),
                Owner._upgrade.WidthAnchor.ConstraintLessThanOrEqualTo(480),
                buttonWidth,
                content.TopAnchor.ConstraintEqualTo(guide.TopAnchor, 16),
                content.BottomAnchor.ConstraintEqualTo(guide.BottomAnchor, -20),
                content.CenterXAnchor.ConstraintEqualTo(frame.CenterXAnchor),
                content.WidthAnchor.ConstraintLessThanOrEqualTo(760),
                content.LeadingAnchor.ConstraintGreaterThanOrEqualTo(frame.LeadingAnchor, 20),
                width
            ]);
            View = root;
        }

        public override void ViewWillLayoutSubviews()
        {
            base.ViewWillLayoutSubviews();
            if (View is { } view) Owner.ApplyWidth(view.Bounds.Width - 40);
        }

        public override UIKeyCommand[] KeyCommands =>
        [
            Command(UIKeyCommand.LeftArrow, new ObjCRuntime.Selector("upgradePrevious")),
            Command(UIKeyCommand.UpArrow, new ObjCRuntime.Selector("upgradePrevious")),
            Command(UIKeyCommand.RightArrow, new ObjCRuntime.Selector("upgradeNext")),
            Command(UIKeyCommand.DownArrow, new ObjCRuntime.Selector("upgradeNext")),
            Command("\r", new ObjCRuntime.Selector("upgradeBuy")),
            Command(UIKeyCommand.Escape, new ObjCRuntime.Selector("upgradeCancel")),
        ];

        public override bool CanBecomeFirstResponder => true;

        // A dismissal from code (Settings closing over the sheet) skips the presentation delegate; it cancels here.
        public override void ViewDidDisappear(bool animated)
        {
            base.ViewDidDisappear(animated);
            if (NavigationController?.IsBeingDismissed == true || IsBeingDismissed || PresentingViewController is null)
                Owner.Finish(WinoUpgradeChoice.None, dismiss: false);
        }

        public override void ViewDidAppear(bool animated)
        {
            base.ViewDidAppear(animated);
            BecomeFirstResponder();
        }

        [Export("upgradePrevious")]
        private void Previous() => Owner.Move(-1);

        [Export("upgradeNext")]
        private void Next() => Owner.Move(1);

        [Export("upgradeBuy")]
        private void Buy() => Owner.Upgrade();

        [Export("upgradeCancel")]
        private void Cancel() => Owner.Finish(WinoUpgradeChoice.None, dismiss: true);

        private static UIKeyCommand Command(string input, ObjCRuntime.Selector action)
        {
            var command = UIKeyCommand.Create((NSString)input, 0, action);
            command.WantsPriorityOverSystemBehavior = true;
            return command;
        }
    }

    /// <summary>Swiping the sheet away cancels.</summary>
    private sealed class DismissalDelegate(UpgradeSheet owner) : UIAdaptivePresentationControllerDelegate
    {
        public override void DidDismiss(UIPresentationController presentationController) => owner.Finish(WinoUpgradeChoice.None, dismiss: false);
    }

    /// <summary>
    /// One plan: icon, title, the kind line, the features with check marks and the badge. The whole card selects; a plan
    /// the user already has is not enabled, and a lower one is dimmed too.
    /// </summary>
    private sealed class TierCard : WinoSurfaceView
    {
        private readonly UIImageView _check;
        private readonly NSLayoutConstraint _minimumHeight;
        private bool _isSelected;
        private bool _isCompact = true;

        public TierCard(WinoUpgradeTier tier)
        {
            Tier = tier;
            TranslatesAutoresizingMaskIntoConstraints = false;
            Fill = WinoSettingsStyle.CardFill;
            CornerRadius = WinoStyle.ControlRadius;

            var mark = new UIImageView(WinoIcons.Image(tier.Icon, 26, IconTint(tier.Plan))) { ContentMode = UIViewContentMode.Center };
            WinoLayout.Size(mark, 28, 28);
            _check = new UIImageView { ContentMode = UIViewContentMode.Center };
            WinoLayout.Size(_check, 24, 24);
            var top = WinoLayout.HStack(8, mark, WinoLayout.Spacer(), _check);
            top.Alignment = UIStackViewAlignment.Top;

            var title = WinoStyle.Label(tier.Title, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
            var kind = WinoStyle.Label(tier.Kind, WinoStyle.Description, WinoStyle.SecondaryText, 0);
            var heading = WinoLayout.VStack(2, title, kind);
            heading.Alignment = UIStackViewAlignment.Fill;

            var features = WinoLayout.VStack(6);
            features.Alignment = UIStackViewAlignment.Fill;
            foreach (var feature in tier.Features)
            {
                var check = new UIImageView(WinoIcons.Image(WinoIconGlyph.Checkmark, 13, WinoStyle.Success)) { ContentMode = UIViewContentMode.Center };
                WinoLayout.Size(check, 14, 18);
                var line = WinoStyle.Label(feature, WinoStyle.Description, WinoStyle.PrimaryText, 0);
                var row = WinoLayout.HStack(8, check, line);
                row.Alignment = UIStackViewAlignment.Top;
                features.AddArrangedSubview(row);
            }

            var body = WinoLayout.VStack(10, top, heading, features);
            body.Alignment = UIStackViewAlignment.Fill;
            AddSubview(body);
            var foot = WinoLayout.VStack(0);
            foot.Alignment = UIStackViewAlignment.Leading;
            if (tier.Badge is { Length: > 0 } badge) foot.AddArrangedSubview(Badge(badge));
            AddSubview(foot);

            NSLayoutConstraint.ActivateConstraints(
            [
                body.TopAnchor.ConstraintEqualTo(TopAnchor, 16),
                body.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, 16),
                body.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, -16),
                foot.TopAnchor.ConstraintGreaterThanOrEqualTo(body.BottomAnchor, 12),
                foot.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, 16),
                foot.TrailingAnchor.ConstraintLessThanOrEqualTo(TrailingAnchor, -16),
                foot.BottomAnchor.ConstraintEqualTo(BottomAnchor, -16),
            ]);
            _minimumHeight = HeightAnchor.ConstraintGreaterThanOrEqualTo(260);
            _minimumHeight.Priority = 750;

            IsAccessibilityElement = true;
            AccessibilityLabel = tier.Badge is { Length: > 0 } ? $"{tier.Title}, {tier.Badge}" : tier.Title;
            AccessibilityHint = string.Join(". ", new[] { tier.Kind }.Concat(tier.Features));
            AccessibilityIdentifier = $"UpgradeSheetTier{tier.Plan}";
            if (tier.IsIncluded) Alpha = 0.6f;
            if (tier.IsSelectable) AddGestureRecognizer(new UITapGestureRecognizer(() => Tapped?.Invoke(this, EventArgs.Empty)));
            Apply();
        }

        public WinoUpgradeTier Tier { get; }

        public event EventHandler? Tapped;

        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; Apply(); }
        }

        /// <summary>Side by side the cards keep one height floor so the badges line up.</summary>
        public bool IsCompact
        {
            get => _isCompact;
            set { _isCompact = value; _minimumHeight.Active = !value; }
        }

        public override bool AccessibilityActivate()
        {
            if (!Tier.IsSelectable) return false;
            Tapped?.Invoke(this, EventArgs.Empty);
            return true;
        }

        private void Apply()
        {
            _check.Image = Tier.IsSelectable ? WinoIcons.Image(_isSelected ? WinoIconGlyph.CheckmarkCircleFilled : WinoIconGlyph.Circle, 22, _isSelected ? WinoStyle.Accent : WinoStyle.TertiaryText) : null;
            Stroke = _isSelected ? WinoStyle.Accent : WinoSettingsStyle.CardStroke;
            StrokeWidth = _isSelected ? 2 : 1;
            var traits = UIAccessibilityTrait.Button;
            if (_isSelected) traits |= UIAccessibilityTrait.Selected;
            if (!Tier.IsSelectable) traits |= UIAccessibilityTrait.NotEnabled;
            AccessibilityTraits = traits;
        }

        private static UIView Badge(string text)
        {
            var label = WinoStyle.Label(text, WinoStyle.CaptionStrong, WinoStyle.Success);
            var pill = new WinoSurfaceView { TranslatesAutoresizingMaskIntoConstraints = false, Fill = WinoStyle.Success.ColorWithAlpha(0.15f), CornerRadius = 10 };
            WinoLayout.Fill(label, pill, 3, 10, 3, 10);
            pill.IsAccessibilityElement = false;
            return pill;
        }

        private static UIColor? IconTint(WinoPlan plan) => plan switch
        {
            WinoPlan.Plus => WinoStyle.Dynamic(WinoStyle.Hex(0xD97706), WinoStyle.Hex(0xFBBF24)),
            WinoPlan.Pro => WinoStyle.Accent,
            _ => WinoStyle.PrimaryText
        };
    }
}

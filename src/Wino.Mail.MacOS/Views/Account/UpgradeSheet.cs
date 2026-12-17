using AppKit;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Extras;
using Wino.Mail.MacOS.Views.Settings;
using Wino.Presentation.AppKit;
using WinoSettingsStyle = Wino.Mail.Controls.AppKit.Settings.WinoSettingsStyle;

namespace Wino.Mail.MacOS.Views.Account;

/// <summary>
/// The Manage accounts page's Upgrade sheet (Windows UpgradeDialog): the early owner notice, Free, Wino Plus and Wino Pro
/// side by side as one radio group, and Wino Intelligence below them. Upgrade buys the selected tier, Get Intelligence
/// opens its settings page, Learn more opens the Wino Pro page and keeps the sheet open. Cancel returns None.
/// </summary>
internal sealed class UpgradeSheet : WinoAccountSheet<WinoUpgradeChoice>
{
    private const double SheetWidth = 780;
    private const double CardSpacing = 12;
    private const double CardInset = 16;
    private static readonly double CardWidth = (SheetWidth - 48 - CardSpacing * 2) / 3;

    private readonly WinoUpgradePlans _plans;
    private readonly Func<Task> _learnMore;
    private readonly List<TierCard> _cards = [];
    private TierCard? _selected;

    public UpgradeSheet(WinoUpgradePlans plans, Func<Task> learnMore) : base(SheetWidth)
    {
        _plans = plans;
        _learnMore = learnMore;
        Sheet.Title = Translator.WinoUpgradeDialog_Title;
        Sheet.AutorecalculatesKeyViewLoop = true;

        AddRow(WinoStyle.Label(Translator.WinoUpgradeDialog_Title, WinoStyle.Heading, WinoStyle.PrimaryText, 0));
        AddRow(Banner(WinoInfoBarSeverity.Informational, Translator.WinoUpgradeDialog_EarlyOwnerNotice, "UpgradeSheetEarlyOwnerInfoBar"));
        if (plans.IsProOwned)
            AddRow(Banner(WinoInfoBarSeverity.Success, Translator.WinoUpgradeDialog_AlreadyPro, "UpgradeSheetAlreadyProInfoBar"));
        else
        {
            var description = WinoStyle.Label(Translator.WinoUpgradeDialog_Description, WinoStyle.Body, WinoStyle.SecondaryText, 0);
            description.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 48);
            AddRow(description);
        }

        var cards = WinoLayout.HStack(CardSpacing);
        cards.Alignment = NSLayoutAttribute.Top;
        cards.Distribution = NSStackViewDistribution.FillEqually;
        WinoAccessibility.Label(cards, Translator.WinoPlan_Title);
        cards.AccessibilityElement = true;
        cards.AccessibilityRole = NSAccessibilityRoles.RadioGroupRole;
        foreach (var tier in plans.Tiers)
        {
            var card = new TierCard(tier, tier.Plan == WinoPlan.Pro ? LearnMoreButton() : null);
            card.Clicked += (_, _) => Select(card);
            card.MoveRequested += (_, step) => Move(card, step);
            _cards.Add(card);
            cards.AddArrangedSubview(card);
        }
        for (var index = 1; index < _cards.Count; index++)
            _cards[index].HeightAnchor.ConstraintEqualTo(_cards[0].HeightAnchor).Active = true;
        AddRow(cards);

        AddRow(IntelligenceRow());

        Secondary.Title = Translator.Buttons_Cancel;
        Primary.Title = Translator.WinoUpgradeButton;
        Primary.SetValueForKey(new NSString("UpgradeSheetUpgradeButton"), new NSString("accessibilityIdentifier"));

        if (plans.DefaultSelection is { } plan && _cards.FirstOrDefault(card => card.Tier.Plan == plan) is { } initial)
            Select(initial);
        else
            Refresh();
    }

    protected override NSView? InitialResponder => _selected;

    protected override bool CanSubmit => _selected is { Tier.IsSelectable: true } selected && _plans.GetProduct(selected.Tier.Plan) is not null;

    protected override Task PrimaryAsync()
    {
        if (CanSubmit && _selected is { } selected) Finish(WinoUpgradeChoice.Buy(_plans.GetProduct(selected.Tier.Plan)));
        return Task.CompletedTask;
    }

#if DEBUG
    internal static UpgradeSheet? DebugCurrent { get; private set; }

    protected override void Opened() => DebugCurrent = this;

    protected override void Closed()
    {
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
    }

    internal string DebugSelect(WinoPlan plan)
    {
        if (_cards.FirstOrDefault(card => card.Tier.Plan == plan) is not { } card) return "no card " + plan;
        if (!card.Tier.IsSelectable) return plan + " cannot be selected";
        Select(card);
        return "selected " + plan;
    }

    internal string DebugState()
        => $"selected={_selected?.Tier.Plan.ToString() ?? "none"} upgrade={(Primary.Enabled ? "enabled" : "disabled")} "
            + string.Join(' ', _cards.Select(card => $"{card.Tier.Plan}:{(card.IsSelected ? "on" : "off")}{(card.Enabled ? "" : ",disabled")}"));
#endif

    private void Select(TierCard card)
    {
        if (!card.Tier.IsSelectable) return;
        _selected = card;
        foreach (var each in _cards) each.IsSelected = ReferenceEquals(each, card);
        Refresh();
    }

    private void Move(TierCard from, int step)
    {
        var selectable = _cards.Where(card => card.Tier.IsSelectable).ToList();
        var index = selectable.IndexOf(from);
        if (index < 0) return;
        var target = selectable[Math.Clamp(index + step, 0, selectable.Count - 1)];
        Select(target);
        Sheet.MakeFirstResponder(target);
    }

    private void Refresh() => Primary.Enabled = !IsBusy && CanSubmit;

    private static WinoInfoBar Banner(WinoInfoBarSeverity severity, string message, string identifier)
    {
        var banner = new WinoInfoBar(severity, null, message) { IsClosable = false };
        banner.AccessibilityIdentifier = identifier;
        return banner;
    }

    private NSButton LearnMoreButton()
    {
        var button = new NSButton
        {
            Title = Translator.WinoUpgradeDialog_LearnMore,
            BezelStyle = NSBezelStyle.Push,
            ControlSize = NSControlSize.Large,
            BezelColor = WinoStyle.Accent,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        button.SetValueForKey(new NSString("UpgradeSheetLearnMoreButton"), new NSString("accessibilityIdentifier"));
        button.Activated += async (_, _) =>
        {
            try { await _learnMore(); }
            catch (Exception exception) { await ShowErrorAsync(exception.Message); }
        };
        return button;
    }

    private NSView IntelligenceRow()
    {
        var mark = new BrandIconView(WinoIconGlyph.WinoIntelligence, 28);
        var title = WinoStyle.Label(Translator.WinoAddOn_AI_PACK_Name, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
        var description = WinoStyle.Label(Translator.WinoUpgradeDialog_IntelligenceDescription, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        description.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 48 - 32 - 28 - 14 - 160);
        var text = WinoLayout.VStack(2, title, description);
        text.Alignment = NSLayoutAttribute.Leading;
        text.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);

        var button = new NSButton
        {
            Title = Translator.WinoUpgradeDialog_GetIntelligence,
            BezelStyle = NSBezelStyle.Push,
            ControlSize = NSControlSize.Large,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        button.SetValueForKey(new NSString("UpgradeSheetGetIntelligenceButton"), new NSString("accessibilityIdentifier"));
        button.SetContentHuggingPriorityForOrientation(1000, NSLayoutConstraintOrientation.Horizontal);
        button.SetContentCompressionResistancePriority(1000, NSLayoutConstraintOrientation.Horizontal);
        button.Activated += (_, _) => Finish(WinoUpgradeChoice.Intelligence);

        var row = WinoLayout.HStack(14, mark, text, button);
        row.Alignment = NSLayoutAttribute.CenterY;
        var surface = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.CardFill,
            Stroke = WinoSettingsStyle.CardStroke,
            CornerRadius = WinoStyle.ControlRadius
        };
        WinoLayout.Fill(row, surface, 12, CardInset, 12, CardInset);
        surface.AccessibilityElement = true;
        surface.AccessibilityRole = NSAccessibilityRoles.GroupRole;
        surface.AccessibilityLabel = Translator.WinoAddOn_AI_PACK_Name;
        surface.AccessibilityIdentifier = "UpgradeSheetIntelligenceCard";
        return surface;
    }

    /// <summary>
    /// One tier as a radio button: the whole card selects, Space selects and the arrow keys move between the selectable
    /// cards. A tier the user already has is disabled, and a lower one is dimmed too.
    /// </summary>
    private sealed class TierCard : WinoPressableView
    {
        private readonly WinoIconView _check;
        private bool _isSelected;

        public TierCard(WinoUpgradeTier tier, NSButton? action)
        {
            Tier = tier;
            Fill = WinoSettingsStyle.CardFill;
            CornerRadius = WinoStyle.ControlRadius;
            var textWidth = CardWidth - CardInset * 2;

            var mark = new WinoIconView(tier.Icon, 26, IconTint(tier.Plan)) { AccessibilityElement = false };
            WinoLayout.Size(mark, 28, 28);
            _check = new WinoIconView(WinoIconGlyph.Circle, 18) { AccessibilityElement = false };
            WinoLayout.Size(_check, 20, 20);
            var top = WinoLayout.HStack(8, mark, WinoLayout.Spacer(), _check);
            top.Alignment = NSLayoutAttribute.Top;

            var title = WinoStyle.Label(tier.Title, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
            var kind = WinoStyle.Label(tier.Kind, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
            kind.PreferredMaxLayoutWidth = (nfloat)textWidth;
            var heading = WinoLayout.VStack(2, title, kind);
            heading.Alignment = NSLayoutAttribute.Leading;

            var features = WinoLayout.VStack(4);
            features.Alignment = NSLayoutAttribute.Leading;
            foreach (var feature in tier.Features)
            {
                var check = new WinoIconView(WinoIconGlyph.Checkmark, 12, WinoStyle.Success);
                WinoLayout.Size(check, 12, 16);
                var line = WinoStyle.Label(feature, WinoStyle.Caption, WinoStyle.PrimaryText, 0);
                line.PreferredMaxLayoutWidth = (nfloat)(textWidth - 20);
                var row = WinoLayout.HStack(8, check, line);
                row.Alignment = NSLayoutAttribute.Top;
                features.AddArrangedSubview(row);
            }

            var body = WinoLayout.VStack(8, top, heading, features);
            body.Alignment = NSLayoutAttribute.Leading;
            top.WidthAnchor.ConstraintEqualTo(body.WidthAnchor).Active = true;
            AddSubview(body);

            var foot = WinoLayout.VStack(10);
            foot.Alignment = NSLayoutAttribute.Leading;
            if (tier.Badge is { Length: > 0 } badge)
                foot.AddArrangedSubview(IntelligenceSettingsViews.SuccessPill(badge));
            if (action is not null)
            {
                foot.AddArrangedSubview(action);
                action.WidthAnchor.ConstraintEqualTo(foot.WidthAnchor).Active = true;
            }
            AddSubview(foot);

            NSLayoutConstraint.ActivateConstraints(
            [
                body.TopAnchor.ConstraintEqualTo(TopAnchor, (nfloat)CardInset),
                body.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, (nfloat)CardInset),
                body.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, (nfloat)(-CardInset)),
                foot.TopAnchor.ConstraintGreaterThanOrEqualTo(body.BottomAnchor, 16),
                foot.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, (nfloat)CardInset),
                foot.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, (nfloat)(-CardInset)),
                foot.BottomAnchor.ConstraintEqualTo(BottomAnchor, (nfloat)(-CardInset)),
            ]);
            var minimumHeight = HeightAnchor.ConstraintGreaterThanOrEqualTo(260);
            minimumHeight.Priority = 750;
            minimumHeight.Active = true;

            AccessibilityRole = NSAccessibilityRoles.RadioButtonRole;
            AccessibilityLabel = tier.Badge is { Length: > 0 } ? $"{tier.Title}, {tier.Badge}" : tier.Title;
            AccessibilityHelp = string.Join(". ", new[] { tier.Kind }.Concat(tier.Features));
            AccessibilityIdentifier = $"UpgradeSheetTier{tier.Plan}";
            Enabled = tier.IsSelectable;
            if (tier.IsIncluded) AlphaValue = (nfloat)0.6;
            Apply();
        }

        public WinoUpgradeTier Tier { get; }

        public event EventHandler<int>? MoveRequested;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                Apply();
            }
        }

        public override bool AcceptsFirstResponder() => Enabled;

        public override void KeyDown(NSEvent theEvent)
        {
            switch (theEvent.KeyCode)
            {
                case 123 or 126:
                    MoveRequested?.Invoke(this, -1);
                    return;
                case 124 or 125:
                    MoveRequested?.Invoke(this, 1);
                    return;
            }
            // WinoPressableView presses on Return; here Return belongs to the sheet's default Upgrade button.
            if (theEvent.CharactersIgnoringModifiers is "\r" or "\u0003")
            {
                NextResponder?.KeyDown(theEvent);
                return;
            }
            base.KeyDown(theEvent);
        }

        protected override void OnPressedChanged() { }

        protected override void OnEnabledChanged() => Apply();

        private void Apply()
        {
            Stroke = _isSelected ? WinoStyle.Accent : WinoSettingsStyle.CardStroke;
            StrokeWidth = _isSelected ? 2 : 1;
            _check.Hidden = !Enabled;
            _check.Icon = _isSelected ? WinoIconGlyph.CheckmarkCircleFilled : WinoIconGlyph.Circle;
            _check.Tint = _isSelected ? WinoStyle.Accent : WinoStyle.TertiaryText;
            AccessibilityValue = new NSNumber(_isSelected ? 1 : 0);
        }

        private static NSColor? IconTint(WinoPlan plan) => plan switch
        {
            WinoPlan.Plus => WinoStyle.Dynamic(WinoStyle.Hex(0xD97706), WinoStyle.Hex(0xFBBF24)),
            WinoPlan.Pro => WinoStyle.Accent,
            _ => null
        };
    }
}

using AppKit;
using CoreAnimation;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Presentation.AppKit;

namespace Wino.Mail.Controls.AppKit.SearchBar;

/// <summary>The round Local, Online and Smart pills at the end of the search bar. The selected pill has a thumb that slides.</summary>
internal sealed class WinoSearchReachPills : NSView
{
    private const double PillWidth = 28;
    private const double PillHeight = 24;
    private const double Gap = 2;

    private static NSColor LocalThumb { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0x000000, 0.09), WinoStyle.Hex(0xFFFFFF, 0.14));

    private readonly CALayer _thumb = new() { CornerRadius = (nfloat)(PillHeight / 2) };
    private readonly WinoSearchBarButton[] _pills;
    private readonly NSLayoutConstraint _width;
    private bool _smartAvailable;
    private SearchBarReach _reach;

    public WinoSearchReachPills()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        WantsLayer = true;
        _thumb.ZPosition = -1;
        Layer!.AddSublayer(_thumb);
        _pills =
        [
            Pill(SearchBarReach.DownloadedOnly, WinoIconGlyph.Desktop, Translator.SearchBar_LocalTooltip),
            Pill(SearchBarReach.IncludeServer, WinoIconGlyph.Globe, Translator.SearchBar_OnlineTooltip),
            Pill(SearchBarReach.Smart, WinoIconGlyph.Sparkle, Translator.SearchBar_SmartTooltip)
        ];
        _pills[2].Hidden = true;
        HeightAnchor.ConstraintEqualTo((nfloat)PillHeight).Active = true;
        _width = WidthAnchor.ConstraintEqualTo((nfloat)WidthOf(2));
        _width.Active = true;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.RadioGroupRole;
        AccessibilityLabel = Translator.SearchBar_SearchIn;
        AccessibilityChildren = _pills;
        Apply(animate: false);
    }

    /// <summary>The user chose a pill.</summary>
    public event EventHandler<SearchBarReach>? Chosen;

    public SearchBarReach Reach => _reach;

    public bool IsSmartAvailable
    {
        get => _smartAvailable;
        set
        {
            if (_smartAvailable == value) return;
            _smartAvailable = value;
            _pills[2].Hidden = !value;
            _width.Constant = (nfloat)WidthOf(value ? 3 : 2);
            AccessibilityChildren = value ? _pills : _pills[..2];
            NeedsLayout = true;
        }
    }

    public NSView SmartPill => _pills[2];

    public void SetReach(SearchBarReach reach, bool animate)
    {
        if (_reach == reach) return;
        _reach = reach;
        Apply(animate);
        if (reach == SearchBarReach.Smart && animate) _pills[2].Pop();
    }

    public void ApplyLanguage()
    {
        _pills[0].Label = Translator.SearchBar_LocalTooltip;
        _pills[1].Label = Translator.SearchBar_OnlineTooltip;
        _pills[2].Label = Translator.SearchBar_SmartTooltip;
        AccessibilityLabel = Translator.SearchBar_SearchIn;
    }

    public void Refresh() => Apply(animate: false);

    public override void Layout()
    {
        base.Layout();
        for (int index = 0; index < _pills.Length; index++) _pills[index].SetFrameOrigin(new CGPoint(PillX(index), 0));
        PlaceThumb(animate: false);
    }

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        Apply(animate: false);
    }

    private WinoSearchBarButton Pill(SearchBarReach reach, WinoIconGlyph glyph, string label)
    {
        var pill = new WinoSearchBarButton(glyph, 14, label, PillWidth, PillHeight, PillHeight / 2) { TranslatesAutoresizingMaskIntoConstraints = true };
        pill.SetFrameSize(new CGSize(PillWidth, PillHeight));
        pill.AccessibilityRole = NSAccessibilityRoles.RadioButtonRole;
        pill.OnActivated(this, owner => owner.Chosen?.Invoke(owner, reach));
        pill.Step = step => Step((int)reach + step);
        AddSubview(pill);
        return pill;
    }

    private bool Step(int index)
    {
        if (index < 0 || index >= (_smartAvailable ? 3 : 2)) return false;
        Window?.MakeFirstResponder(_pills[index]);
        Chosen?.Invoke(this, (SearchBarReach)index);
        return true;
    }

    private void Apply(bool animate)
    {
        for (int index = 0; index < _pills.Length; index++)
        {
            bool selected = index == (int)_reach;
            var pill = _pills[index];
            pill.ShowsHover = !selected;
            pill.AccessibilityValue = Foundation.NSNumber.FromBoolean(selected);
            pill.Tint = !selected ? WinoStyle.SecondaryText
                : _reach == SearchBarReach.Smart ? NSColor.White
                : _reach == SearchBarReach.IncludeServer ? WinoStyle.Accent
                : WinoStyle.PrimaryText;
            pill.NeedsDisplay = true;
        }
        EffectiveAppearance.PerformAsCurrentDrawingAppearance(() =>
        {
            CATransaction.Begin();
            CATransaction.DisableActions = !animate;
            CATransaction.AnimationDuration = 0.2;
            _thumb.BackgroundColor = _reach switch
            {
                SearchBarReach.Smart => WinoSmartSearchStyle.Thumb.CGColor,
                SearchBarReach.IncludeServer => WinoStyle.Accent.ColorWithAlphaComponent((nfloat)0.22).CGColor,
                _ => LocalThumb.CGColor
            };
            bool contrast = WinoSmartSearchStyle.IncreasesContrast;
            _thumb.BorderWidth = contrast ? 1 : 0;
            _thumb.BorderColor = contrast ? NSColor.Label.CGColor : null;
            CATransaction.Commit();
        });
        PlaceThumb(animate);
    }

    private void PlaceThumb(bool animate)
    {
        var frame = new CGRect(PillX((int)_reach), 0, PillWidth, PillHeight);
        if (_thumb.Frame == frame) return;
        CATransaction.Begin();
        CATransaction.DisableActions = !animate || WinoSmartSearchStyle.ReducesMotion;
        CATransaction.AnimationDuration = 0.28;
        CATransaction.AnimationTimingFunction = CAMediaTimingFunction.FromControlPoints(0.1f, 0.9f, 0.2f, 1);
        _thumb.Frame = frame;
        CATransaction.Commit();
    }

    private nfloat PillX(int index)
    {
        double x = index * (PillWidth + Gap);
        return (nfloat)(UserInterfaceLayoutDirection == NSUserInterfaceLayoutDirection.RightToLeft ? _width.Constant - PillWidth - x : x);
    }

    private static double WidthOf(int pills) => pills * PillWidth + (pills - 1) * Gap;
}

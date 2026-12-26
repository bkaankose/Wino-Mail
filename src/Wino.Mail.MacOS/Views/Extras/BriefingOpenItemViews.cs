using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Extras;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Extras;

/// <summary>The tint of each briefing category (Windows BriefingOpenItemsPanel: terracotta, ochre, slate, sage).</summary>
internal static class BriefingCategoryColors
{
    public static NSColor ToDo { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0xA14A32), WinoStyle.Hex(0xE8A08A));
    public static NSColor Waiting { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0x8A6A14), WinoStyle.Hex(0xDDBF73));
    public static NSColor GoodToKnow { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0x4B6584), WinoStyle.Hex(0xA9BEDA));
    public static NSColor Done { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0x4C7A54), WinoStyle.Hex(0xA3CDA9));
    public static NSColor DoneFill { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0x4C7A54), WinoStyle.Hex(0x3F6E48));

    public static NSColor Of(BriefingLineGroup group) => group switch
    {
        BriefingLineGroup.Waiting => Waiting,
        BriefingLineGroup.GoodToKnow => GoodToKnow,
        BriefingLineGroup.Done => Done,
        _ => ToDo,
    };
}

/// <summary>
/// One category of the briefing: its icon on a tinted circle with the name below, a dot while it has new items, and on
/// Waiting the open count instead of the dot. The selected one has a stronger tint, a ring and the accent underline.
/// Each tile is a radio button for VoiceOver; its name says when it has new items.
/// </summary>
internal sealed class BriefingCategoryTile : WinoPressableView
{
    private const double CircleSize = 34;

    private readonly NSColor _color;
    private readonly WinoSurfaceView _circle;
    private readonly WinoSurfaceView _dot;
    private readonly WinoSurfaceView _count;
    private readonly NSTextField _countText;
    private readonly WinoSurfaceView _underline;
    private readonly NSTextField _label;
    private bool _selected;

    public BriefingCategoryTile(BriefingLineGroup group, WinoIconGlyph glyph, string label)
    {
        Group = group;
        _color = BriefingCategoryColors.Of(group);
        TranslatesAutoresizingMaskIntoConstraints = false;
        CornerRadius = 6;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.RadioButtonRole;
        AccessibilityLabel = label;
        ToolTip = label;

        _circle = new WinoSurfaceView { CornerRadius = CircleSize / 2, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(_circle, CircleSize, CircleSize);
        var icon = new WinoIconView(glyph, 17, _color) { TranslatesAutoresizingMaskIntoConstraints = false };
        _circle.AddSubview(icon);
        icon.CenterXAnchor.ConstraintEqualTo(_circle.CenterXAnchor).Active = true;
        icon.CenterYAnchor.ConstraintEqualTo(_circle.CenterYAnchor).Active = true;

        _dot = new WinoSurfaceView { CornerRadius = 4.5, Fill = WinoStyle.Accent, Hidden = true, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(_dot, 9, 9);
        _countText = WinoStyle.Label(string.Empty, NSFont.MonospacedDigitSystemFontOfSize(10, NSFontWeight.Semibold), WinoStyle.SecondaryText);
        _count = new WinoSurfaceView { CornerRadius = 8, Hidden = true, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(_countText, _count, 1, 5, 1, 5);
        _count.HeightAnchor.ConstraintEqualTo(16).Active = true;
        _count.WidthAnchor.ConstraintGreaterThanOrEqualTo(16).Active = true;

        _label = WinoStyle.Label(label, WinoStyle.Caption, WinoStyle.SecondaryText);
        _label.Alignment = NSTextAlignment.Center;
        _underline = new WinoSurfaceView { CornerRadius = 1, Fill = WinoStyle.Accent, Hidden = true, TranslatesAutoresizingMaskIntoConstraints = false };

        foreach (var view in new NSView[] { _circle, _dot, _count, _label, _underline })
        {
            view.TranslatesAutoresizingMaskIntoConstraints = false;
            AddSubview(view);
        }
        foreach (var view in new NSView[] { icon, _circle, _dot, _count, _countText, _label, _underline }) view.AccessibilityElement = false;

        NSLayoutConstraint.ActivateConstraints(
        [
            _circle.TopAnchor.ConstraintEqualTo(TopAnchor, 6),
            _circle.CenterXAnchor.ConstraintEqualTo(CenterXAnchor),
            _dot.TopAnchor.ConstraintEqualTo(_circle.TopAnchor, -1),
            _dot.TrailingAnchor.ConstraintEqualTo(_circle.TrailingAnchor, 2),
            _count.TopAnchor.ConstraintEqualTo(_circle.TopAnchor, -4),
            _count.LeadingAnchor.ConstraintEqualTo(_circle.TrailingAnchor, -12),
            _label.TopAnchor.ConstraintEqualTo(_circle.BottomAnchor, 4),
            _label.LeadingAnchor.ConstraintGreaterThanOrEqualTo(LeadingAnchor, 2),
            _label.TrailingAnchor.ConstraintLessThanOrEqualTo(TrailingAnchor, -2),
            _label.CenterXAnchor.ConstraintEqualTo(CenterXAnchor),
            _underline.TopAnchor.ConstraintEqualTo(_label.BottomAnchor, 4),
            _underline.HeightAnchor.ConstraintEqualTo(2),
            _underline.CenterXAnchor.ConstraintEqualTo(CenterXAnchor),
            _underline.WidthAnchor.ConstraintEqualTo(_label.WidthAnchor),
            _underline.BottomAnchor.ConstraintEqualTo(BottomAnchor, -4)
        ]);
        Apply();
    }

    public BriefingLineGroup Group { get; }

    public bool IsSelected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; Apply(); }
    }

    /// <summary>The dot for new items; Waiting passes its count instead.</summary>
    public void SetState(string accessibleName, bool hasNew, int count = 0, string countText = "")
    {
        AccessibilityLabel = accessibleName;
        var showCount = count > 0;
        _dot.Hidden = showCount || !hasNew;
        _count.Hidden = !showCount;
        _countText.StringValue = countText;
        _count.Fill = hasNew ? WinoStyle.Accent : WinoStyle.SubtleFill;
        _countText.TextColor = hasNew ? NSColor.White : WinoStyle.SecondaryText;
    }

    public void RefreshAccent()
    {
        _dot.Fill = WinoStyle.Accent;
        _underline.Fill = WinoStyle.Accent;
        if (!_count.Hidden && _countText.TextColor == NSColor.White) _count.Fill = WinoStyle.Accent;
    }

    private void Apply()
    {
        _circle.Fill = _color.ColorWithAlphaComponent(_selected ? 0.24f : 0.13f);
        _circle.Stroke = _selected ? _color : null;
        _circle.StrokeWidth = _selected ? 1.5 : 0;
        _label.TextColor = _selected ? WinoStyle.PrimaryText : WinoStyle.SecondaryText;
        _label.Font = _selected ? WinoStyle.CaptionStrong : WinoStyle.Caption;
        _underline.Hidden = !_selected;
        AccessibilityValue = NSNumber.FromBoolean(_selected);
    }

    public override bool AccessibilityPerformPress()
    {
        OnActivated();
        return true;
    }
}

/// <summary>
/// One open item: the sender's picture, the title, "sender · date", the typed action button when it has one and the Done
/// circle at the right end, always visible. A click anywhere else on the card opens the mail; the menu has Open mail, the
/// action, Mark as done and the values to copy.
/// </summary>
internal sealed class BriefingOpenItemCardView : WinoPressableView
{
    private static readonly NSColor CardFill = WinoStyle.Dynamic(WinoStyle.Hex(0xFFFFFF, 0.72), WinoStyle.Hex(0xFFFFFF, 0.06));
    private static readonly NSColor CardStroke = WinoStyle.Dynamic(WinoStyle.Hex(0x000000, 0.07), WinoStyle.Hex(0xFFFFFF, 0.08));

    private readonly BriefingOpenItemViewModel _item;
    private readonly IBriefingCardHost _host;

    public BriefingOpenItemCardView(BriefingOpenItemViewModel item, IBriefingCardHost host)
    {
        _item = item;
        _host = host;
        TranslatesAutoresizingMaskIntoConstraints = false;
        CornerRadius = 8;
        Fill = CardFill;
        Stroke = CardStroke;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.ButtonRole;
        AccessibilityLabel = item.AutomationName;
        AccessibilityHelp = Translator.DailyBriefing_ActionOpen;

        var picture = new WinoContactPicture(28);
        picture.SetIdentity(item.HasSender ? item.SenderName : item.Title, string.IsNullOrEmpty(item.SenderAddress) ? item.SenderName : item.SenderAddress);
        picture.AccessibilityElement = false;

        var title = WinoStyle.Label(item.Title, WinoStyle.BodyMedium, item.IsDone ? WinoStyle.SecondaryText : WinoStyle.PrimaryText);
        title.LineBreakMode = NSLineBreakMode.TruncatingTail;
        title.ToolTip = item.Title;
        title.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var subtitle = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
        subtitle.AttributedStringValue = Subtitle(item);
        subtitle.LineBreakMode = NSLineBreakMode.TruncatingTail;
        subtitle.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        subtitle.Hidden = !item.HasSender && !item.HasDate;
        var text = WinoLayout.VStack(1, title, subtitle);
        text.Alignment = NSLayoutAttribute.Leading;
        text.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        text.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        foreach (var view in new NSView[] { title, subtitle, text }) view.AccessibilityElement = false;

        var row = WinoLayout.HStack(10, picture, text);
        row.Alignment = NSLayoutAttribute.CenterY;
        row.Distribution = NSStackViewDistribution.Fill;
        if (item.HasAction)
        {
            var action = new NSButton
            {
                Title = item.ActionButtonLabel,
                BezelStyle = NSBezelStyle.Rounded,
                ControlSize = NSControlSize.Small,
                Font = NSFont.SystemFontOfSize(NSFont.SmallSystemFontSize),
                Image = WinoIcons.Image(item.ActionGlyph, 12),
                ImagePosition = NSCellImagePosition.ImageLeading,
                ToolTip = item.ActionToolTip,
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            WinoAccessibility.Label(action, item.ActionToolTip);
            action.SetContentCompressionResistancePriority(760, NSLayoutConstraintOrientation.Horizontal);
            action.SetContentHuggingPriorityForOrientation(760, NSLayoutConstraintOrientation.Horizontal);
            WinoControlEvents.OnActivated(action, this, static card => card._host.ExecuteAction(card._item));
            row.AddArrangedSubview(action);
        }

        var done = new BriefingDoneButton(item.IsDone, item.ToggleLabel);
        done.Clicked += (_, _) => _host.ToggleDone(_item);
        row.AddArrangedSubview(done);
        row.SetCustomSpacing(8, row.ArrangedSubviews[^2]);
        WinoLayout.Fill(row, this, 8, 10, 8, 8);
    }

    public BriefingOpenItemViewModel Item => _item;

    private static NSAttributedString Subtitle(BriefingOpenItemViewModel item)
    {
        var result = new NSMutableAttributedString();
        var plain = new NSStringAttributes { Font = WinoStyle.Caption, ForegroundColor = WinoStyle.SecondaryText };
        if (item.HasSender) result.Append(new NSAttributedString(item.SenderName, plain));
        if (item.HasSenderAndDate) result.Append(new NSAttributedString(" · ", plain));
        if (item.HasDate)
        {
            var date = new NSStringAttributes { Font = WinoStyle.Caption, ForegroundColor = item.IsDateOverdue ? WinoStyle.Critical : WinoStyle.SecondaryText };
            result.Append(new NSAttributedString(item.DateText, date));
        }
        return result;
    }

    protected override void OnActivated() => _host.OpenMail(_item);

    protected override void OnPressedChanged() => Fill = IsPressed ? WinoStyle.RowHoverFill : CardFill;

    public override NSMenu? MenuForEvent(NSEvent theEvent) => _host.CreateMenu(_item);
}

/// <summary>The Done circle: an empty ring on an open item, a filled check in Done (which opens the item again).</summary>
internal sealed class BriefingDoneButton : WinoPressableView
{
    private const double Size = 22;

    public BriefingDoneButton(bool isDone, string label)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        WinoLayout.Size(this, Size, Size);
        CornerRadius = Size / 2;
        StrokeWidth = 1.5;
        Stroke = isDone ? null : WinoStyle.SecondaryText;
        Fill = isDone ? BriefingCategoryColors.DoneFill : null;
        ToolTip = label;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.ButtonRole;
        AccessibilityLabel = label;
        SetContentHuggingPriorityForOrientation(760, NSLayoutConstraintOrientation.Horizontal);
        SetContentCompressionResistancePriority(760, NSLayoutConstraintOrientation.Horizontal);
        if (isDone)
        {
            var check = new WinoIconView(WinoIconGlyph.Checkmark, 12, NSColor.White) { TranslatesAutoresizingMaskIntoConstraints = false, AccessibilityElement = false };
            AddSubview(check);
            check.CenterXAnchor.ConstraintEqualTo(CenterXAnchor).Active = true;
            check.CenterYAnchor.ConstraintEqualTo(CenterYAnchor).Active = true;
        }
    }

    public override CGSize IntrinsicContentSize => new(Size, Size);
}

/// <summary>What the cards ask of the panel; the panel forwards each request to the shared ViewModel.</summary>
internal interface IBriefingCardHost
{
    void OpenMail(BriefingOpenItemViewModel item);
    void ExecuteAction(BriefingOpenItemViewModel item);
    void ToggleDone(BriefingOpenItemViewModel item);
    NSMenu CreateMenu(BriefingOpenItemViewModel item);
}

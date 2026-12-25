using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Extras;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Extras;

/// <summary>The tint of each briefing category (Windows BriefingOpenItemsPanel: terracotta, ochre, slate, sage).</summary>
internal static class BriefingCategoryColors
{
    public static UIColor ToDo { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0xA14A32), WinoStyle.Hex(0xE8A08A));
    public static UIColor Waiting { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0x8A6A14), WinoStyle.Hex(0xDDBF73));
    public static UIColor GoodToKnow { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0x4B6584), WinoStyle.Hex(0xA9BEDA));
    public static UIColor Done { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0x4C7A54), WinoStyle.Hex(0xA3CDA9));
    public static UIColor DoneFill { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0x4C7A54), WinoStyle.Hex(0x3F6E48));

    public static UIColor Of(BriefingLineGroup group) => group switch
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
/// VoiceOver reads it as a button with the selected trait; its name says when it has new items.
/// </summary>
internal sealed class BriefingCategoryTile : WinoPressableView
{
    private const double CircleSize = 40;

    private readonly UIColor _color;
    private readonly WinoSurfaceView _circle;
    private readonly WinoSurfaceView _dot;
    private readonly WinoSurfaceView _count;
    private readonly UILabel _countText;
    private readonly WinoSurfaceView _underline;
    private readonly UILabel _label;
    private bool _selected;

    public BriefingCategoryTile(BriefingLineGroup group, WinoIconGlyph glyph, string label)
    {
        Group = group;
        _color = BriefingCategoryColors.Of(group);
        TranslatesAutoresizingMaskIntoConstraints = false;
        CornerRadius = 10;
        IsAccessibilityElement = true;
        AccessibilityLabel = label;

        _circle = new WinoSurfaceView { CornerRadius = CircleSize / 2, TranslatesAutoresizingMaskIntoConstraints = false, UserInteractionEnabled = false };
        WinoLayout.Size(_circle, CircleSize, CircleSize);
        var icon = new WinoIconView(glyph, 19, _color) { TranslatesAutoresizingMaskIntoConstraints = false };
        _circle.AddSubview(icon);
        icon.CenterXAnchor.ConstraintEqualTo(_circle.CenterXAnchor).Active = true;
        icon.CenterYAnchor.ConstraintEqualTo(_circle.CenterYAnchor).Active = true;

        _dot = new WinoSurfaceView { CornerRadius = 5, Fill = WinoStyle.Accent, Hidden = true, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(_dot, 10, 10);
        _countText = WinoStyle.Label(string.Empty, UIFont.MonospacedDigitSystemFontOfSize(11, UIFontWeight.Semibold), WinoStyle.SecondaryText);
        _count = new WinoSurfaceView { CornerRadius = 9, Hidden = true, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(_countText, _count, 1, 5, 1, 5);
        _count.HeightAnchor.ConstraintEqualTo(18).Active = true;
        _count.WidthAnchor.ConstraintGreaterThanOrEqualTo(18).Active = true;

        _label = WinoStyle.Label(label, WinoStyle.Caption, WinoStyle.SecondaryText);
        _label.TextAlignment = UITextAlignment.Center;
        _label.AdjustsFontSizeToFitWidth = true;
        _label.MinimumScaleFactor = 0.8f;
        _underline = new WinoSurfaceView { CornerRadius = 1, Fill = WinoStyle.Accent, Hidden = true, TranslatesAutoresizingMaskIntoConstraints = false };

        foreach (var view in new UIView[] { _circle, _dot, _count, _label, _underline })
        {
            view.TranslatesAutoresizingMaskIntoConstraints = false;
            view.UserInteractionEnabled = false;
            AddSubview(view);
        }

        NSLayoutConstraint.ActivateConstraints(
        [
            _circle.TopAnchor.ConstraintEqualTo(TopAnchor, 6),
            _circle.CenterXAnchor.ConstraintEqualTo(CenterXAnchor),
            _dot.TopAnchor.ConstraintEqualTo(_circle.TopAnchor, -1),
            _dot.TrailingAnchor.ConstraintEqualTo(_circle.TrailingAnchor, 2),
            _count.TopAnchor.ConstraintEqualTo(_circle.TopAnchor, -5),
            _count.LeadingAnchor.ConstraintEqualTo(_circle.TrailingAnchor, -14),
            _label.TopAnchor.ConstraintEqualTo(_circle.BottomAnchor, 5),
            _label.LeadingAnchor.ConstraintGreaterThanOrEqualTo(LeadingAnchor, 2),
            _label.TrailingAnchor.ConstraintLessThanOrEqualTo(TrailingAnchor, -2),
            _label.CenterXAnchor.ConstraintEqualTo(CenterXAnchor),
            _underline.TopAnchor.ConstraintEqualTo(_label.BottomAnchor, 5),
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
        _countText.Text = countText;
        _count.Fill = hasNew ? WinoStyle.Accent : UIColor.SecondarySystemGroupedBackground;
        _count.Stroke = hasNew ? null : UIColor.Separator;
        _count.StrokeWidth = hasNew ? 0 : 1;
        _countText.TextColor = hasNew ? UIColor.White : WinoStyle.PrimaryText;
    }

    public void RefreshAccent()
    {
        _dot.Fill = WinoStyle.Accent;
        _underline.Fill = WinoStyle.Accent;
        if (!_count.Hidden && _countText.TextColor == UIColor.White) _count.Fill = WinoStyle.Accent;
    }

    private void Apply()
    {
        _circle.Fill = _color.ColorWithAlpha(_selected ? 0.24f : 0.13f);
        _circle.Stroke = _selected ? _color : null;
        _circle.StrokeWidth = _selected ? 1.5 : 0;
        _label.TextColor = _selected ? WinoStyle.PrimaryText : WinoStyle.SecondaryText;
        _label.Font = _selected ? WinoStyle.CaptionStrong : WinoStyle.Caption;
        _underline.Hidden = !_selected;
        AccessibilityTraits = _selected ? UIAccessibilityTrait.Button | UIAccessibilityTrait.Selected : UIAccessibilityTrait.Button;
    }
}

/// <summary>
/// One open item: the sender's picture, the title, "sender · date", the typed action button when it has one and the Done
/// circle at the trailing end. A tap anywhere else on the card opens the mail; a long press opens the menu with Open
/// mail, the action, Mark as done and the values to copy. The action and Done controls are 44 pt targets.
/// </summary>
internal sealed class BriefingOpenItemCardView : WinoPressableView
{
    private static readonly UIColor CardFill = UIColor.SecondarySystemGroupedBackground;

    private readonly BriefingOpenItemViewModel _item;
    private readonly IBriefingCardHost _host;

    public BriefingOpenItemCardView(BriefingOpenItemViewModel item, IBriefingCardHost host)
    {
        _item = item;
        _host = host;
        TranslatesAutoresizingMaskIntoConstraints = false;
        CornerRadius = 12;
        Fill = CardFill;
        IsAccessibilityElement = false;

        var picture = new WinoContactPicture(32) { UserInteractionEnabled = false };
        picture.SetIdentity(item.HasSender ? item.SenderName : item.Title, string.IsNullOrEmpty(item.SenderAddress) ? item.SenderName : item.SenderAddress);

        // Two lines: on a phone the action button leaves the title little width.
        var title = WinoStyle.Label(item.Title, WinoStyle.Scaled(16, UIFontWeight.Medium), item.IsDone ? WinoStyle.SecondaryText : WinoStyle.PrimaryText, 2);
        title.LineBreakMode = UILineBreakMode.TailTruncation;
        WinoLayout.Priorities(title, UILayoutConstraintAxis.Horizontal, 1, 250);
        var subtitle = WinoStyle.Label(null, WinoStyle.Description, WinoStyle.SecondaryText);
        subtitle.AttributedText = Subtitle(item);
        subtitle.LineBreakMode = UILineBreakMode.TailTruncation;
        WinoLayout.Priorities(subtitle, UILayoutConstraintAxis.Horizontal, 1, 250);
        subtitle.Hidden = !item.HasSender && !item.HasDate;
        var text = WinoLayout.VStack(2, title, subtitle);
        text.Alignment = UIStackViewAlignment.Leading;
        text.UserInteractionEnabled = false;
        WinoLayout.Priorities(text, UILayoutConstraintAxis.Horizontal, 1, 250);

        // The card body is one VoiceOver element that opens the mail; the buttons stay their own elements.
        var body = new UIView { TranslatesAutoresizingMaskIntoConstraints = false, IsAccessibilityElement = true, UserInteractionEnabled = false };
        body.AccessibilityLabel = item.AutomationName;
        body.AccessibilityHint = Translator.DailyBriefing_ActionOpen;
        body.AccessibilityTraits = UIAccessibilityTrait.Button;
        var bodyRow = WinoLayout.HStack(10, picture, text);
        bodyRow.Alignment = UIStackViewAlignment.Center;
        bodyRow.UserInteractionEnabled = false;
        WinoLayout.Fill(bodyRow, body);
        WinoLayout.Priorities(body, UILayoutConstraintAxis.Horizontal, 1, 250);
        body.AccessibilityCustomActions = CustomActions();

        var row = WinoLayout.HStack(6, body);
        row.Alignment = UIStackViewAlignment.Center;
        if (item.HasAction)
        {
            var configuration = UIButtonConfiguration.GrayButtonConfiguration;
            configuration.Title = item.ActionButtonLabel;
            configuration.Image = WinoIcons.Image(item.ActionGlyph, 13, WinoStyle.Accent);
            configuration.ImagePadding = 4;
            configuration.CornerStyle = UIButtonConfigurationCornerStyle.Capsule;
            configuration.ButtonSize = UIButtonConfigurationSize.Small;
            configuration.BaseForegroundColor = WinoStyle.Accent;
            var action = new UIButton(UIButtonType.System) { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
            action.AccessibilityLabel = item.ActionToolTip;
            action.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
            WinoLayout.Priorities(action, UILayoutConstraintAxis.Horizontal, 760, 760);
            action.PrimaryActionTriggered += (_, _) => _host.ExecuteAction(_item);
            row.AddArrangedSubview(action);
        }

        var done = new BriefingDoneButton(item.IsDone, item.ToggleLabel);
        done.TouchUpInside += (_, _) => _host.ToggleDone(_item);
        row.AddArrangedSubview(done);
        WinoLayout.Fill(row, this, 6, 12, 6, 2);
        HeightAnchor.ConstraintGreaterThanOrEqualTo(60).Active = true;

        AddInteraction(new UIContextMenuInteraction(new CardMenuDelegate(this)));
    }

    public BriefingOpenItemViewModel Item => _item;

    private UIAccessibilityCustomAction[] CustomActions()
    {
        var actions = new List<UIAccessibilityCustomAction>();
        if (_item.HasAction) actions.Add(new UIAccessibilityCustomAction(_item.ActionLabel, (Func<UIAccessibilityCustomAction, bool>)(_ => { _host.ExecuteAction(_item); return true; })));
        actions.Add(new UIAccessibilityCustomAction(_item.ToggleLabel, (Func<UIAccessibilityCustomAction, bool>)(_ => { _host.ToggleDone(_item); return true; })));
        return [.. actions];
    }

    private static NSAttributedString Subtitle(BriefingOpenItemViewModel item)
    {
        var result = new NSMutableAttributedString();
        var plain = new UIStringAttributes { Font = WinoStyle.Description, ForegroundColor = WinoStyle.SecondaryText };
        if (item.HasSender) result.Append(new NSAttributedString(item.SenderName, plain));
        if (item.HasSenderAndDate) result.Append(new NSAttributedString(" · ", plain));
        if (item.HasDate)
        {
            var date = new UIStringAttributes { Font = WinoStyle.Description, ForegroundColor = item.IsDateOverdue ? WinoStyle.Critical : WinoStyle.SecondaryText };
            result.Append(new NSAttributedString(item.DateText, date));
        }
        return result;
    }

    protected override void OnActivated() => _host.OpenMail(_item);

    private sealed class CardMenuDelegate(BriefingOpenItemCardView card) : UIContextMenuInteractionDelegate
    {
        public override UIContextMenuConfiguration? GetConfigurationForMenu(UIContextMenuInteraction interaction, CoreGraphics.CGPoint location)
            => UIContextMenuConfiguration.Create(null, null, _ => card._host.CreateMenu(card._item));
    }
}

/// <summary>The Done circle in a 44 pt target: an empty ring on an open item, a filled check in Done (which opens the item again).</summary>
internal sealed class BriefingDoneButton : UIControl
{
    private const double Size = 24;

    public BriefingDoneButton(bool isDone, string label)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        WinoLayout.Size(this, 44, 44);
        IsAccessibilityElement = true;
        AccessibilityLabel = label;
        AccessibilityTraits = UIAccessibilityTrait.Button;
        WinoLayout.Priorities(this, UILayoutConstraintAxis.Horizontal, 760, 760);

        var circle = new WinoSurfaceView
        {
            CornerRadius = Size / 2,
            StrokeWidth = 1.5,
            Stroke = isDone ? null : UIColor.TertiaryLabel,
            Fill = isDone ? BriefingCategoryColors.DoneFill : null,
            UserInteractionEnabled = false,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Size(circle, Size, Size);
        AddSubview(circle);
        circle.CenterXAnchor.ConstraintEqualTo(CenterXAnchor).Active = true;
        circle.CenterYAnchor.ConstraintEqualTo(CenterYAnchor).Active = true;
        if (isDone)
        {
            var check = new WinoIconView(WinoIconGlyph.Checkmark, 13, UIColor.White) { TranslatesAutoresizingMaskIntoConstraints = false };
            circle.AddSubview(check);
            check.CenterXAnchor.ConstraintEqualTo(circle.CenterXAnchor).Active = true;
            check.CenterYAnchor.ConstraintEqualTo(circle.CenterYAnchor).Active = true;
        }
    }
}

/// <summary>What the cards ask of the panel; the panel forwards each request to the shared ViewModel.</summary>
internal interface IBriefingCardHost
{
    void OpenMail(BriefingOpenItemViewModel item);
    void ExecuteAction(BriefingOpenItemViewModel item);
    void ToggleDone(BriefingOpenItemViewModel item);
    UIMenu CreateMenu(BriefingOpenItemViewModel item);
}

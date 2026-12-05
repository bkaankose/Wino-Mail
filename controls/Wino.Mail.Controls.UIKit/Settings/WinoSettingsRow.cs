using Foundation;
using UIKit;
using Wino.Core.Domain.Enums;
using Wino.Presentation.UIKit;

namespace Wino.Mail.Controls.UIKit.Settings;

/// <summary>What a row shows at its trailing edge after its value: nothing, a page chevron, or the up-down glyph of a pop-up.</summary>
public enum WinoSettingsAccessory
{
    None,
    Chevron,
    UpDown,
}

/// <summary>
/// One row of an iOS settings group (design/components). A title that wraps to two lines, an optional second line for
/// identity, an optional leading tile or picture, and a trailing value, control or accessory. A control that edits the
/// row's value on a line of its own (segmented, slider, swatches) goes in <see cref="Detail"/>. Rows are at least 44 pt
/// tall, and the group they sit in draws their surface and the hairline between them.
/// </summary>
public sealed class WinoSettingsRow : UIView
{
    private readonly UILabel _title;
    private readonly UILabel _subtitle;
    private readonly UILabel _value;
    private readonly WinoIconView _accessory;
    private readonly UIStackView _trailingBox;
    private readonly UIStackView _body;
    private readonly UIStackView _line;
    private readonly WinoSeparator _separator;
    private readonly NSLayoutConstraint _separatorLeading;
    private readonly WinoIconView _check;
    private readonly UIView? _leading;
    private UIView? _trailing;
    private UIView? _detail;
    private UIControl? _hitTarget;
    private bool _activates;
    private bool _isAction;
    private bool _isDestructive;
    private bool _rowEnabled = true;
    private bool _isChecked;
    private WinoSettingsAccessory _accessoryKind;
    private WinoSurfaceView? _titleChip;
    private UIColor? _titleChipText;

    public WinoSettingsRow(string title, UIView? leading = null)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        _leading = leading;

        _title = WinoStyle.Label(title, WinoSettingsStyle.Body, WinoSettingsStyle.Label, 2);
        _title.LineBreakMode = UILineBreakMode.TailTruncation;
        _title.SetContentCompressionResistancePriority(750, UILayoutConstraintAxis.Horizontal);
        _title.SetContentHuggingPriority(250, UILayoutConstraintAxis.Horizontal);

        _subtitle = WinoStyle.Label(null, WinoSettingsStyle.Footnote, WinoSettingsStyle.SecondaryLabel, 1);
        _subtitle.LineBreakMode = UILineBreakMode.TailTruncation;
        _subtitle.Hidden = true;

        var text = WinoLayout.VStack(1, _title, _subtitle);
        text.Alignment = UIStackViewAlignment.Leading;
        text.SetContentCompressionResistancePriority(750, UILayoutConstraintAxis.Horizontal);

        _value = WinoStyle.Label(null, WinoSettingsStyle.Body, WinoSettingsStyle.SecondaryLabel, 1);
        _value.LineBreakMode = UILineBreakMode.TailTruncation;
        _value.TextAlignment = UITextAlignment.Right;
        _value.SetContentCompressionResistancePriority(250, UILayoutConstraintAxis.Horizontal);
        _value.SetContentHuggingPriority(750, UILayoutConstraintAxis.Horizontal);
        _value.Hidden = true;

        _accessory = new WinoIconView(WinoIconGlyph.ChevronRight, 13, WinoSettingsStyle.Chevron) { Hidden = true };
        _accessory.SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);

        _check = new WinoIconView(WinoIconGlyph.Checkmark, 20, WinoSettingsStyle.Accent) { Hidden = true };
        _check.SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);

        _trailingBox = WinoLayout.HStack(6, _value, _accessory, _check);
        _trailingBox.Alignment = UIStackViewAlignment.Center;
        _trailingBox.SetContentHuggingPriority(750, UILayoutConstraintAxis.Horizontal);

        var parts = new List<UIView>();
        if (leading is not null) parts.Add(leading);
        parts.Add(text);
        parts.Add(_trailingBox);
        _line = WinoLayout.HStack(WinoSettingsStyle.TitleGap, parts.ToArray());
        _line.Alignment = UIStackViewAlignment.Center;

        _body = WinoLayout.VStack(8, _line);
        _body.Alignment = UIStackViewAlignment.Fill;
        WinoLayout.Fill(_body, this, WinoSettingsStyle.RowVerticalInset, WinoSettingsStyle.SideInset, WinoSettingsStyle.RowVerticalInset, WinoSettingsStyle.SideInset);
        _value.WidthAnchor.ConstraintLessThanOrEqualTo(WidthAnchor, 0.5f).Active = true;

        var minimumHeight = HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoSettingsStyle.RowMinHeight);
        minimumHeight.Priority = 999;
        minimumHeight.Active = true;

        _separator = new WinoSeparator { Fill = WinoSettingsStyle.RowSeparator, TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        AddSubview(_separator);
        _separatorLeading = leading is null
            ? _separator.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, (nfloat)WinoSettingsStyle.SideInset)
            : _separator.LeadingAnchor.ConstraintEqualTo(text.LeadingAnchor);
        NSLayoutConstraint.ActivateConstraints(
        [
            _separator.TopAnchor.ConstraintEqualTo(TopAnchor),
            _separator.TrailingAnchor.ConstraintEqualTo(TrailingAnchor),
            _separator.HeightAnchor.ConstraintEqualTo(0.5f),
            _separatorLeading,
        ]);

        IsAccessibilityElement = false;
        UpdateLineVisibility();
    }

    /// <summary>The row title. It wraps to two lines before it truncates; an empty title leaves only the detail control.</summary>
    public string Title
    {
        get => _title.Text ?? string.Empty;
        set
        {
            _title.Text = value ?? string.Empty;
            _title.Hidden = string.IsNullOrEmpty(value);
            UpdateLineVisibility();
            UpdateAccessibility();
        }
    }

    /// <summary>The identity line under the title (an account address, a rule pattern). Never a description of the setting.</summary>
    public string? Subtitle
    {
        get => _subtitle.Text;
        set
        {
            _subtitle.Text = value ?? string.Empty;
            _subtitle.Hidden = string.IsNullOrEmpty(value);
            UpdateLineVisibility();
            UpdateAccessibility();
        }
    }

    /// <summary>The current value at the trailing edge, in secondary text. Never more than half the row.</summary>
    public string? Value
    {
        get => _value.Text;
        set
        {
            _value.Text = value ?? string.Empty;
            UpdateTrailingVisibility();
            UpdateAccessibility();
        }
    }

    /// <summary>The trailing accessory: a page chevron, or the up-down glyph of a pop-up menu.</summary>
    public WinoSettingsAccessory Accessory
    {
        get => _accessoryKind;
        set
        {
            _accessoryKind = value;
            _accessory.Icon = value switch
            {
                WinoSettingsAccessory.Chevron => WinoIconGlyph.ChevronRight,
                WinoSettingsAccessory.UpDown => WinoIconGlyph.ArrowSort,
                _ => WinoIconGlyph.None,
            };
            UpdateTrailingVisibility();
        }
    }

    /// <summary>A control at the trailing edge in place of the value (a switch, a stepper, a time picker, a text field).</summary>
    public UIView? Trailing
    {
        get => _trailing;
        set
        {
            if (_trailing is not null)
            {
                _trailingBox.RemoveArrangedSubview(_trailing);
                _trailing.RemoveFromSuperview();
            }
            _trailing = value;
            if (value is not null)
            {
                value.SetContentCompressionResistancePriority(751, UILayoutConstraintAxis.Horizontal);
                value.SetContentHuggingPriority(751, UILayoutConstraintAxis.Horizontal);
                _trailingBox.InsertArrangedSubview(value, 0);
            }
            UpdateTrailingVisibility();
        }
    }

    /// <summary>A control on its own line under the title, full width (segmented control, slider, day picker, swatches).</summary>
    public UIView? Detail
    {
        get => _detail;
        set
        {
            if (_detail is not null)
            {
                _body.RemoveArrangedSubview(_detail);
                _detail.RemoveFromSuperview();
            }
            _detail = value;
            if (value is not null)
            {
                value.TranslatesAutoresizingMaskIntoConstraints = false;
                _body.AddArrangedSubview(value);
            }
        }
    }

    /// <summary>Accent text, for a row that runs something now (Reset, Sign out, Upgrade). Red when destructive.</summary>
    public bool IsAction
    {
        get => _isAction;
        set { _isAction = value; ApplyTitleColor(); }
    }

    /// <summary>The checkmark of a selected option row; the row reads as selected to VoiceOver.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            _isChecked = value;
            _check.Tint = WinoSettingsStyle.Accent;
            UpdateTrailingVisibility();
            UpdateAccessibility();
        }
    }

    /// <summary>A bold title, for the main switch of a page.</summary>
    public bool IsEmphasized
    {
        get => _title.Font == WinoSettingsStyle.NavTitle;
        set => _title.Font = value ? WinoSettingsStyle.NavTitle : WinoSettingsStyle.Body;
    }

    public bool IsDestructive
    {
        get => _isDestructive;
        set { _isDestructive = value; ApplyTitleColor(); }
    }

    /// <summary>Whether a tap runs <see cref="Activated"/>; a page row, an action row or a tile row.</summary>
    public bool Activates
    {
        get => _activates;
        set { _activates = value; UpdateAccessibility(); }
    }

    /// <summary>
    /// The row's tap target, a control that covers the whole row (a pop-up menu button). Its labels stop taking touches,
    /// so a tap anywhere in the row reaches the control.
    /// </summary>
    public void SetHitTarget(UIControl control)
    {
        _hitTarget?.RemoveFromSuperview();
        _hitTarget = control;
        control.TranslatesAutoresizingMaskIntoConstraints = false;
        InsertSubview(control, 0);
        WinoLayout.Fill(control, this);
        _body.UserInteractionEnabled = false;
        UpdateAccessibility();
    }

    public bool ShowsTopSeparator
    {
        get => !_separator.Hidden;
        set => _separator.Hidden = !value;
    }

    /// <summary>A disabled row is drawn at 45% and takes no taps.</summary>
    public bool IsRowEnabled
    {
        get => _rowEnabled;
        set
        {
            _rowEnabled = value;
            Alpha = value ? 1 : (nfloat)WinoSettingsStyle.DisabledAlpha;
            _body.UserInteractionEnabled = value && _hitTarget is null;
            if (_hitTarget is not null) _hitTarget.Enabled = value;
            UpdateAccessibility();
        }
    }

    public event EventHandler? Activated;

    /// <summary>Hides the trailing area when nothing is in it.</summary>
    private void UpdateTrailingVisibility()
    {
        _value.Hidden = string.IsNullOrEmpty(_value.Text);
        _accessory.Hidden = _accessoryKind == WinoSettingsAccessory.None;
        _check.Hidden = !_isChecked;
        _trailingBox.Hidden = _trailing is null && _value.Hidden && _accessory.Hidden && _check.Hidden;
        UpdateLineVisibility();
    }

    /// <summary>The title line leaves the layout when it holds nothing, so a detail-only row takes no extra height.</summary>
    private void UpdateLineVisibility()
        => _line.Hidden = _title.Hidden && _subtitle.Hidden && _leading is null && _trailingBox.Hidden;

    private void ApplyTitleColor()
    {
        _title.TextColor = _titleChip is { Hidden: false } && _titleChipText is { } chipText ? chipText
            : _isDestructive ? WinoSettingsStyle.Red : _isAction ? WinoSettingsStyle.Accent : WinoSettingsStyle.Label;
    }

    /// <summary>
    /// Draws the title on a colored chip (Windows folder list colors: a pastel background and its text color); a null
    /// <paramref name="fill"/> removes it.
    /// </summary>
    public void SetTitleChip(UIColor? fill, UIColor? text)
    {
        if (fill is null)
        {
            if (_titleChip is not null) _titleChip.Hidden = true;
            _titleChipText = null;
            ApplyTitleColor();
            return;
        }

        if (_titleChip is null)
        {
            _titleChip = new WinoSurfaceView { CornerRadius = 4, TranslatesAutoresizingMaskIntoConstraints = false, UserInteractionEnabled = false };
            InsertSubview(_titleChip, 0);
            NSLayoutConstraint.ActivateConstraints(
            [
                _titleChip.LeadingAnchor.ConstraintEqualTo(_title.LeadingAnchor, -5),
                _titleChip.TrailingAnchor.ConstraintEqualTo(_title.TrailingAnchor, 5),
                _titleChip.TopAnchor.ConstraintEqualTo(_title.TopAnchor, -2),
                _titleChip.BottomAnchor.ConstraintEqualTo(_title.BottomAnchor, 2),
            ]);
        }

        _titleChip.Fill = fill;
        _titleChip.Hidden = false;
        _titleChipText = text;
        ApplyTitleColor();
    }

    private void UpdateAccessibility()
    {
        if (_trailing is WinoLabeledSwitch or UISwitch)
        {
            IsAccessibilityElement = false;
            return;
        }
        if (_hitTarget is not null)
        {
            _hitTarget.AccessibilityLabel = Title;
            _hitTarget.AccessibilityValue = Value;
            _hitTarget.IsAccessibilityElement = true;
            IsAccessibilityElement = false;
            return;
        }
        if (_activates)
        {
            IsAccessibilityElement = true;
            AccessibilityLabel = Title;
            AccessibilityValue = Value;
            AccessibilityTraits = _rowEnabled ? UIAccessibilityTrait.Button : UIAccessibilityTrait.Button | UIAccessibilityTrait.NotEnabled;
            return;
        }
        IsAccessibilityElement = false;
    }

    private bool CanActivate => _activates && _rowEnabled && _hitTarget is null;

    public override void TouchesBegan(NSSet touches, UIEvent? evt)
    {
        base.TouchesBegan(touches, evt);
        if (CanActivate) BackgroundColor = WinoSettingsStyle.SelectedFill;
    }

    public override void TouchesMoved(NSSet touches, UIEvent? evt)
    {
        base.TouchesMoved(touches, evt);
        if (!CanActivate || touches.AnyObject is not UITouch touch) return;
        BackgroundColor = Bounds.Contains(touch.LocationInView(this)) ? WinoSettingsStyle.SelectedFill : UIColor.Clear;
    }

    public override void TouchesEnded(NSSet touches, UIEvent? evt)
    {
        base.TouchesEnded(touches, evt);
        BackgroundColor = UIColor.Clear;
        if (!CanActivate || touches.AnyObject is not UITouch touch) return;
        if (Bounds.Contains(touch.LocationInView(this))) Activated?.Invoke(this, EventArgs.Empty);
    }

    public override void TouchesCancelled(NSSet touches, UIEvent? evt)
    {
        base.TouchesCancelled(touches, evt);
        BackgroundColor = UIColor.Clear;
    }

    public override bool AccessibilityActivate()
    {
        if (!CanActivate) return false;
        Activated?.Invoke(this, EventArgs.Empty);
        return true;
    }
}

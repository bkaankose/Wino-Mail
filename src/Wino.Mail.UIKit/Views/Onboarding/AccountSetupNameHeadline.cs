using CoreAnimation;
using CoreGraphics;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Onboarding;

/// <summary>
/// The review step's headline (Windows AccountNameTitle, Mac AccountSetupNameHeadline): the account name as a centred,
/// borderless title field over an underline that is dashed at rest, accent while typing and red while the name is refused,
/// with the account colour button beside it and one caption line, or the name error, under it.
/// </summary>
internal sealed class AccountSetupNameHeadline : UIView
{
    private const double FieldMaxWidth = 420;

    private readonly UIView _row = new() { TranslatesAutoresizingMaskIntoConstraints = false };
    private readonly UnderlineView _underline = new();
    private readonly UILabel _caption;
    private bool _hasError;

    public AccountSetupNameHeadline(UITextField field, UIFont font, UIButton colorButton)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        Field = field;
        field.BorderStyle = UITextBorderStyle.None;
        field.Font = font;
        field.AdjustsFontForContentSizeCategory = true;
        field.TextAlignment = UITextAlignment.Center;
        field.ClearButtonMode = UITextFieldViewMode.Never;
        field.AutocapitalizationType = UITextAutocapitalizationType.Words;
        field.AccessibilityLabel = Translator.AccountSetup_AccountNameHeader;
        field.AccessibilityHint = Translator.AccountSetup_Review_NameDescription;
        field.EditingDidBegin += OnFocusChanged;
        field.EditingDidEnd += OnFocusChanged;

        _caption = WinoStyle.Label(Translator.AccountSetup_Review_NameDescription, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        _caption.TextAlignment = UITextAlignment.Center;
        Error = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.Critical, 0);
        Error.TextAlignment = UITextAlignment.Center;
        Error.Hidden = true;

        colorButton.TranslatesAutoresizingMaskIntoConstraints = false;
        _row.AddSubview(field);
        _row.AddSubview(_underline);
        _row.AddSubview(colorButton);
        var text = new UIStackView([_caption, Error]) { Axis = UILayoutConstraintAxis.Vertical, TranslatesAutoresizingMaskIntoConstraints = false };
        AddSubview(_row);
        AddSubview(text);

        // The field stays centred with an equal gap on both sides; the colour button sits in the trailing gap.
        var side = (nfloat)(WinoStyle.MinimumHitTarget + 4);
        var fitted = field.WidthAnchor.ConstraintEqualTo(_row.WidthAnchor, 1, -2 * side);
        fitted.Priority = 750;
        NSLayoutConstraint.ActivateConstraints(
        [
            _row.TopAnchor.ConstraintEqualTo(TopAnchor),
            _row.LeadingAnchor.ConstraintEqualTo(LeadingAnchor),
            _row.TrailingAnchor.ConstraintEqualTo(TrailingAnchor),
            field.TopAnchor.ConstraintEqualTo(_row.TopAnchor),
            field.CenterXAnchor.ConstraintEqualTo(_row.CenterXAnchor),
            field.WidthAnchor.ConstraintLessThanOrEqualTo((nfloat)FieldMaxWidth),
            field.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget),
            fitted,
            _underline.TopAnchor.ConstraintEqualTo(field.BottomAnchor),
            _underline.LeadingAnchor.ConstraintEqualTo(field.LeadingAnchor),
            _underline.TrailingAnchor.ConstraintEqualTo(field.TrailingAnchor),
            _underline.HeightAnchor.ConstraintEqualTo(2),
            _underline.BottomAnchor.ConstraintEqualTo(_row.BottomAnchor),
            colorButton.LeadingAnchor.ConstraintEqualTo(field.TrailingAnchor, 4),
            colorButton.CenterYAnchor.ConstraintEqualTo(field.CenterYAnchor),
            colorButton.WidthAnchor.ConstraintEqualTo((nfloat)WinoStyle.MinimumHitTarget),
            colorButton.HeightAnchor.ConstraintEqualTo((nfloat)WinoStyle.MinimumHitTarget),
            text.TopAnchor.ConstraintEqualTo(_row.BottomAnchor, 6),
            text.LeadingAnchor.ConstraintEqualTo(LeadingAnchor),
            text.TrailingAnchor.ConstraintEqualTo(TrailingAnchor),
            text.BottomAnchor.ConstraintEqualTo(BottomAnchor)
        ]);
        Render();
    }

    public UITextField Field { get; }

    public UILabel Error { get; }

    public bool HasError
    {
        get => _hasError;
        set
        {
            if (_hasError == value) return;
            _hasError = value;
            Render();
        }
    }

    public bool IsShaking => _row.Layer.AnimationForKey("shake") is not null;

    /// <summary>One horizontal shake of the field and its colour button (Windows: 420 ms, -12 to 0 pt).</summary>
    public void Shake()
    {
        if (UIAccessibility.IsReduceMotionEnabled) return;
        double[] offsets = [0, -12, 12, -9, 9, -5, 5, 0];
        var shake = CAKeyFrameAnimation.FromKeyPath("transform.translation.x");
        shake.Values = offsets.Select(offset => (NSObject)NSNumber.FromDouble(offset)).ToArray();
        shake.KeyTimes = offsets.Select((_, index) => NSNumber.FromDouble(index / (double)(offsets.Length - 1))).ToArray();
        shake.Duration = 0.42;
        shake.Additive = true;
        _row.Layer.AddAnimation(shake, "shake");
    }

    private void OnFocusChanged(object? sender, EventArgs e) => Render();

    private void Render()
    {
        _caption.Hidden = _hasError;
        Error.Hidden = !_hasError;
        _underline.State = _hasError ? UnderlineState.Error : Field.IsFirstResponder ? UnderlineState.Focused : UnderlineState.Rest;
        Field.AttributedPlaceholder = new NSAttributedString(Translator.AccountSetup_Review_NamePlaceholder, new UIStringAttributes
        {
            ForegroundColor = _hasError ? WinoStyle.Critical : UIColor.PlaceholderText
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Field.EditingDidBegin -= OnFocusChanged;
            Field.EditingDidEnd -= OnFocusChanged;
        }
        base.Dispose(disposing);
    }

    private enum UnderlineState { Rest, Focused, Error }

    private sealed class UnderlineView : UIView
    {
        private UnderlineState _state;

        public UnderlineView()
        {
            TranslatesAutoresizingMaskIntoConstraints = false;
            BackgroundColor = UIColor.Clear;
            ContentMode = UIViewContentMode.Redraw;
            IsAccessibilityElement = false;
        }

        public UnderlineState State
        {
            get => _state;
            set
            {
                if (_state == value) return;
                _state = value;
                SetNeedsDisplay();
            }
        }

        public override void Draw(CGRect rect)
        {
            var color = _state switch
            {
                UnderlineState.Error => WinoStyle.Critical,
                UnderlineState.Focused => WinoStyle.Accent,
                _ => WinoStyle.TertiaryText
            };
            color.SetStroke();
            var path = new UIBezierPath { LineWidth = Bounds.Height };
            var y = Bounds.Height / 2;
            path.MoveTo(new CGPoint(0, y));
            path.AddLineTo(new CGPoint(Bounds.Width, y));
            if (_state == UnderlineState.Rest) path.SetLineDash([2, 2], 0);
            path.Stroke();
        }
    }
}

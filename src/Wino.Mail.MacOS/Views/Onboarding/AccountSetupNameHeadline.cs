using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using Wino.Core.Domain;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Onboarding;

/// <summary>
/// The review step's headline (Windows AccountNameTitle): the account name as a centred, borderless title field over an
/// underline that is dashed at rest, accent while typing and red while the name is refused, with the account colour
/// button beside it and one caption line, or the name error, under it.
/// </summary>
internal sealed class AccountSetupNameHeadline : NSView
{
    private const double FieldMaxWidth = 420;
    private const double SideWidth = 28;

    private readonly NSView _row = new() { TranslatesAutoresizingMaskIntoConstraints = false };
    private readonly UnderlineView _underline = new();
    private readonly NSTextField _caption;
    private bool _hasError;

    public AccountSetupNameHeadline(NSView colorButton)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        Field = new HeadlineField { FocusChanged = Render };
        Field.Font = NSFont.SystemFontOfSize(22, NSFontWeight.Semibold);
        Field.Alignment = NSTextAlignment.Center;
        Field.AccessibilityLabel = Translator.AccountSetup_AccountNameHeader;
        Field.AccessibilityHelp = Translator.AccountSetup_Review_NameDescription;

        _caption = WinoStyle.Label(Translator.AccountSetup_Review_NameDescription, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        _caption.Alignment = NSTextAlignment.Center;
        Error = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.Critical, 0);
        Error.Alignment = NSTextAlignment.Center;
        Error.Hidden = true;

        colorButton.TranslatesAutoresizingMaskIntoConstraints = false;
        _row.WantsLayer = true;
        _row.AddSubview(Field);
        _row.AddSubview(_underline);
        _row.AddSubview(colorButton);
        AddSubview(_row);
        AddSubview(_caption);
        AddSubview(Error);

        // The field stays centred with an equal gap on both sides; the colour button sits in the trailing gap.
        var fitted = Field.WidthAnchor.ConstraintEqualTo(_row.WidthAnchor, 1, (nfloat)(-2 * (SideWidth + 8)));
        fitted.Priority = 750;
        NSLayoutConstraint.ActivateConstraints(
        [
            _row.TopAnchor.ConstraintEqualTo(TopAnchor),
            _row.LeadingAnchor.ConstraintEqualTo(LeadingAnchor),
            _row.TrailingAnchor.ConstraintEqualTo(TrailingAnchor),
            Field.TopAnchor.ConstraintEqualTo(_row.TopAnchor),
            Field.CenterXAnchor.ConstraintEqualTo(_row.CenterXAnchor),
            Field.WidthAnchor.ConstraintLessThanOrEqualTo((nfloat)FieldMaxWidth),
            fitted,
            _underline.TopAnchor.ConstraintEqualTo(Field.BottomAnchor, 2),
            _underline.LeadingAnchor.ConstraintEqualTo(Field.LeadingAnchor),
            _underline.TrailingAnchor.ConstraintEqualTo(Field.TrailingAnchor),
            _underline.HeightAnchor.ConstraintEqualTo(2),
            _underline.BottomAnchor.ConstraintEqualTo(_row.BottomAnchor),
            colorButton.LeadingAnchor.ConstraintEqualTo(Field.TrailingAnchor, 8),
            colorButton.CenterYAnchor.ConstraintEqualTo(Field.CenterYAnchor),
            colorButton.WidthAnchor.ConstraintEqualTo((nfloat)SideWidth),
            colorButton.HeightAnchor.ConstraintEqualTo((nfloat)SideWidth),
            _caption.TopAnchor.ConstraintEqualTo(_row.BottomAnchor, 6),
            _caption.LeadingAnchor.ConstraintEqualTo(LeadingAnchor),
            _caption.TrailingAnchor.ConstraintEqualTo(TrailingAnchor),
            _caption.BottomAnchor.ConstraintLessThanOrEqualTo(BottomAnchor),
            Error.TopAnchor.ConstraintEqualTo(_row.BottomAnchor, 6),
            Error.LeadingAnchor.ConstraintEqualTo(LeadingAnchor),
            Error.TrailingAnchor.ConstraintEqualTo(TrailingAnchor),
            Error.BottomAnchor.ConstraintLessThanOrEqualTo(BottomAnchor)
        ]);
        var captionBottom = _caption.BottomAnchor.ConstraintEqualTo(BottomAnchor);
        captionBottom.Priority = 250;
        captionBottom.Active = true;
        var errorBottom = Error.BottomAnchor.ConstraintEqualTo(BottomAnchor);
        errorBottom.Priority = 250;
        errorBottom.Active = true;
        Render();
    }

    public NSTextField Field { get; }

    public NSTextField Error { get; }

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

    public bool IsShaking => _row.Layer?.AnimationForKey("shake") is not null;

    public void SetWrapWidth(double width)
    {
        _caption.PreferredMaxLayoutWidth = (nfloat)width;
        Error.PreferredMaxLayoutWidth = (nfloat)width;
    }

    /// <summary>One horizontal shake of the field and its colour button (Windows: 420 ms, -12 to 0 px).</summary>
    public void Shake()
    {
        if (NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion || _row.Layer is not { } layer) return;
        double[] offsets = [0, -12, 12, -9, 9, -5, 5, 0];
        var shake = CAKeyFrameAnimation.FromKeyPath("transform.translation.x");
        shake.Values = offsets.Select(offset => (NSObject)NSNumber.FromDouble(offset)).ToArray();
        shake.KeyTimes = offsets.Select((_, index) => NSNumber.FromDouble(index / (double)(offsets.Length - 1))).ToArray();
        shake.Duration = 0.42;
        shake.Additive = true;
        layer.AddAnimation(shake, "shake");
    }

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        Render();
    }

    private void Render()
    {
        _caption.Hidden = _hasError;
        Error.Hidden = !_hasError;
        _underline.State = _hasError ? UnderlineState.Error : Field.CurrentEditor is not null ? UnderlineState.Focused : UnderlineState.Rest;
        var paragraph = new NSMutableParagraphStyle { Alignment = NSTextAlignment.Center };
        Field.PlaceholderAttributedString = new NSAttributedString(Translator.AccountSetup_Review_NamePlaceholder, new NSStringAttributes
        {
            Font = Field.Font,
            ForegroundColor = _hasError ? WinoStyle.Critical : NSColor.PlaceholderText,
            ParagraphStyle = paragraph
        });
    }

    private enum UnderlineState { Rest, Focused, Error }

    private sealed class UnderlineView : NSView
    {
        private UnderlineState _state;

        public UnderlineView() => TranslatesAutoresizingMaskIntoConstraints = false;

        public UnderlineState State
        {
            get => _state;
            set
            {
                if (_state == value) return;
                _state = value;
                NeedsDisplay = true;
            }
        }

        public override void DrawRect(CGRect dirtyRect)
        {
            var color = _state switch
            {
                UnderlineState.Error => WinoStyle.Critical,
                UnderlineState.Focused => WinoStyle.Accent,
                _ => WinoStyle.TertiaryText
            };
            color.SetStroke();
            var path = new NSBezierPath { LineWidth = Bounds.Height };
            var y = Bounds.Height / 2;
            path.MoveTo(new CGPoint(0, y));
            path.LineTo(new CGPoint(Bounds.Width, y));
            if (_state == UnderlineState.Rest) path.SetLineDash([2, 2], 0);
            path.Stroke();
        }
    }

    /// <summary>A borderless title field that reports when typing starts and ends, so the underline can follow focus.</summary>
    [Register(nameof(HeadlineField))]
    private sealed class HeadlineField : NSTextField
    {
        public HeadlineField()
        {
            TranslatesAutoresizingMaskIntoConstraints = false;
            Bezeled = false;
            Bordered = false;
            DrawsBackground = false;
            FocusRingType = NSFocusRingType.None;
            UsesSingleLineMode = true;
            LineBreakMode = NSLineBreakMode.TruncatingTail;
            Cell.Scrollable = true;
        }

        public HeadlineField(NativeHandle handle) : base(handle) { }

        public Action? FocusChanged { get; set; }

        public override bool BecomeFirstResponder()
        {
            var became = base.BecomeFirstResponder();
            if (became) NSApplication.SharedApplication.BeginInvokeOnMainThread(() => FocusChanged?.Invoke());
            return became;
        }

        public override void DidEndEditing(NSNotification notification)
        {
            base.DidEndEditing(notification);
            FocusChanged?.Invoke();
        }
    }
}

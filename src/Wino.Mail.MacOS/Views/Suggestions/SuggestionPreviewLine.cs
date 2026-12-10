using System.ComponentModel;
using System.Globalization;
using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Suggestions;

/// <summary>
/// The quiet line of the Preview style under an input (Windows SuggestionPreviewLine): a sparkle, the filled values
/// joined with " · " and a chevron, then a cross that takes the details back. Clicking the line opens the review
/// popover. It decides nothing, never takes focus by itself and carries no live region; <see cref="SuggestionPresenter"/>
/// announces changes once. Its height is kept while <see cref="ReserveSpace"/> is set, so it never moves the controls
/// around it.
/// </summary>
internal sealed class SuggestionPreviewLine : NSView
{
    public const double LineHeight = 28;

    private static readonly NSColor ProposedText = WinoStyle.SecondaryText;

    private readonly SmartSuggestionSource _source;
    private readonly LineButton _line = new();
    private readonly NSTextField _text = WinoStyle.Label(string.Empty, WinoStyle.Caption);
    private readonly NSButton _remove;
    private readonly NSStackView _content;
    private readonly NSLayoutConstraint _height;
    private bool _reserveSpace;
    private bool _isShown;

    public SuggestionPreviewLine(SmartSuggestionSource source)
    {
        _source = source;
        TranslatesAutoresizingMaskIntoConstraints = false;

        var sparkle = WinoStyle.SymbolView("sparkles", null, 12, WinoStyle.SecondaryText);
        var chevron = WinoStyle.SymbolView("chevron.down", null, 9, WinoStyle.SecondaryText);
        // The text keeps its width unless the line runs out of room; then it truncates with an ellipsis.
        _text.SetContentCompressionResistancePriority(740, NSLayoutConstraintOrientation.Horizontal);
        _text.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);

        var lineRow = WinoLayout.HStack(6, sparkle, _text, chevron);
        lineRow.EdgeInsets = new NSEdgeInsets(0, 4, 0, 4);
        WinoLayout.Fill(lineRow, _line);
        _line.Activated += (_, _) => _source.OpenReviewFromLineCommand.Execute(null);

        _remove = new NSButton
        {
            Bordered = false,
            Title = string.Empty,
            Image = WinoStyle.Symbol("xmark", Translator.SmartSuggestion_RemoveDetails, 9, NSFontWeight.Semibold),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ContentTintColor = WinoStyle.SecondaryText,
            ToolTip = Translator.SmartSuggestion_RemoveDetailsTooltip,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(_remove, Translator.SmartSuggestion_RemoveDetails);
        WinoLayout.Size(_remove, 22, 22);
        _remove.Activated += (_, _) => _source.DismissCommand.Execute(null);

        _content = WinoLayout.HStack(2, _line, _remove);
        _content.Alignment = NSLayoutAttribute.CenterY;
        AddSubview(_content);
        NSLayoutConstraint.ActivateConstraints(
        [
            _content.LeadingAnchor.ConstraintEqualTo(LeadingAnchor),
            _content.TrailingAnchor.ConstraintLessThanOrEqualTo(TrailingAnchor),
            _content.CenterYAnchor.ConstraintEqualTo(CenterYAnchor),
            _line.HeightAnchor.ConstraintEqualTo(24)
        ]);

        _height = HeightAnchor.ConstraintEqualTo(0);
        _height.Active = true;

        _source.PropertyChanged += SourcePropertyChanged;
        Update(animate: false);
    }

    /// <summary>Keeps the line's height while the input is in use, so the line appearing or going moves nothing.</summary>
    public bool ReserveSpace
    {
        get => _reserveSpace;
        set
        {
            if (_reserveSpace == value) return;
            _reserveSpace = value;
            UpdateHeight();
        }
    }

    /// <summary>The line's clickable part; the review popover points at it when the input is not a better anchor.</summary>
    public NSView LineView => _line;

    private void SourcePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SmartSuggestionSource.IsLineVisible) or nameof(SmartSuggestionSource.LineText)
            or nameof(SmartSuggestionSource.State) or nameof(SmartSuggestionSource.IsActive))
        {
            Update(animate: true);
        }
    }

    private void Update(bool animate)
    {
        var visible = _source.IsLineVisible && _source.LineText.Length > 0;
        if (!visible)
        {
            _isShown = false;
            _content.Hidden = true;
            _content.AlphaValue = 0;
            _line.ToolTip = null;
            UpdateHeight();
            return;
        }

        // The text is replaced in place, so the line never blanks between two results.
        _text.StringValue = _source.LineText;
        _text.TextColor = _source.IsApplied ? WinoStyle.PrimaryText : ProposedText;
        _line.ToolTip = string.Format(CultureInfo.CurrentCulture, Translator.SmartSuggestion_LineTooltipFormat_MacOS, _source.LineText);
        WinoAccessibility.Label(_line, _source.LineAutomationName);

        if (_isShown) return;

        _isShown = true;
        _content.Hidden = false;
        UpdateHeight();

        if (animate && !NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion)
        {
            _content.AlphaValue = 0;
            NSAnimationContext.RunAnimation(context =>
            {
                context.Duration = 0.12;
                ((NSView)_content.Animator).AlphaValue = 1;
            }, null);
        }
        else
        {
            _content.AlphaValue = 1;
        }
    }

    private void UpdateHeight()
    {
        var height = _isShown || (_reserveSpace && _source.IsActive) ? LineHeight : 0;
        if (_height.Constant != height) _height.Constant = (nfloat)height;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _source.PropertyChanged -= SourcePropertyChanged;
        base.Dispose(disposing);
    }

    /// <summary>A borderless button whose labels do not take the click; it reads as one control to VoiceOver.</summary>
    private sealed class LineButton : NSButton
    {
        private NSTrackingArea? _tracking;
        private bool _hovered;

        public LineButton()
        {
            Bordered = false;
            Title = string.Empty;
            TranslatesAutoresizingMaskIntoConstraints = false;
            WantsLayer = true;
            Layer!.CornerRadius = 5;
        }

        // The button's own (empty) title must not size it; its labels do.
        public override CGSize IntrinsicContentSize => new(NoIntrinsicMetric, NoIntrinsicMetric);

        public override NSView HitTest(CGPoint aPoint)
            => Superview is { } parent && Frame.Contains(aPoint) ? this : base.HitTest(aPoint);

        public override void UpdateTrackingAreas()
        {
            base.UpdateTrackingAreas();
            if (_tracking is not null) return;
            _tracking = new NSTrackingArea(CGRect.Empty, NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.ActiveInKeyWindow | NSTrackingAreaOptions.InVisibleRect, this, null);
            AddTrackingArea(_tracking);
        }

        public override void MouseEntered(NSEvent theEvent) => SetHovered(true);

        public override void MouseExited(NSEvent theEvent) => SetHovered(false);

        private void SetHovered(bool hovered)
        {
            if (_hovered == hovered) return;
            _hovered = hovered;
            Layer!.BackgroundColor = hovered ? NSColor.QuaternaryLabel.CGColor : null;
        }

        public override void ViewDidChangeEffectiveAppearance()
        {
            base.ViewDidChangeEffectiveAppearance();
            if (_hovered) Layer!.BackgroundColor = NSColor.QuaternaryLabel.CGColor;
        }
    }
}

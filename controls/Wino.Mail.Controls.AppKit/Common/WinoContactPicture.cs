using AppKit;
using CoreGraphics;
using Wino.Presentation.AppKit;
using Wino.Mail.Controls.Core;

namespace Wino.Mail.Controls.AppKit.Common;

/// <summary>
/// Circular avatar: a picture when one is set, otherwise initials on a colour from the
/// Wino avatar palette keyed by the address. Sizes used by the design: 40 reader, 32 row, 26 thread child.
/// Set <see cref="IsSquare"/> for account icons (rounded square).
/// </summary>
public sealed class WinoContactPicture : WinoSurfaceView
{
    private readonly NSTextField _initials;
    private readonly NSImageView _image;
    private readonly NSLayoutConstraint _width;
    private readonly NSLayoutConstraint _height;
    private readonly NSLayoutConstraint _initialsLeading;
    private readonly NSLayoutConstraint _initialsTrailing;
    private double _size;
    private bool _isSquare;
    private NSColor? _identityFill;

    public WinoContactPicture(double size = 32)
    {
        _initials = WinoStyle.Label(string.Empty, WinoStyle.BodyStrong, NSColor.White);
        _initials.Alignment = NSTextAlignment.Center;
        _image = new NSImageView { ImageScaling = NSImageScale.ProportionallyUpOrDown, TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        AddSubview(_initials);
        WinoLayout.Fill(_image, this);
        NSLayoutConstraint.ActivateConstraints(
        [
            _initials.CenterXAnchor.ConstraintEqualTo(CenterXAnchor),
            _initials.CenterYAnchor.ConstraintEqualTo(CenterYAnchor),
            _initialsLeading = _initials.LeadingAnchor.ConstraintGreaterThanOrEqualTo(LeadingAnchor, 2),
            _initialsTrailing = _initials.TrailingAnchor.ConstraintLessThanOrEqualTo(TrailingAnchor, -2)
        ]);
        _width = WidthAnchor.ConstraintEqualTo((nfloat)size);
        _height = HeightAnchor.ConstraintEqualTo((nfloat)size);
        _width.Active = _height.Active = true;
        SetContentHuggingPriorityForOrientation(1000, NSLayoutConstraintOrientation.Horizontal);
        SetContentCompressionResistancePriority(1000, NSLayoutConstraintOrientation.Horizontal);
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.ImageRole;
        Size = size;
    }

    public double Size
    {
        get => _size;
        set
        {
            if (_size == value) return;
            _size = value;
            _width.Constant = _height.Constant = (nfloat)value;
            // Below 24pt (single-line mail rows) two initials need a smaller font and the label's full width, or they truncate.
            bool small = value < 24;
            _initials.Font = NSFont.SystemFontOfSize((nfloat)Math.Max(small ? 8 : 9, Math.Round(value * 0.38)), NSFontWeight.Semibold);
            _initialsLeading.Constant = small ? 0 : 2;
            _initialsTrailing.Constant = small ? 0 : -2;
            UpdateShape();
        }
    }

    public bool IsSquare
    {
        get => _isSquare;
        set { _isSquare = value; UpdateShape(); }
    }

    /// <summary>Shows initials derived from <paramref name="displayName"/> on a colour derived from <paramref name="colorKey"/>.</summary>
    public void SetIdentity(string? displayName, string? colorKey, NSColor? colorOverride = null)
    {
        _initials.StringValue = Initials(displayName ?? colorKey);
        _identityFill = colorOverride ?? WinoStyle.Hex(ContactPictureAppearance.PaletteColor(colorKey ?? displayName));
        AccessibilityLabel = displayName ?? colorKey;
        if (_image.Image is null) _initials.Hidden = false;
        UpdateFill();
    }

    public NSImage? Image
    {
        get => _image.Image;
        set
        {
            _image.Image = value;
            _image.Hidden = value is null;
            _initials.Hidden = value is not null;
            UpdateFill();
        }
    }

    // A resolved picture (Gravatar, favicon, contact photo) may be transparent, so the palette fill only backs initials.
    private void UpdateFill() => Fill = _image.Image is null ? _identityFill : null;

    /// <summary>The shared initials rule (<see cref="ContactPictureAppearance.Initials"/>).</summary>
    public static string Initials(string? name) => ContactPictureAppearance.Initials(name);

    private void UpdateShape() => CornerRadius = _isSquare ? Math.Round(_size * 0.24) : _size / 2;

    public override CGSize IntrinsicContentSize => new((nfloat)_size, (nfloat)_size);
}

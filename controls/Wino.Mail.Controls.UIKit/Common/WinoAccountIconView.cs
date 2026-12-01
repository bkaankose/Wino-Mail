using CoreGraphics;
using UIKit;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.AccountIcon;
using Wino.Presentation.Controls;
using Wino.Presentation.UIKit;

namespace Wino.Mail.Controls.UIKit.Common;

/// <summary>
/// The UIKit twin of the AppKit <c>WinoAccountIconView</c> (Windows WinoAccountIcon): the account's profile picture in
/// a circle when one is stored, otherwise its provider glyph (multi-colour Microsoft or Google, or the mono twin tinted
/// with the account colour). Shell rows use 28pt.
/// </summary>
public sealed class WinoAccountIconView : UIView
{
    /// <summary>Provider glyphs draw inside the em box; this inset matches a picture's drawn size (Windows uses 0.8).</summary>
    private const double GlyphInkScale = 0.8;

    /// <summary>The glyph of a filled circle (without a picture) takes about 60 percent of the diameter.</summary>
    private const double FilledGlyphScale = 0.6;

    private readonly UIImageView _picture;
    private readonly WinoIconView _glyph;
    private readonly NSLayoutConstraint _width, _height;
    private IAccountIconInfo? _account;
    private string? _loadedPath;
    private double _size;
    private bool _isProfilePictureEnabled = true;
    private bool _fillsWithAccountColor;

    public WinoAccountIconView(double size = 28)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        _picture = new UIImageView { ContentMode = UIViewContentMode.ScaleAspectFill, ClipsToBounds = true, Hidden = true };
        _glyph = new WinoIconView();
        WinoLayout.Fill(_picture, this);
        AddSubview(_glyph);
        NSLayoutConstraint.ActivateConstraints(
        [
            _glyph.CenterXAnchor.ConstraintEqualTo(CenterXAnchor),
            _glyph.CenterYAnchor.ConstraintEqualTo(CenterYAnchor),
            _glyph.WidthAnchor.ConstraintEqualTo(WidthAnchor),
            _glyph.HeightAnchor.ConstraintEqualTo(HeightAnchor)
        ]);
        _width = WidthAnchor.ConstraintEqualTo((nfloat)size);
        _height = HeightAnchor.ConstraintEqualTo((nfloat)size);
        _width.Active = _height.Active = true;
        SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);
        SetContentCompressionResistancePriority(1000, UILayoutConstraintAxis.Horizontal);
        IsAccessibilityElement = false;
        Size = size;
    }

    public double Size
    {
        get => _size;
        set
        {
            _size = value;
            _width.Constant = _height.Constant = (nfloat)value;
            _glyph.PointSize = value * (_fillsWithAccountColor && _picture.Hidden ? FilledGlyphScale : GlyphInkScale);
            _picture.Layer.CornerRadius = (nfloat)(value / 2);
            Layer.CornerRadius = (nfloat)(value / 2);
            InvalidateIntrinsicContentSize();
        }
    }

    /// <summary>When false the provider glyph is shown even if a picture exists (Windows "show profile pictures" off).</summary>
    public bool IsProfilePictureEnabled
    {
        get => _isProfilePictureEnabled;
        set { _isProfilePictureEnabled = value; Update(); }
    }

    /// <summary>
    /// Without a picture the circle is filled with the account colour (the accent when it has none) and the glyph is white,
    /// as the bar's account button draws it. Off by default, so the drawer and Settings keep the tinted glyph.
    /// </summary>
    public bool FillsWithAccountColor
    {
        get => _fillsWithAccountColor;
        set { _fillsWithAccountColor = value; Update(); }
    }

    public IAccountIconInfo? Account
    {
        get => _account;
        set { _account = value; Update(); }
    }

    private void Update()
    {
        var account = _account;
        var tint = WinoStyle.FromHexString(account?.AccountColorHex);
        _glyph.Glyph = account is null ? string.Empty
            : string.IsNullOrEmpty(account.ProviderGlyph) ? WinoIcons.Glyph(ProviderGlyph(account.Provider, tint is not null))
            : account.ProviderGlyph;
        _glyph.Tint = tint;

        var path = _isProfilePictureEnabled ? account?.ProfilePicturePath : null;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _loadedPath = null;
            _picture.Image = null;
            _picture.Hidden = true;
            _glyph.Hidden = false;
            ApplyFill(account, tint);
            return;
        }

        if (_loadedPath != path)
        {
            _loadedPath = path;
            _picture.Image = UIImage.FromFile(path);
        }
        _picture.Hidden = _picture.Image is null;
        _glyph.Hidden = !_picture.Hidden;
        ApplyFill(account, tint);
    }

    private void ApplyFill(IAccountIconInfo? account, UIColor? tint)
    {
        bool filled = _fillsWithAccountColor && _picture.Hidden && account is not null;
        BackgroundColor = filled ? (tint ?? WinoStyle.Accent) : UIColor.Clear;
        if (filled) _glyph.Tint = UIColor.White;
        _glyph.PointSize = _size * (filled ? FilledGlyphScale : GlyphInkScale);
    }

    /// <summary>Same mapping as Windows AccountIconGlyphs (shared <see cref="WinoAccountIconGlyphs"/>).</summary>
    public static WinoIconGlyph ProviderGlyph(AccountIconProvider provider, bool isTinted) => WinoAccountIconGlyphs.ProviderGlyph(provider, isTinted);

    public override CGSize IntrinsicContentSize => new(_size, _size);
}

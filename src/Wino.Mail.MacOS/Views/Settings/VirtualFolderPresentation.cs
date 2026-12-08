using AppKit;
using Wino.Core.Domain.Enums;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>The icon chip of a virtual folder: its glyph on its background colour, both theme defaults when unset.</summary>
internal static class VirtualFolderPresentation
{
    public static (WinoSurfaceView Chip, WinoIconView Icon) Chip(WinoIconGlyph glyph, string? textColorHex, string? backgroundColorHex, double size = 32, double glyphSize = 16)
    {
        var icon = new WinoIconView(glyph, glyphSize, null) { Colorful = false };
        WinoLayout.Size(icon, glyphSize, glyphSize);
        var chip = new WinoSurfaceView { CornerRadius = 7, TranslatesAutoresizingMaskIntoConstraints = false };
        chip.AddSubview(icon);
        WinoLayout.Size(chip, size, size);
        NSLayoutConstraint.ActivateConstraints(
        [
            icon.CenterXAnchor.ConstraintEqualTo(chip.CenterXAnchor),
            icon.CenterYAnchor.ConstraintEqualTo(chip.CenterYAnchor)
        ]);
        Apply(chip, icon, glyph, textColorHex, backgroundColorHex);
        return (chip, icon);
    }

    public static void Apply(WinoSurfaceView chip, WinoIconView icon, WinoIconGlyph glyph, string? textColorHex, string? backgroundColorHex)
    {
        var background = WinoStyle.FromHexString(backgroundColorHex);
        chip.Fill = background ?? WinoStyle.Accent.ColorWithAlphaComponent(0.12f);
        icon.Icon = glyph;
        icon.Tint = WinoStyle.FromHexString(textColorHex) ?? (background is null ? WinoStyle.Accent : WinoStyle.PrimaryText);
    }
}

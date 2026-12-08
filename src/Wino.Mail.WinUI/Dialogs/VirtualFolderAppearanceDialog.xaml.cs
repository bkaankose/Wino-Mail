using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Helpers;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>A color of the icon and colors dialog; a null color is the theme default.</summary>
public sealed partial class VirtualFolderAppearanceSwatch
{
    public VirtualFolderAppearanceSwatch(string? colorHex, string accessibleName)
    {
        ColorHex = colorHex;
        AccessibleName = accessibleName;
    }

    public string? ColorHex { get; }

    public string AccessibleName { get; }

    public bool IsThemeDefault => ColorHex == null;

    public override string ToString() => AccessibleName;
}

/// <summary>An icon of the icon and colors dialog.</summary>
public sealed partial class VirtualFolderAppearanceIcon
{
    public VirtualFolderAppearanceIcon(AccountGroupIcon icon)
    {
        Icon = icon;
    }

    public AccountGroupIcon Icon { get; }

    public WinoIconGlyph Glyph => AccountGroupIcons.GetGlyph(Icon);

    public string DisplayName => AccountGroupIcons.GetDisplayName(Icon);

    public override string ToString() => DisplayName;
}

/// <summary>
/// The icon, text color and background color of a virtual folder. Each color has its own Reset, which stores no value so the
/// folder follows the theme again. "More…" opens a color picker inside the dialog, because a second dialog cannot open on top of this one.
/// </summary>
public sealed partial class VirtualFolderAppearanceDialog : ContentDialog
{
    private const double MinimumContrast = 4.5;

    private AccountGroupIcon _icon;
    private string? _textColorHex;
    private string? _backgroundColorHex;
    private bool _isUpdatingSelection;

    public VirtualFolderAppearanceDialog(VirtualFolderAppearance current, string? previewName)
    {
        _icon = AccountGroupIcons.Normalize(current.Icon);
        _textColorHex = NormalizeHex(current.TextColorHex);
        _backgroundColorHex = NormalizeHex(current.BackgroundColorHex);
        PreviewName = string.IsNullOrWhiteSpace(previewName) ? Translator.VirtualFolderEditor_FolderName : previewName.Trim();

        var palette = FolderColorOption.CreateAll();
        Icons = AccountGroupIcons.All.Select(icon => new VirtualFolderAppearanceIcon(icon)).ToList();
        TextSwatches = [new VirtualFolderAppearanceSwatch(null, Translator.VirtualFolderAppearance_ThemeDefault), .. palette.Select(option => new VirtualFolderAppearanceSwatch(option.TextColorHex, option.DisplayName))];
        BackgroundSwatches = [new VirtualFolderAppearanceSwatch(null, Translator.VirtualFolderAppearance_ThemeDefault), .. palette.Select(option => new VirtualFolderAppearanceSwatch(option.BackgroundColorHex, option.DisplayName))];

        InitializeComponent();

        _isUpdatingSelection = true;
        IconGrid.SelectedItem = Icons.FirstOrDefault(option => option.Icon == _icon);
        _isUpdatingSelection = false;

        Refresh();
    }

    internal string PreviewName { get; }

    internal List<VirtualFolderAppearanceIcon> Icons { get; }

    internal List<VirtualFolderAppearanceSwatch> TextSwatches { get; }

    internal List<VirtualFolderAppearanceSwatch> BackgroundSwatches { get; }

    internal string ResetTextColorName => Translator.VirtualFolderAppearance_ResetTextColor;

    internal string ResetBackgroundColorName => Translator.VirtualFolderAppearance_ResetBackgroundColor;

    internal string MoreTextColorsName => Translator.VirtualFolderAppearance_MoreTextColors;

    internal string MoreBackgroundColorsName => Translator.VirtualFolderAppearance_MoreBackgroundColors;

    /// <summary>The chosen appearance, or null when the dialog was cancelled.</summary>
    public VirtualFolderAppearance? Result { get; private set; }

    private static string? NormalizeHex(string? colorHex)
        => string.IsNullOrWhiteSpace(colorHex) ? null : colorHex.Trim().ToUpperInvariant();

    private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        => Result = new VirtualFolderAppearance(_icon, _textColorHex, _backgroundColorHex);

    private void IconSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingSelection || IconGrid.SelectedItem is not VirtualFolderAppearanceIcon icon)
            return;

        _icon = icon.Icon;
        Refresh();
    }

    private void TextColorSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingSelection || TextColorGrid.SelectedItem is not VirtualFolderAppearanceSwatch swatch)
            return;

        _textColorHex = NormalizeHex(swatch.ColorHex);
        Refresh();
    }

    private void BackgroundColorSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingSelection || BackgroundColorGrid.SelectedItem is not VirtualFolderAppearanceSwatch swatch)
            return;

        _backgroundColorHex = NormalizeHex(swatch.ColorHex);
        Refresh();
    }

    private void ResetTextColorClicked(object sender, RoutedEventArgs e)
    {
        _textColorHex = null;
        Refresh();
    }

    private void ResetBackgroundColorClicked(object sender, RoutedEventArgs e)
    {
        _backgroundColorHex = null;
        Refresh();
    }

    private void TextColorFlyoutOpening(object sender, object e)
        => TextColorPicker.Color = (_textColorHex ?? "#000000").ToColor();

    private void BackgroundColorFlyoutOpening(object sender, object e)
        => BackgroundColorPicker.Color = (_backgroundColorHex ?? "#FFFFFF").ToColor();

    private void ApplyTextColorClicked(object sender, RoutedEventArgs e)
    {
        _textColorHex = ToHex(TextColorPicker.Color);
        TextColorFlyout.Hide();
        Refresh();
    }

    private void ApplyBackgroundColorClicked(object sender, RoutedEventArgs e)
    {
        _backgroundColorHex = ToHex(BackgroundColorPicker.Color);
        BackgroundColorFlyout.Hide();
        Refresh();
    }

    private void Refresh()
    {
        _isUpdatingSelection = true;
        TextColorGrid.SelectedItem = TextSwatches.FirstOrDefault(swatch => string.Equals(swatch.ColorHex, _textColorHex, StringComparison.OrdinalIgnoreCase));
        BackgroundColorGrid.SelectedItem = BackgroundSwatches.FirstOrDefault(swatch => string.Equals(swatch.ColorHex, _backgroundColorHex, StringComparison.OrdinalIgnoreCase));
        _isUpdatingSelection = false;

        TextColorStatus.Text = _textColorHex == null
            ? Translator.VirtualFolderAppearance_TextDefaultStatus
            : string.Format(Translator.VirtualFolderAppearance_CustomStatus, _textColorHex);
        BackgroundColorStatus.Text = _backgroundColorHex == null
            ? Translator.VirtualFolderAppearance_BackgroundDefaultStatus
            : string.Format(Translator.VirtualFolderAppearance_CustomStatus, _backgroundColorHex);

        ResetTextColorButton.IsEnabled = _textColorHex != null;
        ResetBackgroundColorButton.IsEnabled = _backgroundColorHex != null;

        UpdatePreview(LightPreviewIcon, LightPreviewChip, LightPreviewText);
        UpdatePreview(DarkPreviewIcon, DarkPreviewChip, DarkPreviewText);

        var hasAnyColor = _textColorHex != null || _backgroundColorHex != null;
        ColorNote.Text = !hasAnyColor
            ? string.Empty
            : _backgroundColorHex != null && _textColorHex == null
                ? Translator.VirtualFolderAppearance_AutoTextNote
                : Translator.VirtualFolderAppearance_FixedColorsNote;
        ColorNote.Visibility = hasAnyColor ? Visibility.Visible : Visibility.Collapsed;

        LowContrastNote.Visibility = _textColorHex != null && _backgroundColorHex != null && GetContrastRatio(_textColorHex.ToColor(), _backgroundColorHex.ToColor()) < MinimumContrast
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdatePreview(Controls.WinoFontIcon icon, Border chip, TextBlock text)
    {
        icon.Icon = AccountGroupIcons.GetGlyph(_icon);
        chip.Background = XamlHelpers.GetVirtualFolderChipBackgroundBrush(_backgroundColorHex);

        // Without a custom color the preview keeps its theme's text brush, which is what the folder list draws.
        if (_textColorHex == null && _backgroundColorHex == null)
        {
            text.ClearValue(TextBlock.ForegroundProperty);
            icon.ClearValue(IconElement.ForegroundProperty);
            return;
        }

        var brush = XamlHelpers.GetVirtualFolderChipTextBrush(_textColorHex, _backgroundColorHex);
        text.Foreground = brush;

        if (_textColorHex != null)
            icon.Foreground = brush;
        else
            icon.ClearValue(IconElement.ForegroundProperty);
    }

    private static double GetContrastRatio(Color first, Color second)
    {
        var lighter = Math.Max(GetRelativeLuminance(first), GetRelativeLuminance(second));
        var darker = Math.Min(GetRelativeLuminance(first), GetRelativeLuminance(second));

        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double GetRelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var channel = value / 255d;
            return channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }
}

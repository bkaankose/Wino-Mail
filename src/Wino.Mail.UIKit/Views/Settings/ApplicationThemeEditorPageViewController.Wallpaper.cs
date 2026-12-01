using System.Windows.Input;
using CoreGraphics;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Personalization;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>The wallpaper, the accent and the base colour presets of the theme editor, as rows and detail pages.</summary>
public sealed partial class ApplicationThemeEditorPageViewController
{
    private const double WallpaperAspect = 200.0 / 320.0;

    /// <summary>Image (browse or replace), Fill or Fit, and the focal point page. Without an image only the browse row shows its Browse value.</summary>
    private WinoSettingsGroup WallpaperGroup()
    {
        var vm = ViewModel;
        var image = new WinoSettingsRow(Translator.ApplicationThemeEditor_WallpaperImage) { Accessory = WinoSettingsAccessory.Chevron, Activates = true };
        image.Activated += (_, _) => Execute(vm.ChooseWallpaperCommand);
        Bind.Bind(vm, nameof(vm.WallpaperFileName), s => s.WallpaperFileName, name => image.Value = string.IsNullOrWhiteSpace(name) ? Translator.Buttons_Browse : name);

        var fit = Bind.ChoiceRow(vm, Translator.ApplicationThemeEditor_WallpaperFit,
            new string[] { Translator.ApplicationThemeEditor_Fill, Translator.ApplicationThemeEditor_Fit },
            nameof(vm.WallpaperFitIndex), s => s.WallpaperFitIndex, (s, value) => s.SelectWallpaperFit(value));
        Bind.Visible(fit, vm, nameof(vm.HasWallpaper), s => s.HasWallpaper);

        var focal = SubPageRow(Translator.ApplicationThemeEditor_FocalPoint, null, () => Add(_focalContainer));
        Bind.Bind(vm, nameof(vm.FocalPointDescription), s => s.FocalPointDescription, text => focal.Value = text);
        Bind.Visible(focal, vm, nameof(vm.HasWallpaper), s => s.HasWallpaper);

        return Group(Translator.ApplicationThemeEditor_Wallpaper, image, fit, focal);
    }

    /// <summary>The wallpaper preview with its nine focal point buttons, built once and shown on the focal point page.</summary>
    private UIView BuildFocalContainer()
    {
        var vm = ViewModel;
        WinoAccessibility.Label(_wallpaperPreview, Translator.ApplicationThemeEditor_FocalPoint);
        var preferredWidth = _wallpaperPreview.WidthAnchor.ConstraintEqualTo(320);
        preferredWidth.Priority = 750;
        preferredWidth.Active = true;
        _wallpaperPreview.HeightAnchor.ConstraintEqualTo(_wallpaperPreview.WidthAnchor, (nfloat)WallpaperAspect).Active = true;

        var focalRows = new UIView[3];
        for (int row = 0; row < 3; row++)
        {
            var cells = new UIView[3];
            for (int column = 0; column < 3; column++)
            {
                int index = row * 3 + column;
                var alignment = FocalOrder[index];
                var button = new UIButton(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false, TintColor = UIColor.White };
                button.Layer.ShadowColor = UIColor.Black.CGColor;
                button.Layer.ShadowOpacity = 0.45f;
                button.Layer.ShadowRadius = 2;
                button.Layer.ShadowOffset = new CGSize(0, 0.5);
                WinoAccessibility.Label(button, FocalName(alignment));
                Bind.OnActivated(button, () =>
                {
                    if (vm.SelectFocalPointCommand.CanExecute(alignment)) vm.SelectFocalPointCommand.Execute(alignment);
                    UpdateFocalButtons();
                });
                _focalButtons[index] = button;
                cells[column] = button;
            }
            var line = WinoLayout.HStack(0, cells);
            line.Distribution = UIStackViewDistribution.FillEqually;
            line.Alignment = UIStackViewAlignment.Fill;
            focalRows[row] = line;
        }
        var focalGrid = WinoLayout.VStack(0, focalRows);
        focalGrid.Distribution = UIStackViewDistribution.FillEqually;
        focalGrid.Alignment = UIStackViewAlignment.Fill;
        WinoLayout.Fill(focalGrid, _wallpaperPreview);
        Bind.Bind(vm, nameof(vm.IsFocalSelectorEnabled), s => s.IsFocalSelectorEnabled, enabled =>
        {
            foreach (var button in _focalButtons) button.Hidden = !enabled;
        });

        var container = WinoLayout.VStack(WinoStyle.Space3, _wallpaperPreview);
        container.Alignment = UIStackViewAlignment.Center;
        WinoLayout.Insets(container, 16, 16, 16, 16);
        return container;
    }

    /// <summary>The accent swatch and its hex field, built once and shown on the accent page.</summary>
    private UIView BuildAccentControls()
    {
        var vm = ViewModel;
        var accentWell = new ThemeColorWell(allowsAlpha: false, Translator.ApplicationThemeEditor_Accent);
        _staticWells.Add(accentWell);
        EventHandler<string> accentPicked = (_, hex) =>
        {
            if (!string.Equals(vm.AccentColorHex, hex, StringComparison.OrdinalIgnoreCase)) vm.AccentColorHex = hex;
        };
        accentWell.ColorPicked += accentPicked;
        Bindings.Own(new ActionDisposable(() => accentWell.ColorPicked -= accentPicked));
        var accentHex = Bind.TextField(vm, nameof(vm.AccentColorHex), s => s.AccentColorHex, (s, value) => s.AccentColorHex = value, Translator.ApplicationThemeEditor_HexFormat, 110);
        accentHex.AutocapitalizationType = UITextAutocapitalizationType.AllCharacters;
        accentHex.AutocorrectionType = UITextAutocorrectionType.No;
        accentHex.ReturnKeyType = UIReturnKeyType.Done;
        accentHex.ShouldReturn = field => field.ResignFirstResponder();
        accentHex.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
        WinoAccessibility.Label(accentHex, Translator.ApplicationThemeEditor_Accent);
        Bind.Bind(vm, nameof(vm.AccentColorHex), s => s.AccentColorHex, hex => accentWell.SetHex(hex));
        Bind.Bind(vm, nameof(vm.UseSystemAccent), s => s.UseSystemAccent, system => { if (system) accentWell.Flush(); });

        var controls = WinoLayout.HStack(WinoStyle.Space2, accentWell, accentHex);
        controls.Alignment = UIStackViewAlignment.Center;
        WinoLayout.Insets(controls, 16, 16, 16, 16);
        return controls;
    }

    /// <summary>The base colour presets as rows, each applying its palette; the swatch is half light and half dark.</summary>
    private void PresetsPage()
    {
        var vm = ViewModel;
        var rows = vm.BasePresets.Select(preset =>
        {
            var swatch = new UIImageView(PresetSwatch(preset)) { ContentMode = UIViewContentMode.ScaleAspectFit, IsAccessibilityElement = false };
            WinoLayout.Size(swatch, 28, 28);
            var row = new WinoSettingsRow(preset.Name, swatch) { Activates = true };
            row.Activated += (_, _) => Execute(vm.ApplyBasePresetCommand, preset);
            return row;
        }).ToArray();
        AddSection(null, null, rows);
    }

    private void Execute(ICommand command, object? parameter = null)
    {
        try
        {
            if (command.CanExecute(parameter)) command.Execute(parameter);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    private static string FocalName(ThemeWallpaperAlignment alignment) => alignment switch
    {
        ThemeWallpaperAlignment.TopLeft => Translator.ApplicationThemeEditor_FocalTopLeft,
        ThemeWallpaperAlignment.Top => Translator.ApplicationThemeEditor_FocalTop,
        ThemeWallpaperAlignment.TopRight => Translator.ApplicationThemeEditor_FocalTopRight,
        ThemeWallpaperAlignment.Left => Translator.ApplicationThemeEditor_FocalLeft,
        ThemeWallpaperAlignment.Right => Translator.ApplicationThemeEditor_FocalRight,
        ThemeWallpaperAlignment.BottomLeft => Translator.ApplicationThemeEditor_FocalBottomLeft,
        ThemeWallpaperAlignment.Bottom => Translator.ApplicationThemeEditor_FocalBottom,
        ThemeWallpaperAlignment.BottomRight => Translator.ApplicationThemeEditor_FocalBottomRight,
        _ => Translator.ApplicationThemeEditor_FocalCenter
    };

    /// <summary>A filled ring on the focal point in use, an open ring elsewhere (the Mac radio buttons).</summary>
    private void UpdateFocalButtons()
    {
        for (int index = 0; index < _focalButtons.Length; index++)
        {
            if (_focalButtons[index] is not { } button) continue;
            bool selected = FocalOrder[index] == ViewModel.WallpaperAlignment;
            var symbol = selected ? "largecircle.fill.circle" : "circle";
            button.SetImage(UIImage.GetSystemImage(symbol, UIImageSymbolConfiguration.Create(UIFontTextStyle.Title3)), UIControlState.Normal);
            button.Selected = false;
            button.AccessibilityTraits = selected ? UIAccessibilityTrait.Button | UIAccessibilityTrait.Selected : UIAccessibilityTrait.Button;
        }
    }

    private static UIImage PresetSwatch(ThemeBasePreset preset)
    {
        var light = WinoStyle.FromHexString(preset.LightColor) ?? UIColor.White;
        var dark = WinoStyle.FromHexString(preset.DarkColor) ?? UIColor.Black;
        using var renderer = new UIGraphicsImageRenderer(new CGSize(28, 16));
        return renderer.CreateImage(context =>
        {
            var rect = new CGRect(0, 0, 28, 16);
            UIBezierPath.FromRoundedRect(rect, 3).AddClip();
            light.SetFill();
            UIGraphics.RectFill(new CGRect(rect.X, rect.Y, rect.Width / 2, rect.Height));
            dark.SetFill();
            UIGraphics.RectFill(new CGRect(rect.X + rect.Width / 2, rect.Y, rect.Width / 2, rect.Height));
        });
    }

    // ---- Wallpaper image ----

    /// <summary>Decodes the wallpaper once per change, in the background, for the previews and the contrast average.</summary>
    private async Task LoadWallpaperAsync(string? path)
    {
        var revision = ++_wallpaperRevision;
        string? localPath = Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile ? uri.LocalPath : null;
        UIImage? image = null;
        var average = string.Empty;
        if (localPath is not null)
        {
            (image, average) = await Task.Run(() =>
            {
                try
                {
                    var decoded = UIKitThemeImaging.Decode(File.ReadAllBytes(localPath));
                    return (decoded, AverageColorHex(decoded));
                }
                catch (Exception exception)
                {
                    Serilog.Log.Warning(exception, "Could not read the theme wallpaper for its preview.");
                    return ((UIImage?)null, string.Empty);
                }
            });
        }
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (_released || revision != _wallpaperRevision) return;
            _wallpaperImage = image;
            ViewModel.WallpaperAverageColor = average;
            UpdatePreviews();
        });
    }

    /// <summary>The average colour of the image as #RRGGBB (the Windows editor's 8×8 average), or empty.</summary>
    private static string AverageColorHex(UIImage? image)
    {
        if (image?.CGImage is not { } source) return string.Empty;
        const int size = 8;
        var pixels = new byte[size * size * 4];
        using (var space = CGColorSpace.CreateSrgb())
        using (var context = new CGBitmapContext(pixels, size, size, 8, size * 4, space, CGImageAlphaInfo.NoneSkipLast))
        {
            context.InterpolationQuality = CGInterpolationQuality.Medium;
            context.DrawImage(new CGRect(0, 0, size, size), source);
        }

        long red = 0, green = 0, blue = 0;
        for (int index = 0; index < pixels.Length; index += 4)
        {
            red += pixels[index];
            green += pixels[index + 1];
            blue += pixels[index + 2];
        }
        const int count = size * size;
        return $"#{red / count:X2}{green / count:X2}{blue / count:X2}";
    }

    /// <summary>The wallpaper as the window will show it, with the focal point grid on top.</summary>
    private sealed class WallpaperPreviewView : UIView
    {
        private UIImage? _image;
        private ThemeWallpaperFit _fit;
        private ThemeWallpaperAlignment _alignment;

        public WallpaperPreviewView()
        {
            TranslatesAutoresizingMaskIntoConstraints = false;
            Opaque = false;
            BackgroundColor = UIColor.Clear;
            ContentMode = UIViewContentMode.Redraw;
            WinoTraits.OnAppearanceChanged(this, static view => view.SetNeedsDisplay());
        }

        public void Update(UIImage? image, ThemeWallpaperFit fit, ThemeWallpaperAlignment alignment)
        {
            _image = image;
            _fit = fit;
            _alignment = alignment;
            SetNeedsDisplay();
        }

        public override void Draw(CGRect rect)
        {
            var bounds = Bounds;
            var context = UIGraphics.GetCurrentContext();
            context.SaveState();
            UIBezierPath.FromRoundedRect(bounds, 6).AddClip();
            UIColor.SecondarySystemBackground.SetFill();
            UIGraphics.RectFill(bounds);
            if (_image is { } image && image.Size.Width > 0 && image.Size.Height > 0)
                image.Draw(ThemeImagePlacement.Place(image.Size, bounds, _fit, _alignment));
            context.RestoreState();
            WinoStyle.Separator.SetStroke();
            var border = UIBezierPath.FromRoundedRect(bounds.Inset(0.5f, 0.5f), 6);
            border.LineWidth = 1;
            border.Stroke();
        }
    }
}

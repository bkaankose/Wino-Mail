using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Personalization;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.Controls.Core.Layout;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Windows ColorPickerDialog: an alert sheet with a grid of swatches. A swatch closes the sheet at once with its color;
/// Reset clears the color and Cancel keeps it.
/// </summary>
public sealed partial class AppKitDialogService
{
    // AlertAsync numbers the buttons from 0 (Cancel, Reset); a picked swatch ends the sheet with the next number.
    private const int ColorPickedResponse = 2;

    public async Task<ColorPickerResult> ShowColorPickerDialogAsync(string title, IReadOnlyList<ColorPickerOption> colors, string? selectedColorHex)
    {
        string? picked = null;
        var swatches = new WinoColorSwatchPicker();
        swatches.SetColors(colors.Select(option => (option.ColorHex, string.IsNullOrWhiteSpace(option.DisplayName)
            ? string.Format(Translator.Accessibility_ColorOption, option.ColorHex)
            : option.DisplayName)).ToList());
        swatches.SelectedHex = colors.FirstOrDefault(option => string.Equals(option.ColorHex, selectedColorHex, StringComparison.OrdinalIgnoreCase))?.ColorHex;
        WinoAccessibility.Label(swatches, title);

        var width = WinoSwatchGridLayout.DefaultWidth;
        var accessory = new NSView(new CGRect(0, 0, width, WinoSwatchGridLayout.Height(colors.Count, width)));
        accessory.AddSubview(swatches);
        WinoLayout.Fill(swatches, accessory);

        var response = await AlertAsync(title, string.Empty, [Translator.Buttons_Cancel, Translator.Buttons_Reset], accessory,
            configure: alert =>
            {
                void Pick(string hex)
                {
                    picked = hex;
                    alert.Window.SheetParent?.EndSheet(alert.Window, (NSModalResponse)(long)(1000 + ColorPickedResponse));
                }
                swatches.SelectionChanged += (_, hex) => Pick(hex);
#if DEBUG
                DebugColorPicker = (swatches, Pick);
#endif
            });
#if DEBUG
        DebugColorPicker = null;
#endif

        if (picked is not null && response == ColorPickedResponse) return ColorPickerResult.Picked(picked);
        return response == 1 ? ColorPickerResult.Reset : ColorPickerResult.Cancelled;
    }

#if DEBUG
    private static (WinoColorSwatchPicker Swatches, Action<string> Pick)? DebugColorPicker;

    /// <summary>"colorpick" lists the open color sheet's swatches (selected one marked *); "colorpick HEX" picks one as a click does.</summary>
    internal static void RegisterColorPickerDebugCommand() => MacDebugBridge.Register("colorpick", args =>
    {
        if (DebugColorPicker is not { } open) return Task.FromResult("no color sheet");
        if (args.Length > 0)
        {
            if (!open.Swatches.Colors.Contains(args[0], StringComparer.OrdinalIgnoreCase)) return Task.FromResult("no swatch " + args[0]);
            open.Pick(args[0]);
            return Task.FromResult("picked " + args[0]);
        }
        return Task.FromResult(string.Join(" ", open.Swatches.Colors.Select(hex =>
            string.Equals(hex, open.Swatches.SelectedHex, StringComparison.OrdinalIgnoreCase) ? "*" + hex : hex)));
    });
#endif
}

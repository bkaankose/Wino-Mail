using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Personalization;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Infrastructure;

/// <summary>
/// Windows ColorPickerDialog as a form sheet: a grid of swatches, where a tap closes the sheet at once with that color;
/// Reset (the bar's confirm button) clears the color and Cancel keeps it.
/// </summary>
public sealed partial class UIKitDialogService
{
    public Task<ColorPickerResult> ShowColorPickerDialogAsync(string title, IReadOnlyList<ColorPickerOption> colors, string? selectedColorHex)
        => PresentAsync(async presenter =>
        {
            string? picked = null;
            var form = new FormSheet(title, null, Translator.Buttons_Reset);
            var swatches = new WinoColorSwatchPicker
            {
                Colors = colors.Select(static option => option.ColorHex).ToList(),
                SelectedHex = colors.FirstOrDefault(option => string.Equals(option.ColorHex, selectedColorHex, StringComparison.OrdinalIgnoreCase))?.ColorHex,
            };
            WinoAccessibility.Label(swatches, title);
            form.AddFullWidth(swatches);
            swatches.SelectionChanged += (_, hex) =>
            {
                picked = hex;
                form.Close(true);
            };
#if DEBUG
            DebugColorPicker = (swatches, hex => { picked = hex; form.Close(true); }, () => form.Close(true), () => form.Close(false));
#endif
            bool confirmed;
            try { confirmed = await form.PresentAsync(presenter); }
            finally
            {
#if DEBUG
                DebugColorPicker = null;
#endif
            }

            if (!confirmed) return ColorPickerResult.Cancelled;
            return picked is not null ? ColorPickerResult.Picked(picked) : ColorPickerResult.Reset;
        }, ColorPickerResult.Cancelled);

#if DEBUG
    private static (WinoColorSwatchPicker Swatches, Action<string> Pick, Action Reset, Action Cancel)? DebugColorPicker;

    /// <summary>"colorpick" lists the open sheet's swatches (selected one marked *); "colorpick HEX|reset|cancel" acts as a tap does.</summary>
    internal static void RegisterColorPickerDebugCommand(IDispatcher dispatcher) => UIKitDebugBridge.Register("colorpick", async args =>
    {
        string result = "no color sheet";
        await dispatcher.ExecuteOnUIThread(() =>
        {
            if (DebugColorPicker is not { } picker) return;
            if (args.Length == 0)
            {
                result = string.Join(" ", picker.Swatches.Colors.Select(hex => string.Equals(hex, picker.Swatches.SelectedHex, StringComparison.OrdinalIgnoreCase) ? "*" + hex : hex));
                return;
            }
            switch (args[0].ToLowerInvariant())
            {
                case "reset": picker.Reset(); result = "reset"; break;
                case "cancel": picker.Cancel(); result = "cancelled"; break;
                default: picker.Pick(args[0]); result = "picked " + args[0]; break;
            }
        });
        return result;
    });
#endif
}

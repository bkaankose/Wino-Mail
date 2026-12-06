using Wino.Core.Domain;
using Wino.Core.Domain.Models.Personalization;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// Windows ColorPickerDialog and macOS <c>AppKitDialogService.ColorPicker</c>: a grid of swatches. A swatch closes the
/// dialog at once with its color; Reset (shown when a color is selected) clears it and Cancel keeps it.
/// </summary>
internal static class ColorPickerDialog
{
#if DEBUG
    internal static (IReadOnlyList<string> Colors, string? Selected, Action<string> Pick, Action Reset, Action Cancel)? DebugOpen { get; private set; }
#endif

    public static async Task<ColorPickerResult> ShowAsync(Gtk.Widget owner, string title, IReadOnlyList<ColorPickerOption> colors, string? selectedColorHex)
    {
        var form = new FormDialog(title, null, string.Empty) { PrimaryVisible = false, ContentWidth = 360 };
        var swatches = new WinoColorSwatches(title);
        swatches.SetColors(colors.Select(static option => (option.ColorHex, string.IsNullOrWhiteSpace(option.DisplayName)
            ? string.Format(Translator.Accessibility_ColorOption, option.ColorHex)
            : option.DisplayName)).ToArray());
        var selected = colors.FirstOrDefault(option => string.Equals(option.ColorHex, selectedColorHex, StringComparison.OrdinalIgnoreCase))?.ColorHex;
        swatches.SelectedHex = selected;
        form.Add(swatches.Root);

        ColorPickerResult result = ColorPickerResult.Cancelled;
        void Pick(string hex)
        {
            result = ColorPickerResult.Picked(hex);
            form.Close(true);
        }
        void Reset()
        {
            result = ColorPickerResult.Reset;
            form.Close(true);
        }
        swatches.SelectionChanged += Pick;
        form.Own(new ActionDisposable(swatches.Release));

        if (selected is not null)
        {
            var reset = form.AddSecondaryButton(Translator.Buttons_Reset);
            form.Own(GtkSignals.OnClicked(reset, Reset));
        }

#if DEBUG
        DebugOpen = (colors.Select(static option => option.ColorHex).ToArray(), selected, Pick, Reset, () => form.Close(false));
#endif
        try
        {
            return await form.PresentAsync(owner) ? result : ColorPickerResult.Cancelled;
        }
        finally
        {
#if DEBUG
            DebugOpen = null;
#endif
        }
    }
}

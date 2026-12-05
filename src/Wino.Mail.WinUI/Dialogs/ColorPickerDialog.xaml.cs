using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Personalization;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>One swatch of the color picker dialog.</summary>
public sealed partial class ColorPickerSwatch
{
    public ColorPickerSwatch(ColorPickerOption option)
    {
        ColorHex = option.ColorHex;
        AccessibleName = string.IsNullOrWhiteSpace(option.DisplayName)
            ? string.Format(Translator.Accessibility_ColorOption, option.ColorHex)
            : option.DisplayName;
    }

    public string ColorHex { get; }

    public string AccessibleName { get; }

    public string AutomationId => $"ColorPickerSwatch_{ColorHex.TrimStart('#').ToUpperInvariant()}";

    // Grid items without an explicit automation name are announced by ToString().
    public override string ToString() => AccessibleName;
}

/// <summary>
/// A grid of color swatches. A swatch closes the dialog at once with its color; Reset clears the color and Cancel
/// keeps it.
/// </summary>
public sealed partial class ColorPickerDialog : ContentDialog
{
    public ColorPickerDialog(string title, IReadOnlyList<ColorPickerOption> colors, string? selectedColorHex)
    {
        DialogTitle = title;
        Swatches = colors.Select(color => new ColorPickerSwatch(color)).ToList();

        InitializeComponent();

        SwatchGrid.SelectedItem = Swatches.FirstOrDefault(swatch => string.Equals(swatch.ColorHex, selectedColorHex, StringComparison.OrdinalIgnoreCase));
    }

    internal string DialogTitle { get; }

    internal List<ColorPickerSwatch> Swatches { get; }

    public ColorPickerResult Result { get; private set; } = ColorPickerResult.Cancelled;

    [WinRT.DynamicWindowsRuntimeCast(typeof(GridViewItem))]
    private void DialogOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        var index = Math.Max(0, SwatchGrid.SelectedIndex);

        if (SwatchGrid.ContainerFromIndex(index) is GridViewItem container)
            container.Focus(FocusState.Programmatic);
        else
            SwatchGrid.Focus(FocusState.Programmatic);
    }

    private void SwatchClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ColorPickerSwatch swatch) return;

        Result = ColorPickerResult.Picked(swatch.ColorHex);
        Hide();
    }

    private void ResetClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        => Result = ColorPickerResult.Reset;

    private void SwatchContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not ColorPickerSwatch swatch) return;

        AutomationProperties.SetAutomationId(args.ItemContainer, swatch.AutomationId);
        AutomationProperties.SetName(args.ItemContainer, swatch.AccessibleName);
    }
}

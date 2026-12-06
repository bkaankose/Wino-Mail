using Wino.Core.Domain.Models.Personalization;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    public Task<ColorPickerResult> ShowColorPickerDialogAsync(string title, IReadOnlyList<ColorPickerOption> colors, string? selectedColorHex)
        => PresentAsync(owner => ColorPickerDialog.ShowAsync(owner, title, colors, selectedColorHex), ColorPickerResult.Cancelled);
}

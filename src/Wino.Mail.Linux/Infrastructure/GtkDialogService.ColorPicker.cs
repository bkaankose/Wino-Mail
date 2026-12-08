using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Personalization;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    public Task<ColorPickerResult> ShowColorPickerDialogAsync(string title, IReadOnlyList<ColorPickerOption> colors, string? selectedColorHex)
        => PresentAsync(owner => ColorPickerDialog.ShowAsync(owner, title, colors, selectedColorHex), ColorPickerResult.Cancelled);

    public Task<VirtualFolderAppearance?> ShowVirtualFolderAppearanceDialogAsync(VirtualFolderAppearance current, string? previewName)
        => PresentAsync(owner => VirtualFolderAppearanceDialog.ShowAsync(owner, current, previewName), (VirtualFolderAppearance?)null);
}

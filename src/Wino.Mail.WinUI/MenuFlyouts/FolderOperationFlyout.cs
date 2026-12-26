using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.Core.ContextFlyout;
using Wino.Mail.WinUI.Controls;
using Wino.Mail.WinUI.Helpers;

namespace Wino.Mail.WinUI.MenuFlyouts;

public partial class FolderOperationFlyout : WinoOperationFlyout<FolderOperationMenuItem>
{
    /// <param name="isSharedMailboxNode">The node of a shared mailbox, where creating a folder makes a top-level folder of that mailbox.</param>
    public FolderOperationFlyout(IEnumerable<FolderOperationMenuItem> availableActions,
                                 TaskCompletionSource<FolderOperationMenuItem> completionSource,
                                 bool isSharedMailboxNode = false) : base(availableActions, completionSource)
    {
        if (AvailableActions == null)
            return;

        // Unavailable operations are left out rather than disabled. Screen readers count disabled items in the menu's
        // positions ("5 of 6") while the arrow keys skip them, so the positions would not match what the user reaches.
        var items = new List<ContextFlyoutMenuEntry>();
        foreach (var action in AvailableActions)
        {
            if (action.Operation == FolderOperation.Seperator)
            {
                if (items.Count > 0 && items[^1] is not ContextFlyoutSeparatorEntry)
                    items.Add(ContextFlyoutSeparatorEntry.Instance);
            }
            else if (action.IsEnabled)
            {
                items.Add(new ContextFlyoutCommandEntry
                {
                    Text = isSharedMailboxNode && action.Operation == FolderOperation.CreateSubFolder
                        ? Translator.AccountContextMenu_CreateFolder
                        : XamlHelpers.GetOperationString(action.Operation),
                    Icon = CreateIcon(action.Operation),
                    IsEnabled = action.IsEnabled,
                    IsDestructive = FolderOperationDisplay.IsDestructive(action.Operation),
                    Command = new RelayCommand(() => MenuItemClicked(action), () => action.IsEnabled),
                    AutomationId = $"FolderContext{action.Operation}"
                });
            }
        }

        if (items.Count > 0 && items[^1] is ContextFlyoutSeparatorEntry)
            items.RemoveAt(items.Count - 1);

        ItemsSource = items;
    }

    private static ContextFlyoutIcon? CreateIcon(FolderOperation operation)
        => new ContextFlyoutIcon(WinoIconGlyphs.GetGlyph(XamlHelpers.GetPathGeometry(operation)));
}

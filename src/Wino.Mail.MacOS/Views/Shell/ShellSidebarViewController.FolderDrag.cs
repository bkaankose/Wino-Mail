using AppKit;
using Foundation;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;

namespace Wino.Mail.MacOS.Views.Shell;

/// <summary>
/// Folders drag onto another folder, or onto their own account's row to move to the top level
/// (Windows ShellMenuTemplates FolderDragStarting / ItemDroppedOnFolder / ItemDroppedOnAccount).
/// The pasteboard only marks the drag with a Wino-only type; the dragged folder stays in process.
/// </summary>
internal sealed partial class ShellSidebarViewController
{
    internal const string FolderPasteboardType = "com.winomail.folder";
    private IBaseFolderMenuItem? _draggedFolder;

    private NSPasteboardItem? FolderPasteboardWriter(object item)
    {
        if (item is not IBaseFolderMenuItem folder || _menus?.Mail is not { } mail || !ShellMenuItemRules.IsEnabled(folder)) return null;
        bool draggable;
        try { draggable = mail.CanDragFolder(folder); }
        catch (Exception exception) { _error(exception); return null; }
        if (!draggable) return null;

        _draggedFolder = folder;
        var pasteboardItem = new NSPasteboardItem();
        pasteboardItem.SetStringForType(folder.FolderName ?? string.Empty, FolderPasteboardType);
        return pasteboardItem;
    }

    private bool IsFolderDrag(INSDraggingInfo info)
        => _draggedFolder is not null && info.DraggingPasteboard.Types?.Contains(FolderPasteboardType) == true;

    private void FolderDragEnded() => _draggedFolder = null;

    /// <summary>The row under the pointer when it takes the dragged folder; the target folder is null for the account row (top level).</summary>
    private bool TryGetFolderDropTarget(INSDraggingInfo info, out nint row, out IBaseFolderMenuItem? target)
    {
        row = _outline.GetRow(_outline.ConvertPointFromView(info.DraggingLocation, null));
        target = null;
        if (_draggedFolder is not { } dragged || _menus?.Mail is not { } mail) return false;
        if (row < 0 || row >= _outline.RowCount || _outline.ItemAtRow(row) is not Node node || !ShellMenuItemRules.IsEnabled(node.Item)) return false;

        try
        {
            switch (node.Item)
            {
                case IBaseFolderMenuItem folder when mail.CanMoveFolder(dragged, folder):
                    target = folder;
                    return true;
                case IAccountMenuItem account when mail.CanMoveFolderToTopLevel(dragged, account):
                    return true;
                default:
                    return false;
            }
        }
        catch (Exception exception)
        {
            _error(exception);
            return false;
        }
    }

    private NSDragOperation ValidateFolderDrop(INSDraggingInfo info)
    {
        if (!TryGetFolderDropTarget(info, out var row, out _))
        {
            SetDropRow(-1);
            return NSDragOperation.None;
        }

        if (_outline.ItemAtRow(row) is { } node) _outline.SetDropItem(node, DropOnItem);
        SetDropRow(row);
        return NSDragOperation.Move;
    }

    private bool AcceptFolderDrop(INSDraggingInfo info)
    {
        var dragged = _draggedFolder;
        bool valid = TryGetFolderDropTarget(info, out _, out var target);
        SetDropRow(-1);
        _draggedFolder = null;
        if (!valid || dragged is null || _menus?.Mail is not { } mail) return false;
        _ = MoveFolderAsync(mail, dragged, target);
        return true;
    }

    private async Task MoveFolderAsync(IMailShellClient mail, IBaseFolderMenuItem folder, IBaseFolderMenuItem? target)
    {
        try { await mail.MoveFolderAsync(folder, target); }
        catch (Exception exception) { _error(exception); }
    }
}

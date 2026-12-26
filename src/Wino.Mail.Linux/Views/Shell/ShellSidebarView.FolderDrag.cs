using Wino.Core.Domain.Enums;
using Wino.Mail.Linux.Views.Mail;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Shell;

/// <summary>
/// Folder rows as drag sources (Windows <c>FolderDragStarting</c>): one drag source per cell that only starts on a
/// folder the shared rules allow to move; the drop lands through <see cref="FolderSidebarDropHandler"/>.
/// </summary>
internal sealed partial class ShellSidebarView
{
    private readonly Dictionary<ShellSidebarCell, IDisposable> _folderDragCells = new(ReferenceEqualityComparer.Instance);

    internal int FolderDragSourceCount => _folderDragCells.Count;

    internal IMailShellClient? MailShellClient => _viewModel.GetProvider(WinoApplicationMode.Mail) as IMailShellClient;

    private void SetUpFolderDrag()
    {
        AddDropHandler(new FolderSidebarDropHandler(() => MailShellClient, _error));
        var previousSetup = CellSetup;
        var previousTeardown = CellTeardown;
        CellSetup = (cell, listItem) =>
        {
            previousSetup?.Invoke(cell, listItem);
            FolderDragCellSetup(cell);
        };
        CellTeardown = cell =>
        {
            previousTeardown?.Invoke(cell);
            if (_folderDragCells.Remove(cell, out var subscription)) subscription.Dispose();
        };
        _bindings.Own(new ActionDisposable(() =>
        {
            foreach (var subscription in _folderDragCells.Values) subscription.Dispose();
            _folderDragCells.Clear();
            FolderDragPayload.End();
        }));
    }

    private void FolderDragCellSetup(ShellSidebarCell cell)
    {
        if (_disposed) return;
        var root = cell.Root;
        var source = Gtk.DragSource.New();
        source.SetActions(Gdk.DragAction.Move);
        var prepare = GtkSignals.ConnectReturning<Gtk.DragSource, Gtk.DragSource.PrepareSignalArgs, Gdk.ContentProvider?>(
            h => source.OnPrepare += h, h => source.OnPrepare -= h, (sender, _) =>
            {
                if (cell.Item is not IBaseFolderMenuItem folder
                    || MailShellClient?.CanDragFolder(folder) != true
                    || sender.GetCurrentEventDevice()?.GetSource() == Gdk.InputSource.Touchscreen) return null;
                return Gdk.ContentProvider.NewForValue(new GObject.Value(FolderDragPayload.Begin(folder)));
            }, null);
        var begin = GtkSignals.Connect<Gtk.DragSource, Gtk.DragSource.DragBeginSignalArgs>(
            h => source.OnDragBegin += h, h => source.OnDragBegin -= h, (_, args) =>
            {
                if (FolderDragPayload.Current is not { } folder) return;
                Gdk.Paintable? image = null;
                try { image = Gtk.WidgetPaintable.New(cell.Row.Root).GetCurrentImage(); }
                catch (Exception exception) { _error(exception); }
                var card = new MailDragCard(1, image, folder.FolderName);
                Gtk.DragIcon.GetForDrag(args.Drag).SetChild(card.Root);
                FolderDragPayload.SetCard(card);
            });
        var end = GtkSignals.Connect<Gtk.DragSource, Gtk.DragSource.DragEndSignalArgs>(
            h => source.OnDragEnd += h, h => source.OnDragEnd -= h, (_, _) => FolderDragPayload.End());
        var cancel = GtkSignals.ConnectReturning<Gtk.DragSource, Gtk.DragSource.DragCancelSignalArgs, bool>(
            h => source.OnDragCancel += h, h => source.OnDragCancel -= h, (_, _) =>
            {
                FolderDragPayload.End();
                return false;
            }, false);
        root.AddController(source);
        _folderDragCells[cell] = new ActionDisposable(() =>
        {
            prepare.Dispose();
            begin.Dispose();
            end.Dispose();
            cancel.Dispose();
            root.RemoveController(source);
        });
    }
}

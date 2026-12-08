using CoreGraphics;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Settings › Mail › Virtual folders (Windows VirtualFoldersPage, shared VirtualFoldersPageViewModel): New virtual folder
/// as the bar's "+" and an accent row, then every virtual folder in the one order the Mail pane shows them in. A row shows
/// the folder's icon, its name on its color chip and the one-line summary; a tap opens the editor, a long press moves,
/// edits or deletes it, and Edit turns on reordering by drag.
/// </summary>
public sealed class VirtualFoldersPageViewController(VirtualFoldersPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<VirtualFoldersPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private const double RowHeight = 60;
    private readonly SettingsDragGroup _dragGroup = new();
    private SettingsDragList<VirtualFolderListItemViewModel>? _list;
    private UIBarButtonItem? _editItem;
    private bool _reordering;

    public string? PageTitle => Translator.VirtualFolders_Title;
    /// <summary>The title is fixed.</summary>
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var create = BarButton(WinoIconGlyph.Add, Translator.VirtualFolders_New, vm.Create);
        _editItem = TextBarButton(Translator.Buttons_Edit, ToggleReordering);
        Bind.Bind(vm, nameof(vm.IsEmpty), s => s.IsEmpty, empty => _editItem.Enabled = !empty);

        AddIntro(Translator.VirtualFolders_PageDescription);

        var empty = AddSection(Translator.VirtualFolders_Empty, Translator.VirtualFolders_EmptyDescription,
            ActionRowFor(Translator.VirtualFolders_New, vm.Create));
        Bind.Visible(empty, vm, nameof(vm.IsEmpty), s => s.IsEmpty);

        var group = new WinoSettingsGroup(null, Translator.VirtualFolders_OrderHint);
        _dragGroup.CanDrop = (source, target) => ReferenceEquals(source, target);
        _dragGroup.Dropped = (_, from, _, to) =>
        {
            if (from < 0 || from >= vm.Folders.Count) return;
            vm.Folders.Move(from, Math.Clamp(to, 0, vm.Folders.Count - 1));
            Run(vm.PersistOrderAsync());
        };
        _list = new SettingsDragList<VirtualFolderListItemViewModel>("virtual", vm.Folders, _dragGroup, FolderRow, RowHeight);
        _list.SetReordering(_reordering);
        var surface = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.GroupFill,
            Stroke = WinoSettingsStyle.CardStroke,
            CornerRadius = WinoSettingsStyle.CardRadius,
            ClipsToBounds = true
        };
        WinoLayout.Fill(_list, surface);
        group.Add(surface);
        group.Add(ActionRowFor(Translator.VirtualFolders_New, vm.Create));
        Add(group);
        Bindings.Own(_list.Observe(vm.Folders, Dispatcher));
        Bind.Visible(group, vm, nameof(vm.IsEmpty), s => !s.IsEmpty);

#if DEBUG
        UIKitDebugBridge.Register("vf-list", _ => Task.FromResult(string.Join(" | ", vm.Folders.Select((item, index) => $"{index} {item.Name}: {item.Summary}"))));
        UIKitDebugBridge.Register("vf-list-edit", args =>
        {
            var item = args.Length > 0 && int.TryParse(args[0], out var index) ? vm.Folders.ElementAtOrDefault(index) : null;
            if (item is null) return Task.FromResult("no folder");
            _ = Dispatcher.ExecuteOnUIThread(() => vm.Edit(item));
            return Task.FromResult("editing " + item.Name);
        });
        UIKitDebugBridge.Register("vf-list-move", args =>
        {
            var item = args.Length > 1 && int.TryParse(args[0], out var index) ? vm.Folders.ElementAtOrDefault(index) : null;
            if (item is null || !int.TryParse(args[1], out var offset)) return Task.FromResult("usage: vf-list-move INDEX OFFSET");
            _ = Dispatcher.ExecuteOnUIThread(() => Run(vm.MoveAsync(item, offset)));
            return Task.FromResult("moving " + item.Name);
        });
        UIKitDebugBridge.Register("vf-list-delete", args =>
        {
            var item = args.Length > 0 && int.TryParse(args[0], out var index) ? vm.Folders.ElementAtOrDefault(index) : null;
            if (item is null) return Task.FromResult("no folder");
            _ = Dispatcher.ExecuteOnUIThread(() => Run(vm.DeleteAsync(item)));
            return Task.FromResult("deleting " + item.Name);
        });
        UIKitDebugBridge.Register("vf-new", args =>
        {
            _ = Dispatcher.ExecuteOnUIThread(() => vm.Create());
            return Task.FromResult("ok");
        });
#endif
    }

    private void ToggleReordering()
    {
        _reordering = !_reordering;
        _list?.SetReordering(_reordering);
        if (_editItem is not null) _editItem.Title = _reordering ? Translator.Buttons_Done : Translator.Buttons_Edit;
    }

    /// <summary>One virtual folder: its icon, its name on its color chip and the summary under it.</summary>
    private WinoSettingsRow FolderRow(VirtualFolderListItemViewModel item, int index)
    {
        var glyph = new WinoIconView(item.Glyph, 18) { Colorful = false };
        WinoLayout.Size(glyph, 22, 22);
        if (WinoStyle.FromHexString(item.TextColorHex) is { } tint) glyph.Tint = tint;
        var row = new WinoSettingsRow(item.Name, glyph)
        {
            Subtitle = item.Summary,
            Accessory = WinoSettingsAccessory.Chevron,
            Activates = true,
            ShowsTopSeparator = index > 0,
        };
        if (item.HasColors) row.SetTitleChip(WinoStyle.FromHexString(item.BackgroundColorHex) ?? UIColor.Clear, WinoStyle.FromHexString(item.TextColorHex));
        row.Activated += (_, _) => ViewModel.Edit(item);
        row.AddInteraction(new UIContextMenuInteraction(new MenuDelegate(() => Menu(item))));
        return row;
    }

    /// <summary>Move up and Move down where the folder can move, Edit, then Delete.</summary>
    private UIMenu Menu(VirtualFolderListItemViewModel item)
    {
        var elements = new List<UIMenuElement>();
        if (item.CanMoveUp)
            elements.Add(UIAction.Create(Translator.FolderOperation_MoveVirtualFolderUp, WinoIcons.Image(WinoIconGlyph.ChevronUp, 17), null, _ => Run(ViewModel.MoveAsync(item, -1))));
        if (item.CanMoveDown)
            elements.Add(UIAction.Create(Translator.FolderOperation_MoveVirtualFolderDown, WinoIcons.Image(WinoIconGlyph.ChevronDown, 17), null, _ => Run(ViewModel.MoveAsync(item, 1))));
        elements.Add(UIAction.Create(Translator.FolderOperation_EditVirtualFolder, WinoIcons.Image(WinoIconGlyph.Edit, 17), null, _ => ViewModel.Edit(item)));
        var delete = UIAction.Create(Translator.FolderOperation_DeleteVirtualFolder, WinoIcons.Image(WinoIconGlyph.Delete, 17, WinoStyle.Critical), null, _ => Run(ViewModel.DeleteAsync(item)));
        delete.Attributes = UIMenuElementAttributes.Destructive;
        elements.Add(delete);
        return UIMenu.Create([.. elements]);
    }

    private sealed class MenuDelegate(Func<UIMenu> menu) : UIContextMenuInteractionDelegate
    {
        public override UIContextMenuConfiguration? GetConfigurationForMenu(UIContextMenuInteraction interaction, CGPoint location)
            => UIContextMenuConfiguration.Create(null, null, _ => menu());
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }
}

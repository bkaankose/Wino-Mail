using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Customize folder list (Mac FolderCustomizationPageViewController, Windows FolderCustomizationPage): Pinned, Categories
/// (Gmail only) and More, each a group of one-line folder rows. A row shows Hidden as its value. Edit turns on the
/// reorder handles, where a row drags within its section or between Pinned and More. A swipe hides or pins a folder, and
/// a long press renames it or picks its color (drawn behind the name, as in the folder list). Every change persists at once.
/// </summary>
public sealed class FolderCustomizationPageViewController(FolderCustomizationPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<FolderCustomizationPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private const string PinnedKey = "pinned";
    private const string CategoriesKey = "categories";
    private const string MoreKey = "more";
    private const double RowHeight = 44;

    private readonly SettingsDragGroup _group = new();
    private readonly Dictionary<string, (SettingsDragList<FolderCustomizationItemViewModel> List, ObservableCollection<FolderCustomizationItemViewModel> Items)> _sections = [];
    private UIBarButtonItem? _editItem;
    private bool _reordering;

    public string? PageTitle => Translator.FolderCustomization_Title;
    /// <summary>The title is fixed.</summary>
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;
        _editItem = TextBarButton(Translator.Buttons_Edit, ToggleReordering);

        var account = Bind.Label(vm, nameof(vm.AccountName), s => s.AccountName, WinoStyle.BodyStrong, WinoStyle.PrimaryText);
        Bind.Visible(account, vm, nameof(vm.AccountName), s => !string.IsNullOrWhiteSpace(s.AccountName));
        var accountHost = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(account, accountHost, 0, WinoSettingsStyle.CardPadding, 0, WinoSettingsStyle.CardPadding);
        Add(accountHost);

        _group.CanDrop = (source, target) => ReferenceEquals(source, target)
            || (source.Key is PinnedKey or MoreKey && target.Key is PinnedKey or MoreKey);
        _group.Dropped = OnDropped;

        Add(Section(PinnedKey, vm.PinnedFolders, Translator.FolderCustomization_SectionPinned, null));
        Bind.Visible(Add(Section(CategoriesKey, vm.CategoryFolders, Translator.FolderCustomization_SectionCategories, null)), vm, nameof(vm.IsGmailAccount), s => s.IsGmailAccount);
        Add(Section(MoreKey, vm.MoreFolders, Translator.FolderCustomization_SectionMore, Translator.Mobile_FolderList_MoreFooter));
        AddGroup(null, CommandRow(Translator.FolderCustomization_Reset, vm.ResetCommand));
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
    {
#if DEBUG
        // "folder-color" lists the folders with their colors; "folder-color N" runs the Nth folder's Folder color action.
        UIKitDialogService.RegisterColorPickerDebugCommand(Dispatcher);
        UIKitDebugBridge.Register("folder-color", args =>
        {
            var folders = ViewModel.PinnedFolders.Concat(ViewModel.MoreFolders).ToList();
            if (args.Length == 0)
                return Task.FromResult(string.Join(Environment.NewLine, folders.Select((item, index) =>
                    $"{index} {item.FolderName} canColor={item.CanChangeColor} background={item.BackgroundColorHex} text={item.TextColorHex}")));
            if (!int.TryParse(args[0], out var ordinal) || folders.ElementAtOrDefault(ordinal) is not { } item) return Task.FromResult("no folder " + args[0]);
            _ = Dispatcher.ExecuteOnUIThread(() => Run(ViewModel.ChooseFolderColorAsync(item)));
            return Task.FromResult("opened " + item.FolderName);
        });
#endif
        return ViewModel.InitializeAsync(mode, parameter);
    }

    private void ToggleReordering()
    {
        _reordering = !_reordering;
        foreach (var section in _sections.Values) section.List.SetReordering(_reordering);
        if (_editItem is not null) _editItem.Title = _reordering ? Translator.Buttons_Done : Translator.Buttons_Edit;
    }

    /// <summary>One section: a titled group whose rows sit in a card surface; the list stays on the page so folders still drag between Pinned and More.</summary>
    private WinoSettingsGroup Section(string key, ObservableCollection<FolderCustomizationItemViewModel> items, string title, string? footer)
    {
        var group = new WinoSettingsGroup(title, footer);
        var list = new SettingsDragList<FolderCustomizationItemViewModel>(key, items, _group, (item, index) => FolderRow(key, item, index), RowHeight);
        list.TrailingActions = item => SwipeActions(key, item);
        list.SetReordering(_reordering);
        list.SetEmptyView(EmptyZone(), 48);
        var surface = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.GroupFill,
            Stroke = WinoSettingsStyle.CardStroke,
            CornerRadius = WinoSettingsStyle.CardRadius,
            ClipsToBounds = true
        };
        WinoLayout.Fill(list, surface);
        group.Add(surface);
        _sections[key] = (list, items);
        Bindings.Own(list.Observe(items, Dispatcher));
        Bindings.Own(ObserveFolderNames(key, items));
        return group;
    }

    /// <summary>
    /// Redraws a row when its name, hidden state or color changes: a display name saves at once, a server rename lands after synchronization.
    /// </summary>
    private IDisposable ObserveFolderNames(string key, ObservableCollection<FolderCustomizationItemViewModel> items)
    {
        var observed = new HashSet<FolderCustomizationItemViewModel>();
        PropertyChangedEventHandler nameChanged = (sender, args) =>
        {
            if (args.PropertyName is nameof(FolderCustomizationItemViewModel.FolderName) or nameof(FolderCustomizationItemViewModel.IsHidden)
                    or nameof(FolderCustomizationItemViewModel.BackgroundColorHex)
                && sender is FolderCustomizationItemViewModel item)
                _ = Dispatcher.ExecuteOnUIThread(() => _sections[key].List.ReloadRow(item));
        };

        void Sync()
        {
            foreach (var item in observed.Where(item => !items.Contains(item)).ToList())
            {
                item.PropertyChanged -= nameChanged;
                observed.Remove(item);
            }

            foreach (var item in items.Where(observed.Add))
                item.PropertyChanged += nameChanged;
        }

        NotifyCollectionChangedEventHandler collectionChanged = (_, _) => Sync();
        items.CollectionChanged += collectionChanged;
        Sync();

        return new ActionDisposable(() =>
        {
            items.CollectionChanged -= collectionChanged;
            foreach (var item in observed) item.PropertyChanged -= nameChanged;
            observed.Clear();
        });
    }

    /// <summary>One folder: its name, Hidden as the value when it is hidden, and a long press for Rename, Hide and Pin.</summary>
    private WinoSettingsRow FolderRow(string key, FolderCustomizationItemViewModel item, int index)
    {
        var row = new WinoSettingsRow(item.FolderName)
        {
            Value = item.IsHidden ? Translator.FolderCustomization_HiddenTag : null,
            ShowsTopSeparator = index > 0,
        };
        if (item.HasColor) row.SetTitleChip(WinoStyle.FromHexString(item.BackgroundColorHex), WinoStyle.FromHexString(item.TextColorHex));
        row.AddInteraction(new UIContextMenuInteraction(new FolderMenuDelegate(() => FolderMenu(key, item))));
        return row;
    }

    /// <summary>Rename and Folder color where the folder allows them, then Hide or Show, then Pin to top or Move to More.</summary>
    private UIMenu FolderMenu(string key, FolderCustomizationItemViewModel item)
    {
        var actions = new List<UIMenuElement>();
        if (item.CanPinAndRename)
            actions.Add(UIAction.Create(Translator.FolderOperation_Rename, WinoIcons.Image(WinoIconGlyph.Rename, 17), null, _ => Run(ViewModel.RenameFolderAsync(item))));
        if (item.CanChangeColor)
            actions.Add(UIAction.Create(Translator.FolderCustomization_Color, WinoIcons.Image(WinoIconGlyph.Color, 17), null, _ => Run(ViewModel.ChooseFolderColorAsync(item))));
        actions.Add(UIAction.Create(item.IsHidden ? Translator.FolderCustomization_Show : Translator.FolderCustomization_Hide,
            WinoIcons.Image(WinoIconGlyph.EyeOff, 17), null, _ => ToggleHidden(key, item)));
        if (key != CategoriesKey && item.CanPinAndRename)
        {
            var pinned = key == PinnedKey;
            actions.Add(UIAction.Create(pinned ? Translator.FolderCustomization_Unpin : Translator.FolderCustomization_Pin,
                WinoIcons.Image(pinned ? WinoIconGlyph.UnPin : WinoIconGlyph.Pin, 17), null, _ => TogglePin(item)));
        }
        return UIMenu.Create(actions.ToArray());
    }

    /// <summary>The swipe from the trailing edge: Hide or Show, and Pin to top or Move to More where a folder can move.</summary>
    private UIContextualAction[] SwipeActions(string key, FolderCustomizationItemViewModel item)
    {
        var actions = new List<UIContextualAction>
        {
            UIContextualAction.FromContextualActionStyle(UIContextualActionStyle.Normal, item.IsHidden ? Translator.FolderCustomization_Show : Translator.FolderCustomization_Hide,
                (_, _, done) => { ToggleHidden(key, item); done(true); }),
        };
        if (key != CategoriesKey && item.CanPinAndRename)
        {
            actions.Add(UIContextualAction.FromContextualActionStyle(UIContextualActionStyle.Normal, key == PinnedKey ? Translator.FolderCustomization_Unpin : Translator.FolderCustomization_Pin,
                (_, _, done) => { TogglePin(item); done(true); }));
        }
        return actions.ToArray();
    }

    private sealed class FolderMenuDelegate(Func<UIMenu> menu) : UIContextMenuInteractionDelegate
    {
        public override UIContextMenuConfiguration? GetConfigurationForMenu(UIContextMenuInteraction interaction, CGPoint location)
            => UIContextMenuConfiguration.Create(null, null, _ => menu());
    }

    /// <summary>The empty section: a dashed placeholder inset inside the section body.</summary>
    private static UIView EmptyZone()
    {
        var host = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(new DashedDropZoneView(Translator.FolderCustomization_EmptySection), host, 8, 14, 8, 12);
        return host;
    }

    private void ToggleHidden(string key, FolderCustomizationItemViewModel item)
    {
        try
        {
            Serilog.Log.Information("Folder customization: toggle hidden {Folder} (was {Hidden}).", item.FolderName, item.IsHidden);
            // The ViewModel flips IsHidden before it awaits the database write, so the row can redraw now.
            var operation = ViewModel.ToggleHiddenAsync(item);
            _sections[key].List.Reload();
            Run(operation);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    private void TogglePin(FolderCustomizationItemViewModel item)
    {
        Serilog.Log.Information("Folder customization: toggle pin {Folder}.", item.FolderName);
        Run(ViewModel.TogglePinAsync(item));
    }

    private void OnDropped(ISettingsDragList source, int from, ISettingsDragList target, int to)
    {
        var sourceItems = _sections[source.Key].Items;
        var targetItems = _sections[target.Key].Items;
        if (from < 0 || from >= sourceItems.Count) return;

        if (ReferenceEquals(sourceItems, targetItems))
        {
            sourceItems.Move(from, Math.Clamp(to, 0, sourceItems.Count - 1));
        }
        else
        {
            var item = sourceItems[from];
            sourceItems.RemoveAt(from);
            targetItems.Insert(Math.Clamp(to, 0, targetItems.Count), item);
        }

        // Same as Windows ListView.DropCompleted: the collections hold the new layout, persist it.
        Run(ViewModel.PersistLayoutAsync());
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }
}

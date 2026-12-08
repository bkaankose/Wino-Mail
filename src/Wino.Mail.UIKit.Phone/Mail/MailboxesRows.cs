using System.Collections.Specialized;
using System.ComponentModel;
using CoreFoundation;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.UIKit.Shell;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;

namespace Wino.Mail.UIKit.Phone.Mail;

/// <summary>
/// The Mail shell menu as the iPhone Mailboxes rows (<see cref="WinoShellRowCell"/>): accounts with their unread pill and
/// sync bar, account groups (a combined group opens its unified folders, a plain group only expands), section headers
/// and folders by depth, with groups, "More" and parent folders expanding in place. It follows every shown item's property changes (unread counts,
/// expansion, synchronization, selection) and coalesces them into one reload per main-loop turn. The New mail entry is
/// left out: Mailboxes has a compose button instead. Visibility and child rules come from <see cref="ShellMenuItemRules"/>.
/// </summary>
internal sealed class MailboxesRows : UITableViewSource
{
    private readonly IPictureStorageService? _pictures;
    private readonly IPreferencesService? _preferences;
    private readonly List<(IMenuItem Item, int Depth)> _rows = [];
    private readonly List<INotifyPropertyChanged> _observedItems = [];
    private readonly List<INotifyCollectionChanged> _observedCollections = [];
    private ShellMenu? _menu;
    private object? _selected;
    private int _rebuildScheduled;
    private bool _disposed;
    private bool _isTree;

    public MailboxesRows(IPictureStorageService? pictures, IPreferencesService? preferences)
    {
        _pictures = pictures;
        _preferences = preferences;
        if (_preferences is not null) _preferences.PreferenceChanged += PreferenceChanged;
    }

    /// <summary>"Compact account menu": account rows show only the name, in one account at a time and in the tree alike.</summary>
    private bool CompactAccounts => _preferences?.IsCompactAccountMenuItemEnabled == true;

    private void PreferenceChanged(object? sender, string name)
    {
        if (name == nameof(IPreferencesService.IsCompactAccountMenuItemEnabled)) ScheduleRebuild();
    }

    /// <summary>Raised on the main thread after the rows were rebuilt.</summary>
    public event EventHandler? Changed;

    /// <summary>A row was tapped.</summary>
    public event EventHandler<IMenuItem>? Invoked;

    /// <summary>A row was long-pressed; the owner returns its menu (null for none).</summary>
    public Func<IMenuItem, UIMenu?>? MenuProvider { get; set; }

    public IReadOnlyList<(IMenuItem Item, int Depth)> Rows => _rows;

    public void SetMenu(ShellMenu? menu)
    {
        _menu = menu;
        Rebuild();
    }

    /// <summary>The shell's selected item, drawn with the Windows selection fill and pipe.</summary>
    public void SetSelected(object? selected)
    {
        if (ReferenceEquals(_selected, selected)) return;
        _selected = selected;
        ScheduleRebuild();
    }

    /// <summary>The row of the shell's selected item, for the owner to select after a reload.</summary>
    public NSIndexPath? SelectedIndexPath
    {
        get
        {
            if (_selected is null) return null;
            int index = _rows.FindIndex(row => ReferenceEquals(row.Item, _selected));
            return index < 0 ? null : NSIndexPath.FromRowSection(index, 0);
        }
    }

    public IMenuItem? ItemAt(NSIndexPath indexPath) => indexPath.Row >= 0 && indexPath.Row < _rows.Count ? _rows[indexPath.Row].Item : null;

    /// <summary>True for rows whose children expand in place (groups, More, parent folders, linked-account folder groups).</summary>
    public static bool HasChildren(IMenuItem item) => !AlwaysShowsChildren(item) && ShellMenuItemRules.Children(item).Any(ShellMenuItemRules.IsShown);

    /// <summary>
    /// Accounts always show their folders; a combined group only while it is expanded. In the folder tree an account
    /// shows its fix-issues entry always and its folders only while it is expanded.
    /// </summary>
    private static bool AlwaysShowsChildren(IMenuItem item) => item is IAccountMenuItem and not MergedAccountMenuItem and not AccountMenuItem { IsTreeNode: true };

    /// <summary>An account of the folder tree: a tap expands or collapses it and never selects it.</summary>
    public static bool IsTreeAccount(IMenuItem item) => item is AccountMenuItem { IsTreeNode: true };

    /// <summary>Rows that open a folder list (a tap navigates) rather than only toggling their children.</summary>
    public static bool Navigates(IMenuItem item)
        => ShellMenuItemRules.IsInteractive(item) && ShellMenuItemRules.IsEnabled(item) && !IsTreeAccount(item)
           && (item is IAccountMenuItem || ShellMenuItemRules.SelectsOnInvoked(item));

    private void ScheduleRebuild()
    {
        if (_disposed || Interlocked.Exchange(ref _rebuildScheduled, 1) == 1) return;
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            Interlocked.Exchange(ref _rebuildScheduled, 0);
            if (!_disposed) Rebuild();
        });
    }

    private void Rebuild()
    {
        Unobserve();
        _rows.Clear();
        if (_menu is { } menu)
        {
            _isTree = ContainsTreeAccount(menu.Items);
            Observe(menu.Items);
            Add(menu.Items, 0);
            if (menu.FooterItems is { } footer)
            {
                Observe(footer);
                Add(footer, 0);
            }
            if (_rows.Count > 0 && _rows[^1].Item is SeperatorItem) _rows.RemoveAt(_rows.Count - 1);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Add(IEnumerable<IMenuItem> items, int depth)
    {
        foreach (var item in items.ToArray())
        {
            if (item is SeperatorItem)
            {
                // The folder tree separates the virtual folders from the accounts; a separator never leads or doubles.
                // One account at a time keeps the phone list without separators, as before the tree.
                if (_isTree && _rows.Count > 0 && _rows[^1].Item is not SeperatorItem) _rows.Add((item, depth));
                continue;
            }
            if (item is NewMailMenuItem || !ShellMenuItemRules.IsShown(item) || Kind(item) is null) continue;
            _rows.Add((item, depth));
            if (item is INotifyPropertyChanged notifying)
            {
                notifying.PropertyChanged += ItemChanged;
                _observedItems.Add(notifying);
            }
            if (item is AccountMenuItem { IsTreeNode: true } treeAccount)
            {
                Observe(treeAccount.SubMenuItems);
                Observe(treeAccount.TreeItems);
                Add(treeAccount.SubMenuItems, depth + 1);
                if (treeAccount.IsExpanded) Add(treeAccount.TreeItems, depth + 1);
                continue;
            }
            var children = ShellMenuItemRules.Children(item);
            Observe(children);
            // Grouped accounts keep the depth of top-level accounts (no extra indent on mobile).
            if (AlwaysShowsChildren(item) || item.IsExpanded) Add(children, item is AccountGroupMenuItem ? depth : depth + 1);
        }
    }

    private static bool ContainsTreeAccount(IEnumerable<IMenuItem> items) => items.ToArray().Any(item => item switch
    {
        AccountMenuItem account => account.IsTreeNode,
        MergedAccountMenuItem merged => ContainsTreeAccount(merged.SubMenuItems),
        AccountGroupMenuItem group => ContainsTreeAccount(group.SubMenuItems),
        _ => false
    });

    private void Observe(IEnumerable<IMenuItem> collection)
    {
        if (collection is not INotifyCollectionChanged notifying) return;
        notifying.CollectionChanged += CollectionChanged;
        _observedCollections.Add(notifying);
    }

    private void Unobserve()
    {
        foreach (var item in _observedItems) item.PropertyChanged -= ItemChanged;
        foreach (var collection in _observedCollections) collection.CollectionChanged -= CollectionChanged;
        _observedItems.Clear();
        _observedCollections.Clear();
    }

    private void ItemChanged(object? sender, PropertyChangedEventArgs args) => ScheduleRebuild();

    private void CollectionChanged(object? sender, NotifyCollectionChangedEventArgs args) => ScheduleRebuild();

    private static WinoShellRowKind? Kind(IMenuItem item) => item switch
    {
        ShellSectionHeaderMenuItem or SeperatorItem => WinoShellRowKind.Header,
        AccountGroupMenuItem or MergedAccountMenuItem => WinoShellRowKind.Folder,
        IAccountMenuItem => WinoShellRowKind.Account,
        IBaseFolderMenuItem or MergedAccountMoreFolderMenuItem => WinoShellRowKind.Folder,
        _ => null
    };

    public override nint RowsInSection(UITableView tableview, nint section) => _rows.Count;

    public override nfloat GetHeightForRow(UITableView tableView, NSIndexPath indexPath)
        => ItemAt(indexPath) switch
        {
            SeperatorItem => SeparatorHeight,
            // A compact account row has one line, so it takes the folder row height.
            AccountMenuItem when CompactAccounts => (nfloat)WinoShellRowCell.FolderHeight,
            { } item => (nfloat)WinoShellRowCell.HeightFor(Kind(item) ?? WinoShellRowKind.Folder),
            _ => (nfloat)WinoShellRowCell.FolderHeight
        };

    private const float SeparatorHeight = 13;

    public override UITableViewCell GetCell(UITableView tableView, NSIndexPath indexPath)
    {
        var cell = (WinoShellRowCell)tableView.DequeueReusableCell(WinoShellRowCell.ReuseIdentifier, indexPath);
        var (item, depth) = _rows[indexPath.Row];
        cell.Item = item;
        switch (item)
        {
            case ShellSectionHeaderMenuItem header:
                cell.ConfigureHeader(header.Title);
                break;
            case SeperatorItem:
                cell.ConfigureSeparator();
                break;
            case AccountGroupMenuItem accountGroup:
                cell.ConfigureGroup(accountGroup.IconGlyph, accountGroup.Name, accountGroup.IsUnreadCountVisible ? accountGroup.UnreadItemCount : 0,
                    HasChildren(accountGroup) ? accountGroup.IsExpanded : null, WinoStyle.AccountGroupColor(accountGroup.ColorKey), accountGroup.AutomationName);
                break;
            case MergedAccountMenuItem merged:
                cell.ConfigureGroup(merged.IconGlyph, merged.MergedAccountName ?? string.Empty, merged.UnreadItemCount,
                    HasChildren(merged) ? merged.IsExpanded : null, WinoStyle.AccountGroupColor(merged.ColorKey));
                cell.SetSync(merged.IsSynchronizationInProgress, merged.IsProgressIndeterminate, merged.SynchronizationProgressValue);
                break;
            case AccountMenuItem account:
                var icon = _pictures is null
                    ? MailAccountIconInfoFactory.CreateProviderFallback(account.Account.ProviderType, account.Account.SpecialImapProvider)
                    : MailAccountIconInfoFactory.Create(account.Account, _pictures);
                bool compact = CompactAccounts;
                cell.ConfigureAccount(icon, account.AccountName, compact ? null : account.AccountAddress, account.UnreadItemCount);
                // VoiceOver still reads the address when the row hides it.
                if (compact && !string.IsNullOrEmpty(account.AccountAddress)) cell.AccessibilityLabel = $"{account.AccountName}, {account.AccountAddress}";
                cell.SetSync(account.IsSynchronizationInProgress, account.IsProgressIndeterminate, account.SynchronizationProgressValue);
                if (account.IsTreeNode) cell.SetDisclosure(account.TreeItems.Any(ShellMenuItemRules.IsShown) ? account.IsExpanded : null);
                break;
            case MergedAccountMoreFolderMenuItem more:
                // A linked account's More group expands in place like a single account's More folder.
                cell.ConfigureFolder(WinoIconGlyph.SpecialFolderMore, Translator.More, 0, ShellMenuItemRules.FolderIndent(more), more.IsExpanded);
                break;
            case VirtualFolderMenuItem virtualFolder:
                cell.ConfigureFolder(virtualFolder.IconGlyph, virtualFolder.FolderName, virtualFolder.UnreadItemCount, ShellMenuItemRules.FolderIndent(virtualFolder), null);
                if (virtualFolder.HasColors)
                    cell.SetTitleChip(WinoStyle.FromHexString(virtualFolder.BackgroundColorHex), WinoStyle.FromHexString(virtualFolder.TextColorHex));
                break;
            case SnoozedMenuItemBase snoozed:
                cell.ConfigureFolder(WinoIconGlyph.Clock, snoozed.FolderName, snoozed.SnoozedCount, ShellMenuItemRules.FolderIndent(snoozed), null);
                break;
            case IBaseFolderMenuItem folder:
                cell.ConfigureFolder(folder is FolderMenuItem { Parameter: { } single } ? SpecialFolderGlyphs.GetGlyphOrFolder(single) : SpecialFolderGlyphs.GetGlyphOrFolder(folder.SpecialFolderType), folder.FolderName ?? string.Empty,
                    folder.ShowUnreadCount ? folder.UnreadItemCount : 0, ShellMenuItemRules.FolderIndent(folder),
                    HasChildren(folder) ? folder.IsExpanded : null);
                if (folder is FolderMenuItem { HasTextColor: true, Parameter: { } colored })
                    cell.SetTitleChip(WinoStyle.FromHexString(colored.BackgroundColorHex), WinoStyle.FromHexString(colored.TextColorHex));
                break;
        }
        // After Configure*, which resets the row: interaction follows the shared rules.
        cell.Highlightable = ShellMenuItemRules.IsHighlightable(item) && item is not (ShellSectionHeaderMenuItem or SeperatorItem);
        cell.ShowsIndicator = ShellMenuItemRules.ShowsIndicator(item);
        if (HasChildren(item) && item is not (AccountGroupMenuItem or MergedAccountMenuItem) && !IsTreeAccount(item))
            cell.AccessibilityValue = string.Join(", ", new[] { cell.AccessibilityValue, item.IsExpanded ? Translator.Accessibility_MailThreadExpanded : Translator.Accessibility_MailThreadCollapsed }
                .Where(static part => !string.IsNullOrEmpty(part)));
        return cell;
    }

    public override NSIndexPath? WillSelectRow(UITableView tableView, NSIndexPath indexPath)
        => ItemAt(indexPath) is { } item && ShellMenuItemRules.IsInteractive(item) && ShellMenuItemRules.IsEnabled(item) ? indexPath : null;

    public override void RowSelected(UITableView tableView, NSIndexPath indexPath)
    {
        tableView.DeselectRow(indexPath, false);
        if (ItemAt(indexPath) is { } item) Invoked?.Invoke(this, item);
    }

    public override UIContextMenuConfiguration? GetContextMenuConfiguration(UITableView tableView, NSIndexPath indexPath, CoreGraphics.CGPoint point)
    {
        if (ItemAt(indexPath) is not { } item || MenuProvider?.Invoke(item) is not { } menu) return null;
        return UIContextMenuConfiguration.Create(null, null, _ => menu);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposed = true;
            if (_preferences is not null) _preferences.PreferenceChanged -= PreferenceChanged;
            Unobserve();
            Changed = null;
            Invoked = null;
            MenuProvider = null;
        }
        base.Dispose(disposing);
    }
}

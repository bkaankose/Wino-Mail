using System.ComponentModel;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.UIKit.Extras;
using Wino.Mail.Controls.UIKit.Shell;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.UIKit.Phone.Shell;
using Wino.Mail.UIKit.Views.Extras;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;

namespace Wino.Mail.UIKit.Phone.Mail;

/// <summary>
/// Mailboxes (Mail on iPhone), the Mail content of the shell drawer (<see cref="ShellDrawer"/>): the accounts, linked
/// accounts and folders the shared <c>MailAppShellViewModel</c> publishes, as Windows shell rows with unread pills. A
/// folder tap closes the drawer and lists the folder; "More" and parent folders expand in place; a long press offers the
/// shared folder and account actions. The compose button starts a new message, pull to refresh synchronizes the loaded
/// account, a status strip under the rows shows the synchronization, and a pinned Settings row at the foot opens Settings
/// (the account avatar never does).
/// </summary>
public sealed class MailboxesViewController : UIViewController
{
    private const double DisclosureHitWidth = 56;

    private readonly PhoneShellViewController _shell;
    private readonly IServiceProvider _services;
    private readonly MailboxesRows _rows;
    private readonly UITableView _table = new(default, UITableViewStyle.Plain) { TranslatesAutoresizingMaskIntoConstraints = false };
    private readonly WinoStateView _empty = new(WinoIconGlyph.Mail, Translator.IOS_MailboxesTitle, null);
    private readonly UIRefreshControl _refresh = new();
    private readonly UIView _status = new() { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
    private readonly UILabel _statusLabel = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
    private readonly WinoSyncBar _statusBar = new();
    private IShellMenuProvider? _provider;

    public MailboxesViewController(PhoneShellViewController shell, IServiceProvider services)
    {
        _shell = shell;
        _services = services;
        _rows = new MailboxesRows(services.GetService<IPictureStorageService>(), services.GetService<IPreferencesService>());
        Title = Translator.IOS_MailboxesTitle;
        NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
    }

    public override void LoadView()
    {
        // The drawer's blur is the surface: the rows sit on it directly, without a zone.
        var root = new UIView { BackgroundColor = UIColor.Clear };

        _table.BackgroundColor = UIColor.Clear;
        _table.SeparatorStyle = UITableViewCellSeparatorStyle.None;
        _table.ContentInset = new UIEdgeInsets(4, 0, 6, 0);
        _table.RegisterClassForCellReuse(typeof(WinoShellRowCell), WinoShellRowCell.ReuseIdentifier);
        _table.Source = _rows;
        _table.RefreshControl = _refresh;
        WinoAccessibility.Label(_table, Translator.IOS_MailboxesTitle);
        _refresh.ValueChanged += (_, _) => _ = RefreshAsync();

        // The disclosure chevron of a folder that also opens a list toggles its children instead of opening it.
        var disclosure = new UITapGestureRecognizer(DisclosureTapped) { CancelsTouchesInView = true };
        disclosure.ShouldReceiveTouch = (_, touch) => DisclosureItem(touch.LocationInView(_table)) is not null;
        _table.AddGestureRecognizer(disclosure);

        _statusBar.Hidden = false;
        var statusStack = WinoLayout.Insets(WinoLayout.VStack(4, _statusLabel, _statusBar), 8, 16, 10, 16);
        statusStack.Alignment = UIStackViewAlignment.Fill;
        WinoLayout.Fill(statusStack, _status);
        WinoAccessibility.Label(_status, Translator.Accessibility_SynchronizationStatus);
        _status.IsAccessibilityElement = true;

        var listHost = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(_table, listHost, 0, 6, 0, 6);
        _empty.Place(listHost);
        _empty.Hidden = true;

        var column = WinoLayout.VStack(0, listHost, _status, DrawerSettingsRow.Create(_shell.OpenSettingsFromDrawer));
        column.Alignment = UIStackViewAlignment.Fill;
        column.TranslatesAutoresizingMaskIntoConstraints = false;
        root.AddSubview(column);
        var guide = root.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints(
        [
            column.TopAnchor.ConstraintEqualTo(guide.TopAnchor),
            column.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            column.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
            // Pinned above the home indicator.
            column.BottomAnchor.ConstraintEqualTo(guide.BottomAnchor)
        ]);

        _rows.Changed += (_, _) => Reload();
        _rows.Invoked += (_, item) => RowInvoked(item);
        _rows.MenuProvider = BuildMenu;
        View = root;
        BuildBarItems();
    }

    private void BuildBarItems()
    {
        var items = new List<UIBarButtonItem> { PhoneBarItems.Compose(_shell.Compose) };
        if (PhoneBarItems.Briefing(_services, _shell.ShowBriefing) is { } briefing) items.Add(briefing);
        NavigationItem.RightBarButtonItems = items.ToArray();
    }

    /// <summary>Shows the menu the Mail provider published (null while another mode is active).</summary>
    public void SetMenu(ShellMenu? menu)
    {
        _ = View;
        _rows.SetMenu(menu);
        Observe(menu is null ? null : _shell.MailProvider);
    }

    /// <summary>The shell's selected folder or account changed.</summary>
    public void SetSelected(object? item)
    {
        _ = View;
        _rows.SetSelected(item);
    }

    private void Reload()
    {
        _table.ReloadData();
        if (_rows.SelectedIndexPath is { } selected) _table.SelectRow(selected, false, UITableViewScrollPosition.None);
        _empty.Hidden = _rows.Rows.Count > 0;
    }

    private void RowInvoked(IMenuItem item)
    {
        if (!ShellMenuItemRules.IsInteractive(item) || !ShellMenuItemRules.IsEnabled(item)) return;
        // In the folder tree an account row only expands or collapses its folders (the shared shell does the same).
        if (MailboxesRows.IsTreeAccount(item))
        {
            item.IsExpanded = !item.IsExpanded;
            return;
        }
        // The folder already listed (or the loaded account, whose Inbox is listed): close the drawer over the retained
        // list instead of reloading it, like Mail on iPhone. The shared shell would treat the tap as a no-op.
        if ((ReferenceEquals(item, _shell.SelectedMenuItem) || IsListedInbox(item)) && _shell.ShowRetainedMailContent()) return;
        if (MailboxesRows.HasChildren(item) && !MailboxesRows.Navigates(item))
        {
            item.IsExpanded = !item.IsExpanded;
            return;
        }
        _shell.OpenFromMailboxes(item);
    }

    /// <summary>True when <paramref name="item"/> is the loaded account and its Inbox is the listed folder.</summary>
    private bool IsListedInbox(IMenuItem item)
        => item is IAccountMenuItem { IsSelected: true } account
           && _shell.SelectedMenuItem is IBaseFolderMenuItem { SpecialFolderType: SpecialFolderType.Inbox } folder
           && folder.HandlingFolders.All(handling => account.HoldingAccounts.Any(holder => holder.Id == handling.MailAccountId));

    private IMenuItem? DisclosureItem(CoreGraphics.CGPoint point)
    {
        if (point.X < _table.Bounds.Width - (nfloat)DisclosureHitWidth) return null;
        if (_table.IndexPathForRowAtPoint(point) is not { } indexPath || _rows.ItemAt(indexPath) is not { } item) return null;
        return MailboxesRows.HasChildren(item) && MailboxesRows.Navigates(item) ? item : null;
    }

    private void DisclosureTapped(UITapGestureRecognizer recognizer)
    {
        if (DisclosureItem(recognizer.LocationInView(_table)) is { } item) item.IsExpanded = !item.IsExpanded;
    }

    private async Task RefreshAsync()
    {
        try { await _shell.SynchronizeAsync(); }
        finally
        {
            // The account rows and the status strip show the running synchronization; the spinner only acknowledges the pull.
            await Task.Delay(600);
            InvokeOnMainThread(_refresh.EndRefreshing);
        }
    }

    // ---- Synchronization status strip ----

    private void Observe(IShellMenuProvider? provider)
    {
        if (ReferenceEquals(provider, _provider)) return;
        if (_provider is not null) _provider.PropertyChanged -= ProviderChanged;
        _provider = provider;
        if (_provider is not null) _provider.PropertyChanged += ProviderChanged;
        UpdateStatus();
    }

    private void ProviderChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(IShellMenuProvider.SynchronizationState) or nameof(IShellMenuProvider.SynchronizationDescription) or null)
            InvokeOnMainThread(UpdateStatus);
    }

    private void UpdateStatus()
    {
        var state = _provider?.SynchronizationState ?? default;
        _status.Hidden = !state.IsSynchronizing;
        if (!state.IsSynchronizing) return;
        _statusLabel.Text = _provider?.SynchronizationDescription ?? string.Empty;
        _statusBar.Update(state.IsIndeterminate, state.ProgressPercentage);
        _status.AccessibilityValue = _statusLabel.Text;
    }

    // ---- Long-press menus (Windows ShellMenuTemplates context flyouts, Mac ShellSidebarContextMenus) ----

    private UIMenu? BuildMenu(IMenuItem item)
    {
        var mail = _services.GetService<IMailShellClient>();
        var actions = new List<UIMenuElement>();
        switch (item)
        {
            // The shared ViewModel offers actions for selectable folders and for the node of a shared mailbox (which is
            // not selectable), and none for anything else.
            case IBaseFolderMenuItem folder when item is FolderMenuItem or MergedAccountFolderMenuItem or VirtualFolderMenuItem && mail is not null:
                var isSharedMailboxNode = folder.HandlingFolders?.FirstOrDefault()?.IsSharedMailboxContainer == true;
                var group = new List<UIMenuElement>();
                foreach (var action in mail.GetFolderContextMenuActions(folder) ?? [])
                {
                    if (action.Operation == FolderOperation.Seperator)
                    {
                        if (group.Count > 0) actions.Add(PhoneBarItems.Inline(group.ToArray()));
                        group = [];
                        continue;
                    }
                    // On the node, creating a folder makes a top-level folder of that mailbox (Windows FolderOperationFlyout).
                    var title = isSharedMailboxNode && action.Operation == FolderOperation.CreateSubFolder
                        ? Translator.AccountContextMenu_CreateFolder
                        : FolderOperationDisplay.GetTitle(action.Operation);
                    if (string.IsNullOrEmpty(title)) continue;
                    var operation = action.Operation;
                    group.Add(Action(FolderOperationDisplay.AsksForInput(operation) ? $"{title}…" : title, FolderOperationDisplay.GetGlyph(operation),
                        () => mail.PerformFolderOperationAsync(operation, folder), action.IsEnabled, FolderOperationDisplay.IsDestructive(operation)));
                }
                if (group.Count > 0) actions.Add(PhoneBarItems.Inline(group.ToArray()));
                break;
            case MergedAccountMenuItem merged when mail is not null:
                actions.Add(Action(Translator.FolderOperation_MarkAllAsRead, WinoIconGlyph.MarkRead, () => mail.MarkAccountInboxesAsReadAsync(merged)));
                break;
            case IAccountNavigationMenuItem account when ShellMenuItemRules.IsAccountRow(account):
                if (account.Account is { } details)
                    actions.Add(Action(Translator.AccountContextMenu_ManageAccountSettings, WinoIconGlyph.ManageAccounts, () =>
                    {
                        _services.GetRequiredService<INavigationService>().Navigate(WinoPage.AccountDetailsPage, new AccountDetailsNavigationContext(details.Id, account.AccountDetailsTab));
                        return Task.CompletedTask;
                    }));
                if (account.IsAttentionRequired && account.Account is { } attention && mail is not null)
                    actions.Add(Action(Translator.Buttons_FixAccount, WinoIconGlyph.Warning, () => mail.HandleAccountAttentionAsync(attention)));
                else if (account.SupportsAccountSynchronization)
                    actions.Add(Action(Translator.Buttons_Sync, WinoIconGlyph.Sync, account.SynchronizeAccountAsync));
                if (account is AccountMenuItem mailAccount && account.SupportsMailAccountActions && mail is not null)
                {
                    actions.Add(Action($"{Translator.AccountContextMenu_CreateFolder}…", WinoIconGlyph.CreateFolder, () => mail.CreateRootFolderAsync(mailAccount)));
                    actions.Add(Action(Translator.FolderOperation_MarkAllAsRead, WinoIconGlyph.MarkRead, () => mail.MarkAccountInboxesAsReadAsync(mailAccount)));
                }
                break;
        }
        return actions.Count == 0 ? null : UIMenu.Create(actions.ToArray());
    }

    private UIAction Action(string title, WinoIconGlyph glyph, Func<Task> run, bool enabled = true, bool destructive = false)
        => PhoneBarItems.Action(title, glyph, () => _ = RunAsync(run), enabled, destructive);

    private async Task RunAsync(Func<Task> run)
    {
        try { await run(); }
        catch (Exception exception) { _services.GetService<IWinoLogger>()?.CaptureException(exception, nameof(MailboxesViewController)); }
    }

#if DEBUG
    internal string DebugDescribe()
        => string.Join(" | ", _rows.Rows.Select(row => new string('>', row.Depth) + row.Item switch
        {
            AccountMenuItem { IsTreeNode: true } tree => $"[account] {tree.AccountName} unread={tree.UnreadItemCount}{(tree.IsExpanded ? " (-)" : " (+)")}{(tree.IsSelected ? " *" : string.Empty)}",
            IAccountMenuItem account => $"[account] {account.HoldingAccounts.FirstOrDefault()?.Name} unread={account.UnreadItemCount}",
            VirtualFolderMenuItem virtualFolder => $"[virtual] {virtualFolder.FolderName} unread={virtualFolder.UnreadItemCount}",
            SeperatorItem => "----",
            IBaseFolderMenuItem folder => $"{folder.FolderName} unread={folder.UnreadItemCount}{(MailboxesRows.HasChildren(folder) ? folder.IsExpanded ? " (-)" : " (+)" : string.Empty)}",
            _ => row.Item.GetType().Name
        }));

    /// <summary>The long-press menu of the named Mailboxes row, as the drawer would show it.</summary>
    internal string DebugMenu(string name)
    {
        var row = _rows.Rows.FirstOrDefault(entry => entry.Item is IBaseFolderMenuItem folder && string.Equals(folder.FolderName, name, StringComparison.OrdinalIgnoreCase));
        if (row.Item is null) return "no folder " + name;
        return BuildMenu(row.Item) is { } menu ? DescribeMenu(menu) : "no menu";
    }

    private UIButton? _debugMenuButton;

    /// <summary>Shows the named row's long-press menu on screen (a menu button over the row; a screenshot cannot long-press).</summary>
    internal string DebugShowMenu(string name)
    {
        // An empty name closes the menu shown last.
        if (string.IsNullOrEmpty(name))
        {
            _debugMenuButton?.ContextMenuInteraction?.DismissMenu();
            _debugMenuButton?.RemoveFromSuperview();
            _debugMenuButton = null;
            return "closed";
        }
        int index = _rows.Rows.ToList().FindIndex(entry => entry.Item is IBaseFolderMenuItem folder && string.Equals(folder.FolderName, name, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return "no folder " + name;
        if (BuildMenu(_rows.Rows[index].Item) is not { } menu) return "no menu";
        if (!OperatingSystem.IsIOSVersionAtLeast(17, 4)) return "needs iOS 17.4";
        var indexPath = NSIndexPath.FromRowSection(index, 0);
        _table.ScrollToRow(indexPath, UITableViewScrollPosition.None, false);
        _table.LayoutIfNeeded();
        _debugMenuButton?.RemoveFromSuperview();
        _debugMenuButton = new UIButton(UIButtonType.Custom)
        {
            Frame = _table.ConvertRectToView(_table.RectForRowAtIndexPath(indexPath), View),
            Menu = menu,
            ShowsMenuAsPrimaryAction = true
        };
        View!.AddSubview(_debugMenuButton);
        _debugMenuButton.PerformPrimaryAction();
        return "shown " + DescribeMenu(menu);
    }

    private static string DescribeMenu(UIMenuElement element) => element switch
    {
        UIMenu menu => "[" + string.Join(", ", menu.Children.Select(DescribeMenu)) + "]",
        UIAction action => action.Title
            + (action.Attributes.HasFlag(UIMenuElementAttributes.Destructive) ? "[red]" : string.Empty)
            + (action.Attributes.HasFlag(UIMenuElementAttributes.Disabled) ? "[off]" : string.Empty),
        _ => element.GetType().Name,
    };

    /// <summary>Runs the named action of the named row's long-press menu, as a tap on it would.</summary>
    internal string DebugMenuRun(string name, string title)
    {
        var row = _rows.Rows.FirstOrDefault(entry => entry.Item is IBaseFolderMenuItem folder && string.Equals(folder.FolderName, name, StringComparison.OrdinalIgnoreCase));
        if (row.Item is not IBaseFolderMenuItem target || _services.GetService<IMailShellClient>() is not { } mail) return "no folder " + name;
        var action = (mail.GetFolderContextMenuActions(target) ?? []).FirstOrDefault(entry =>
            string.Equals(entry.Operation.ToString(), title, StringComparison.OrdinalIgnoreCase));
        if (action is null) return "no action " + title;
        _ = RunAsync(() => mail.PerformFolderOperationAsync(action.Operation, target));
        return "ok";
    }

    /// <summary>Taps the Mailboxes row at <paramref name="row"/> (0-based, as <c>mailboxes</c> lists them).</summary>
    internal string DebugTapRow(int row)
    {
        if (row < 0 || row >= _rows.Rows.Count) return $"only {_rows.Rows.Count} rows";
        if (!(_rows.WillSelectRow(_table, NSIndexPath.FromRowSection(row, 0)) is { })) return "row not selectable";
        RowInvoked(_rows.Rows[row].Item);
        return "ok";
    }

    internal string DebugOpen(string name)
    {
        var row = _rows.Rows.FirstOrDefault(entry => entry.Item is IBaseFolderMenuItem folder && string.Equals(folder.FolderName, name, StringComparison.OrdinalIgnoreCase));
        if (row.Item is null) return "no folder " + name;
        RowInvoked(row.Item);
        return "ok";
    }
#endif

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Observe(null);
            _table.Source = null;
            _rows.Dispose();
        }
        base.Dispose(disposing);
    }
}

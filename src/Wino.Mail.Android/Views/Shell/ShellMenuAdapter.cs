using System.Collections.Specialized;
using System.ComponentModel;
using Android.OS;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.Android.Shell;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;
using IMenuItem = Wino.Mail.ViewModels.MenuItems.Contracts.IMenuItem;

namespace Wino.Mail.Android.Views.Shell;

/// <summary>
/// The shell menu as Wino shell rows in a RecyclerView (the drawer, the pinned pane; canvas boards Mailboxes and
/// Tablet): New mail, accounts with their unread pill and sync bar, linked accounts, section headers, folders by depth
/// and the footer rows. Row content comes from the shared <see cref="ShellMenuRowPresentation"/> (the Windows pane
/// templates). It follows every shown item's property changes and the menu collections, coalesced into one rebuild per
/// main-loop turn, and draws the shell's selected item with the Windows selection fill and pipe.
/// </summary>
public sealed class ShellMenuAdapter : RecyclerView.Adapter
{
    private readonly IPictureStorageService? _pictures;
    private readonly Handler _main = new(Looper.MainLooper ?? throw new InvalidOperationException("The main looper is unavailable."));
    private readonly List<(IMenuItem Item, int Depth)> _rows = [];
    private readonly List<INotifyPropertyChanged> _observedItems = [];
    private readonly List<INotifyCollectionChanged> _observedCollections = [];
    private ShellMenu? _menu;
    private object? _selected;
    private bool _rebuildScheduled;
    private bool _detached;

    public ShellMenuAdapter(IPictureStorageService? pictures)
    {
        _pictures = pictures;
        HasStableIds = false;
    }

    /// <summary>A row was tapped.</summary>
    public event EventHandler<IMenuItem>? Invoked;

    /// <summary>A row was long-pressed; the owner shows its menu anchored to the view.</summary>
    public event EventHandler<(IMenuItem Item, View Anchor)>? LongPressed;

    public IReadOnlyList<(IMenuItem Item, int Depth)> Rows => _rows;

    public void SetMenu(ShellMenu? menu)
    {
        _menu = menu;
        Rebuild();
    }

    public void SetSelected(object? selected)
    {
        if (ReferenceEquals(_selected, selected)) return;
        _selected = selected;
        NotifyDataSetChanged();
    }

    /// <summary>Stops following the menu (the view went away).</summary>
    public void Detach()
    {
        _detached = true;
        Unobserve();
        _rows.Clear();
        Invoked = null;
        LongPressed = null;
    }

    private void ScheduleRebuild()
    {
        // Menu items change on any thread; the flag is only touched on the main thread.
        _main.Post(() =>
        {
            if (_rebuildScheduled || _detached) return;
            _rebuildScheduled = true;
            _main.Post(() =>
            {
                _rebuildScheduled = false;
                if (!_detached) Rebuild();
            });
        });
    }

    private readonly HashSet<IMenuItem> _separatorAbove = [];

    /// <summary>
    /// True when a thin separator sits above the row: in the folder tree between the virtual folders and the accounts, and
    /// in one account at a time above the block of virtual folders over More (design board 1).
    /// </summary>
    public bool HasSeparatorAbove(int position) => position > 0 && position < _rows.Count && _separatorAbove.Contains(_rows[position].Item);

    /// <summary>
    /// The pane's separator between the block of virtual folders and the accounts (Windows SeperatorItem); other
    /// separators stay hidden on Android, as before.
    /// </summary>
    private void MarkSeparators(IEnumerable<IMenuItem> items)
    {
        IMenuItem? previous = null;
        bool pending = false;
        foreach (var item in items.ToArray())
        {
            if (item is SeperatorItem) { pending = previous is VirtualFolderMenuItem; continue; }
            if (!ShellMenuItemRules.IsShown(item)) continue;
            if (pending) _separatorAbove.Add(item);
            pending = false;
            previous = item;
        }
    }

    /// <summary>The first row of an account's block of virtual folders (not one moved into its folder list) gets the separator.</summary>
    private void MarkVirtualFolderBlock()
    {
        IMenuItem? previous = null;
        foreach (var (item, _) in _rows)
        {
            if (!ShellMenuItemRules.IsShown(item)) continue;
            // A folder moved into the account's list counts as one of its folders: the block still starts after it.
            if (item is VirtualFolderMenuItem virtualFolder
                && IsInBlock(virtualFolder)
                && previous switch
                {
                    VirtualFolderMenuItem previousFolder => !IsInBlock(previousFolder),
                    IBaseFolderMenuItem or MailCategoryMenuItem => true,
                    _ => false
                })
                _separatorAbove.Add(item);
            previous = item;
        }
    }

    private static bool IsInBlock(VirtualFolderMenuItem item)
        => item.ParentMenuItem is not AccountMenuItem account
           || item.Definition.GetAccountState(account.AccountId) is not { IsInFolderList: true, IsHidden: false };

    private void Rebuild()
    {
        Unobserve();
        _rows.Clear();
        _separatorAbove.Clear();
        if (_menu is { } menu)
        {
            Observe(menu.Items);
            _rows.AddRange(WithoutGroupIndent(ShellMenuRowPresentation.Flatten(menu.Items)));
            MarkSeparators(menu.Items);
            MarkVirtualFolderBlock();
            if (menu.FooterItems is { } footer)
            {
                Observe(footer);
                _rows.AddRange(ShellMenuRowPresentation.Flatten(footer));
            }
            foreach (var (item, _) in _rows)
            {
                if (item is INotifyPropertyChanged notifying)
                {
                    notifying.PropertyChanged += ItemChanged;
                    _observedItems.Add(notifying);
                }
                // A tree account's children are two collections joined (no change events of their own): follow both.
                if (item is AccountMenuItem { IsTreeNode: true } treeAccount)
                {
                    Observe(treeAccount.SubMenuItems);
                    Observe(treeAccount.TreeItems);
                }
                else Observe(ShellMenuItemRules.Children(item));
            }
        }
        NotifyDataSetChanged();
    }

    /// <summary>Rows inside an account group keep the depth they have without the group (no extra indent on mobile).</summary>
    private static List<(IMenuItem Item, int Depth)> WithoutGroupIndent(List<(IMenuItem Item, int Depth)> rows)
    {
        var groups = new Stack<int>();
        for (int index = 0; index < rows.Count; index++)
        {
            var (item, depth) = rows[index];
            while (groups.Count > 0 && depth <= groups.Peek()) groups.Pop();
            rows[index] = (item, depth - groups.Count);
            if (item is AccountGroupMenuItem) groups.Push(depth);
        }
        return rows;
    }

    /// <summary>Account groups and combined groups: a tap expands or collapses them, never selects.</summary>
    public static bool IsGroup(IMenuItem item) => item is AccountGroupMenuItem or MergedAccountMenuItem;

    /// <summary>An account of the folder tree: a tap expands or collapses its folders, never selects.</summary>
    public static bool IsTreeAccount(IMenuItem item) => item is AccountMenuItem { IsTreeNode: true };

    /// <summary>Account rows without the address line (the compact account menu; always in the folder tree).</summary>
    public bool CompactAccounts { get; set; }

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

    public override int ItemCount => _rows.Count;

    // Calendar mode: the date picker and calendar check rows (Views/Calendar/CalendarPaneRows); 0 is the shell row.
    public override int GetItemViewType(int position)
        => position < _rows.Count ? Calendar.CalendarPaneRows.ViewTypeOf(_rows[position].Item) : 0;

    public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
    {
        if (viewType != 0)
        {
            var paneRow = Calendar.CalendarPaneRows.Create(parent.RequireContext(), viewType);
            paneRow.LayoutParameters = new RecyclerView.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            var paneHolder = new PaneHolder(paneRow);
            if (viewType == Calendar.CalendarPaneRows.CalendarType) paneRow.Click += (_, _) => { if (paneHolder.Item is { } item) Invoked?.Invoke(this, item); };
            return paneHolder;
        }
        var view = new WinoShellRowView(parent.RequireContext())
        {
            LayoutParameters = new RecyclerView.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        var holder = new RowHolder(view);
        view.Click += (_, _) => { if (view.Item is IMenuItem item) Invoked?.Invoke(this, item); };
        view.LongClick += (_, args) =>
        {
            args.Handled = view.Item is IMenuItem;
            if (view.Item is IMenuItem item) LongPressed?.Invoke(this, (item, view));
        };
        view.DisclosureToggled += (_, _) =>
        {
            if (view.Item is not IMenuItem item) return;
            // A group's chevron does what tapping the row does.
            if (IsGroup(item) || IsTreeAccount(item)) Invoked?.Invoke(this, item);
            else if (ShellMenuRowPresentation.HasChildren(item) && item is not IAccountMenuItem) item.IsExpanded = !item.IsExpanded;
        };
        return holder;
    }

    public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
    {
        if (holder is PaneHolder paneHolder && position < _rows.Count)
        {
            paneHolder.Item = _rows[position].Item;
            Calendar.CalendarPaneRows.Bind(paneHolder.ItemView, paneHolder.Item);
            return;
        }
        if (holder is not RowHolder rowHolder || position >= _rows.Count) return;
        var (item, depth) = _rows[position];
        var view = rowHolder.View;
        view.Item = item;
        var row = ShellMenuRowPresentation.Describe(item, depth, _pictures);
        switch (row.Kind)
        {
            // Material 3 keeps one primary create action per screen: New Contact is the filled item, New list a plain row.
            case ShellMenuRowKind.NewItem when item is NewAddressListMenuItem:
                view.ConfigureFolder(row.Glyph, row.Title);
                break;
            case ShellMenuRowKind.NewItem:
                view.ConfigureNewItem(row.Title, row.Glyph);
                break;
            case ShellMenuRowKind.Header:
                view.ConfigureHeader(row.Title);
                break;
            case ShellMenuRowKind.Folder when item is AccountGroupMenuItem group:
                view.ConfigureGroup(row.Glyph, row.Title, row.UnreadCount, row.IsExpanded,
                    WinoColors.AccountGroupColor(view.RequireContext(), row.ColorKey), group.AutomationName);
                break;
            case ShellMenuRowKind.Account when item is MergedAccountMenuItem:
                view.ConfigureGroup(row.Glyph, row.Title, row.IsExpanded == true ? 0 : row.UnreadCount, row.IsExpanded,
                    WinoColors.AccountGroupColor(view.RequireContext(), row.ColorKey));
                view.SetSync(row.ShowsSync, row.IsSyncIndeterminate, row.SyncValue);
                break;
            case ShellMenuRowKind.Account when row.AccountIcon is { } icon:
                bool treeAccount = IsTreeAccount(item);
                // An expanded tree account shows its counts on its folders. Both layouts follow "Compact account menu": name only, or name and address.
                view.ConfigureAccount(icon, row.Title, CompactAccounts ? null : row.Subtitle,
                    treeAccount && row.IsExpanded == true ? 0 : row.UnreadCount);
                if (treeAccount) view.SetAccountExpansion(row.IsExpanded == true);
                view.SetSync(row.ShowsSync, row.IsSyncIndeterminate, row.SyncValue);
                break;
            case ShellMenuRowKind.Folder when item is FixAccountIssuesMenuItem && row.Title.IndexOf('\n') is int split and > 0:
                // "Account credentials can not be verified.\nSelect here to fix it.": the action line must stay visible.
                view.ConfigureFolder(row.Glyph, row.Title[..split].Trim(), row.UnreadCount, row.Indent, row.IsExpanded);
                view.SetSupportingText(row.Title[(split + 1)..].Trim());
                break;
            default:
                view.ConfigureFolder(row.Glyph, row.Title, row.UnreadCount, row.Indent, row.IsExpanded);
                if (item is FolderMenuItem { HasTextColor: true } colored)
                    view.SetTitleChip(WinoColors.FromHexString(colored.Parameter.BackgroundColorHex), WinoColors.FromHexString(colored.Parameter.TextColorHex));
                else if (item is VirtualFolderMenuItem { HasColors: true } virtualFolder)
                    ApplyVirtualFolderColors(view, virtualFolder);
                break;
        }
        // Mail folders are denser than the other drawer items; so are account rows of both layouts with "Compact account menu" on.
        view.IsCompact = item is IBaseFolderMenuItem or MergedAccountMoreFolderMenuItem
            || (CompactAccounts && row.Kind == ShellMenuRowKind.Account && row.AccountIcon is not null && item is not MergedAccountMenuItem);
        view.IsRowSelected = row.IsHighlightable && ReferenceEquals(item, _selected);
        // The active-account bar marks the account of the selected folder; a selection outside that account (All contacts)
        // keeps it off, so one item reads as selected.
        view.ShowsIndicator = row.ShowsIndicator && (_selected is not IMenuItem selectedItem || IsWithin(selectedItem, item));
        view.IsActiveAccount = row.Kind == ShellMenuRowKind.Account && (view.IsRowSelected || row.ShowsIndicator || item is MergedAccountMenuItem { IsChildSelected: true });
        view.Enabled = row.IsEnabled && ShellMenuItemRules.IsInteractive(item);
        view.Alpha = row.IsEnabled ? 1f : 0.45f;
    }

    /// <summary>
    /// A virtual folder's colors (Windows VirtualFolderMenuTemplate): the name on its background chip, in its text color or,
    /// without one, in black or white for contrast with the background; a text color alone colors the plain name.
    /// </summary>
    private static void ApplyVirtualFolderColors(WinoShellRowView view, VirtualFolderMenuItem item)
    {
        var fill = WinoColors.FromHexString(item.BackgroundColorHex);
        var text = WinoColors.FromHexString(item.TextColorHex) ?? (fill is { } background ? WinoColors.ReadableText(background) : null);
        view.SetTitleChip(fill, text);
        if (item.HasTextColor) view.SetGlyphTint(text);
    }

    private static bool IsWithin(IMenuItem selected, IMenuItem ancestor)
    {
        for (var current = selected; current is not null; current = current.ParentMenuItem)
            if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    /// <summary>Draws the thin separator above rows that <see cref="HasSeparatorAbove"/> marks.</summary>
    public sealed class SeparatorDecoration : RecyclerView.ItemDecoration
    {
        private readonly ShellMenuAdapter _adapter;
        private readonly global::Android.Graphics.Paint _paint = new();
        private readonly int _gap;
        private readonly int _inset;

        public SeparatorDecoration(ShellMenuAdapter adapter, global::Android.Content.Context context)
        {
            _adapter = adapter;
            _paint.Color = WinoColors.CardStroke(context);
            _paint.StrokeWidth = Math.Max(1, WinoUnits.Dp(context, 1));
            _gap = WinoUnits.Dp(context, 9);
            _inset = WinoUnits.Dp(context, 28);
        }

        public override void GetItemOffsets(global::Android.Graphics.Rect outRect, View view, RecyclerView parent, RecyclerView.State state)
        {
            base.GetItemOffsets(outRect, view, parent, state);
            if (_adapter.HasSeparatorAbove(parent.GetChildAdapterPosition(view))) outRect.Top = _gap;
        }

        public override void OnDraw(global::Android.Graphics.Canvas c, RecyclerView parent, RecyclerView.State state)
        {
            for (int index = 0; index < parent.ChildCount; index++)
            {
                if (parent.GetChildAt(index) is not { } child || !_adapter.HasSeparatorAbove(parent.GetChildAdapterPosition(child))) continue;
                float y = child.Top - _gap / 2f;
                c.DrawLine(parent.PaddingLeft + _inset, y, parent.Width - parent.PaddingRight - _inset, y, _paint);
            }
        }
    }

    private sealed class PaneHolder(View view) : RecyclerView.ViewHolder(view)
    {
        public IMenuItem? Item { get; set; }
    }

    private sealed class RowHolder(WinoShellRowView view) : RecyclerView.ViewHolder(view)
    {
        public WinoShellRowView View { get; } = view;
    }
}

using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Settings;
using Wino.Mail.Controls.Linux.Shell;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// The Settings window's page list: exactly what <see cref="ISettingsCatalog"/> returns, grouped, or its search results
/// while the search entry has text. A page row navigates on selection, which is what keyboard arrows and accessibility
/// clients produce; programmatic selection never raises <see cref="PageSelected"/>. While searching, the settings of each
/// account (Windows' account search results) follow the catalog's results; choosing one raises <see cref="RouteSelected"/>.
/// </summary>
internal sealed class SettingsSidebarView : IDisposable
{
    private readonly ISettingsCatalog _catalog;
    private readonly Gtk.ListBox _list = Gtk.ListBox.New();
    private readonly WinoSearchField _searchField = new(Translator.SearchBar_SearchButton);
    private readonly Gtk.SearchEntry _search;
    private readonly List<(SettingsCatalogEntry Entry, Gtk.ListBoxRow Row)> _rows = [];
    private readonly List<(SettingsNavigationRoute Route, Gtk.ListBoxRow Row)> _routes = [];
    private readonly List<IDisposable> _subscriptions = [];
    private WinoPage? _selected;
    private int _searchGeneration;
    private Gtk.ListBoxRow? _justSelected;
    private bool _applying;

    public SettingsSidebarView(ISettingsCatalog catalog)
    {
        _catalog = catalog;

        _list.AddCssClass("navigation-sidebar");
        _list.SetSelectionMode(Gtk.SelectionMode.Single);
        var list = _list;
        _subscriptions.Add(GtkSignals.Connect<Gtk.ListBox, Gtk.ListBox.RowSelectedSignalArgs>(
            h => list.OnRowSelected += h, h => list.OnRowSelected -= h, (_, args) => RowSelected(args.Row)));
        _subscriptions.Add(GtkSignals.Connect<Gtk.ListBox, Gtk.ListBox.RowActivatedSignalArgs>(
            h => list.OnRowActivated += h, h => list.OnRowActivated -= h, (_, args) => RowActivated(args.Row)));

        _search = _searchField.Entry;
        _search.SetPlaceholderText(Translator.SearchBarPlaceholder);
        WinoA11y.Label(_search, Translator.SearchBarPlaceholder);
        _searchField.SetLabels(Translator.SearchBar_SearchButton, Translator.SearchBar_Filters, Translator.SearchBar_LocalTooltip, Translator.SearchBar_OnlineTooltip, Translator.SearchBar_SmartTooltip);
        _searchField.SearchClicked += Reload;
        _searchField.Root.SetHexpand(true);
        var search = _search;
        _subscriptions.Add(GtkSignals.Connect<Gtk.SearchEntry>(h => search.OnSearchChanged += h, h => search.OnSearchChanged -= h, (_, _) => Reload()));
        _subscriptions.Add(GtkSignals.Connect<Gtk.SearchEntry>(h => search.OnStopSearch += h, h => search.OnStopSearch -= h, (_, _) =>
        {
            if (!string.IsNullOrEmpty(search.GetText())) search.SetText(string.Empty);
        }));

        var searchBar = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        searchBar.SetMarginStart(12);
        searchBar.SetMarginEnd(12);
        searchBar.SetMarginBottom(6);
        searchBar.Append(_searchField.Root);

        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroll.SetVexpand(true);
        scroll.SetChild(_list);

        var header = Adw.HeaderBar.New();
        header.SetTitleWidget(Adw.WindowTitle.New(Translator.MenuSettings, string.Empty));
        var root = Adw.ToolbarView.New();
        root.AddTopBar(header);
        root.AddTopBar(searchBar);
        root.SetContent(scroll);
        Root = root;

        Reload();
    }

    public Gtk.Widget Root { get; }

    /// <summary>A page the user selected. Not raised for <see cref="Select"/> or a rebuild.</summary>
    public event Action<WinoPage>? PageSelected;

    /// <summary>
    /// The row of the page that is already selected was clicked or got Enter: GTK raises no selection for it, so this is
    /// the only way back to that page from its sub-pages or, in the narrow layout, from the list.
    /// </summary>
    public event Action<WinoPage>? SelectedPageActivated;

    /// <summary>An account result the user selected: the route through Manage accounts and the account page to the setting.</summary>
    public event Action<SettingsNavigationRoute>? RouteSelected;

    /// <summary>The account results for a query, set by the presenter; null shows the catalog's results only.</summary>
    public Func<string, Task<SettingsSearchEntry[]>>? AccountSearch { get; set; }

    public SettingsCatalogEntry[] Entries => [.. _rows.Select(row => row.Entry)];

    public string[] RouteTitles => [.. _routes.Select(route => route.Route.Destination.PageTitle)];

    public string SearchText
    {
        get => _search.GetText();
        set => _search.SetText(value);
    }

    /// <summary>Re-reads the catalog (language, entitlement, search text) and keeps the selected page.</summary>
    public void Reload()
    {
        _applying = true;
        try
        {
            _list.RemoveAll();
            _rows.Clear();
            _routes.Clear();
            var query = _search.GetText();
            var generation = ++_searchGeneration;
            if (!string.IsNullOrWhiteSpace(query) && AccountSearch is { } accountSearch) _ = AppendAccountResultsAsync(accountSearch, query.Trim(), generation);
            var entries = string.IsNullOrWhiteSpace(query) ? _catalog.GetEntries() : _catalog.Search(query.Trim());
            foreach (var entry in entries)
            {
                var row = entry.IsHeader ? CreateHeader(entry) : CreatePageRow(entry);
                _list.Append(row);
                _rows.Add((entry, row));
            }
            ApplySelection();
        }
        finally { _applying = false; }
    }

    /// <summary>Highlights <paramref name="page"/> without raising <see cref="PageSelected"/>; null clears.</summary>
    public void Select(WinoPage? page)
    {
        _selected = page;
        _applying = true;
        try { ApplySelection(); }
        finally { _applying = false; }
    }

    public void FocusSearch() => _search.GrabFocus();

    private async Task AppendAccountResultsAsync(Func<string, Task<SettingsSearchEntry[]>> search, string query, int generation)
    {
        SettingsSearchEntry[] items;
        try { items = await search(query); }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Settings account search failed.");
            return;
        }
        MainLoop.Post(() =>
        {
            if (generation != _searchGeneration) return;
            foreach (var item in items)
            {
                if (item.NavigationRoute is not { Steps.Count: > 0 } route) continue;
                var row = CreatePageRow(new SettingsCatalogEntry(item.Title, null, item.Icon, item.Description));
                _list.Append(row);
                _routes.Add((route, row));
            }
        });
    }

    /// <summary>The selected row, or the list before a page is shown; never the search entry, so no key typed while the window opens lands in it.</summary>
    public Gtk.Widget FocusTarget => _list.GetSelectedRow() as Gtk.Widget ?? _list;


    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _searchField.Dispose();
        PageSelected = null;
        SelectedPageActivated = null;
        RouteSelected = null;
        AccountSearch = null;
    }

    private void ApplySelection()
    {
        foreach (var (entry, row) in _rows)
        {
            if (_selected is { } page && entry.Page == page)
            {
                _list.SelectRow(row);
                return;
            }
        }
        _list.UnselectAll();
    }

    private void RowSelected(Gtk.ListBoxRow? row)
    {
        // Before the presenter shows a page nothing is selected, and GTK selects the row keyboard focus lands on.
        if (_applying || row is null || _selected is null) return;
        foreach (var (route, candidate) in _routes)
        {
            if (!ReferenceEquals(candidate, row)) continue;
            _justSelected = row;
            MainLoop.Post(() => _justSelected = null);
            RouteSelected?.Invoke(route);
            return;
        }
        foreach (var (entry, candidate) in _rows)
        {
            if (!ReferenceEquals(candidate, row) || entry.Page is not { } page) continue;
            _selected = page;
            // The click that selects a row also activates it; that activation is not a second request.
            _justSelected = row;
            MainLoop.Post(() => _justSelected = null);
            PageSelected?.Invoke(page);
            return;
        }
    }

    private void RowActivated(Gtk.ListBoxRow row)
    {
        if (_applying || ReferenceEquals(row, _justSelected) || _selected is not { } selected) return;
        foreach (var (entry, candidate) in _rows)
        {
            if (ReferenceEquals(candidate, row) && entry.Page == selected) SelectedPageActivated?.Invoke(selected);
        }
    }

    private static Gtk.ListBoxRow CreateHeader(SettingsCatalogEntry entry)
    {
        var label = Gtk.Label.New(entry.Title);
        label.SetXalign(0);
        label.AddCssClass("heading");
        label.AddCssClass("dim-label");
        label.SetMarginTop(12);
        label.SetMarginStart(6);
        label.SetEllipsize(Pango.EllipsizeMode.End);
        var row = Gtk.ListBoxRow.New();
        row.SetChild(label);
        row.SetSelectable(false);
        row.SetActivatable(false);
        row.SetCanFocus(false);
        WinoA11y.Label(row, entry.Title);
        return row;
    }

    private static Gtk.ListBoxRow CreatePageRow(SettingsCatalogEntry entry)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        box.Append(new WinoIcon(entry.Icon, 16).Root);
        var label = Gtk.Label.New(entry.Title);
        label.SetXalign(0);
        label.SetHexpand(true);
        label.SetEllipsize(Pango.EllipsizeMode.End);
        box.Append(label);
        var row = Gtk.ListBoxRow.New();
        row.SetChild(box);
        if (!string.IsNullOrWhiteSpace(entry.Description)) row.SetTooltipText(entry.Description);
        WinoA11y.Label(row, entry.Title);
        return row;
    }
}

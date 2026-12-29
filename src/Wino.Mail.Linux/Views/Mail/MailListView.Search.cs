using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.Controls.Linux.MailList;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Search;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// Searching the mail list (port of macOS <c>MailListPageViewController.Search</c>): the header entry is the query and
/// its pills choose where to look, the scope bar above the list holds the scope and the filters in use, and the online
/// panel under the list offers a server search when the local one ran. A search always goes through
/// <see cref="MailListPageViewModel.SearchAsync(string, SearchBarReach, CancellationToken)"/>.
/// </summary>
internal sealed partial class MailListView : IShellSearchTarget
{
    private readonly CancellationTokenSource _searchCancellation = new();
    private WinoSearchScopeBar? _scopeBar;
    private Gtk.Button? _onlinePanel;
    private string _searchText = string.Empty;

    private static string[] ScopeTitles => [Translator.SearchBar_CurrentFolder, Translator.SearchBar_ScopeSubfolders, Translator.SearchBar_AllFolders];

    private bool IsSearchActive => !string.IsNullOrWhiteSpace(_searchText) || ViewModel.IsInSearchMode || ViewModel.ActiveSearchFilterCount > 0;

    partial void SetUpSearch()
    {
        var bar = new WinoSearchScopeBar(Translator.SearchBar_SearchIn, Translator.Buttons_Done);
        bar.Root.SetVisible(false);
        bar.SetScopes(ScopeTitles, MailListPageViewModel.SearchScopes.IndexOf(ViewModel.SearchScope));
        _scopeBar = bar;
        Bindings.Own(bar);

        var self = _self;
        bar.ScopeChanged += index => self.Value?.ChangeScope(index);
        bar.DoneClicked += () => self.Value?.Observe(self.Value.DoneAsync());
        bar.TagRemoved += tag => self.Value?.Observe(self.Value.RemoveTagAsync(tag));
        bar.ClearAllClicked += () => self.Value?.ClearAllFilters();
        Bindings.Own(new ActionDisposable(() =>
        {
            _searchCancellation.Cancel();
            _searchCancellation.Dispose();
        }));

        var panel = Gtk.Button.New();
        panel.AddCssClass("flat");
        panel.AddCssClass(WinoCssClass.OnlineSearchPanel);
        var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        var glyph = WinoIcons.Label(WinoIconGlyph.Find, 18);
        glyph.AddCssClass("accent");
        glyph.SetValign(Gtk.Align.Center);
        var lines = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        var line1 = Gtk.Label.New(Translator.OnlineSearchTry_Line1);
        line1.AddCssClass("heading");
        line1.SetXalign(0);
        line1.SetWrap(true);
        var line2 = Gtk.Label.New(Translator.OnlineSearchTry_Line2);
        line2.AddCssClass("caption");
        line2.AddCssClass("dim-label");
        line2.SetXalign(0);
        line2.SetWrap(true);
        lines.Append(line1);
        lines.Append(line2);
        content.Append(glyph);
        content.Append(lines);
        panel.SetChild(content);
        panel.SetVisible(false);
        WinoA11y.Label(panel, $"{Translator.OnlineSearchTry_Line1} {Translator.OnlineSearchTry_Line2}");
        Bindings.Own(GtkSignals.OnClicked(panel, () => self.Value?.Observe(self.Value.RunOnlineSearchAsync())));
        _onlinePanel = panel;

        HeaderSlot.Append(bar.Root);
        FooterSlot.Append(panel);
        SetUpSmartSearch();

        Bind.Bind(nameof(MailListPageViewModel.IsOnlineSearchButtonVisible), static vm => vm.IsOnlineSearchButtonVisible, panel.SetVisible);
        Bind.Bind(nameof(MailListPageViewModel.IsInSearchMode), static vm => vm.IsInSearchMode, _ => UpdateScopeBar());
        Bind.Bind(nameof(MailListPageViewModel.SearchFilters), static vm => vm.SearchFilters, _ => UpdateScopeBar());
        Bind.Bind(nameof(MailListPageViewModel.SearchScope), static vm => vm.SearchScope,
            scope => _scopeBar?.SetScopes(ScopeTitles, MailListPageViewModel.SearchScopes.IndexOf(scope)));
        Bind.Bind(nameof(MailListPageViewModel.AreSearchResultsOnline), static vm => vm.AreSearchResultsOnline, _ => UpdateScopeBar());
        Bind.Bind(nameof(MailListPageViewModel.IsEmpty), static vm => vm.IsEmpty, _ => UpdateScopeBar());
        Bind.Bind(nameof(MailListPageViewModel.SearchQuery), static vm => vm.SearchQuery, ShowSearchQuery);
        ViewModel.SearchReplaced += SearchReplacedOutside;
        Bindings.Own(new ActionDisposable(() => ViewModel.SearchReplaced -= SearchReplacedOutside));
        Applied += _ => UpdateScopeStatus();
    }

    public Task SearchTextChangedAsync(string text)
    {
        _searchText = text ?? string.Empty;
        ViewModel.SearchQuery = _searchText;
        RunOnUI(UpdateScopeBar);
        if (!string.IsNullOrWhiteSpace(_searchText)) return Task.CompletedTask;

        // Clearing the text keeps a filtered search on screen; it now runs on the filters alone.
        ViewModel.IsOnlineSearchButtonVisible = false;
        return RunSearchOrCloseAsync(string.Empty);
    }

    public Task SearchSubmittedAsync(string text)
    {
        _searchText = text ?? string.Empty;
        RunOnUI(UpdateScopeBar);
        return RunSearchOrCloseAsync(_searchText);
    }

    public async Task SearchClearedAsync()
    {
        _searchText = string.Empty;
        await ViewModel.ClearSearchAsync();
        RunOnUI(() =>
        {
            SetSearchReach(SearchBarReach.DownloadedOnly);
            UpdateScopeBar();
        });
    }

    /// <summary>Windows <c>ApplySearchFilterEditorAsync</c>: the editor's keywords become the search text.</summary>
    internal Task ApplySearchFilterEditorAsync()
    {
        var editor = ViewModel.SearchFilterEditor;
        var keywords = (editor.Keywords ?? string.Empty).Trim();
        ViewModel.SearchScope = editor.Scope;
        // A question takes no filters.
        if (_reach == SearchBarReach.Smart) SetSearchReach(SearchBarReach.DownloadedOnly);
        ViewModel.SearchFilters = editor.ToFilters();
        _searchText = keywords;
        ViewModel.SearchQuery = keywords;
        _navigation.Shell?.SetSearchText(keywords);
        UpdateScopeBar();
        return RunSearchOrCloseAsync(keywords);
    }

    /// <summary>A query set outside the entry (the <c>MailSearchRequested</c> message, the filter editor) shows in the header entry.</summary>
    private void ShowSearchQuery(string? query)
    {
        var text = query ?? string.Empty;
        if (!string.Equals(text.Trim(), _searchText.Trim(), StringComparison.Ordinal))
        {
            _searchText = text;
            UpdateScopeBar();
        }
        _navigation.Shell?.SetSearchText(text);
    }

    private void SearchReplacedOutside(object? sender, EventArgs args) => SetSearchReach(ViewModel.CurrentSearchReach);

    private void ChangeScope(int index)
    {
        var scopes = MailListPageViewModel.SearchScopes;
        if (index < 0 || index >= scopes.Length || scopes[index] == ViewModel.SearchScope) return;
        ViewModel.SearchScope = scopes[index];
        Observe(RerunSearchAsync());
    }

    /// <summary>Windows <c>SearchFilterClearAllClicked</c>.</summary>
    private void ClearAllFilters()
    {
        ViewModel.SearchFilters = MailSearchFilters.Empty;
        UpdateScopeBar();
        Observe(RerunSearchAsync());
    }

    private async Task DoneAsync()
    {
        await SearchClearedAsync();
        RunOnUI(() => _navigation.Shell?.SetSearchText(string.Empty));
    }

    private void UpdateScopeBar()
    {
        if (IsReleased || _scopeBar is not { } bar) return;
        // A question covers the whole mailbox: it has no scope and no filters, and its card says what it found.
        var active = IsSearchActive && !ViewModel.IsSmartSearch && (_reach != SearchBarReach.Smart || ViewModel.IsInSearchMode);
        bar.Root.SetVisible(active);
        if (!active) return;
        UpdateScopeStatus();
        bar.SetScopeVisible(ShowsSearchReach && _reach != SearchBarReach.Smart);

        var tags = MailSearchFilterChip.From(ViewModel.SearchFilters ?? MailSearchFilters.Empty)
            .Select(static chip => new WinoSearchTag((int)chip.Kind, chip.Text, chip.RemoveText)).ToList();
        AppendAdvancedSearchTags(tags);
        bar.SetTags([.. tags], Translator.SearchBar_ClearAllFilters, ViewModel.ActiveSearchFilterCount > 0);
    }

    private void UpdateScopeStatus()
    {
        if (IsReleased || _scopeBar is not { } bar || !bar.Root.GetVisible()) return;
        bar.SetStatus(!ViewModel.IsInSearchMode ? string.Empty
            : $"{(ViewModel.AreSearchResultsOnline ? Translator.SettingsAppPreferences_SearchMode_Online : Translator.SettingsAppPreferences_SearchMode_Local)} · {ViewModel.MailCollection.Count}");
    }

    private Task RemoveTagAsync(WinoSearchTag tag)
    {
        if (IsAdvancedSearchTag(tag)) return RemoveAdvancedSearchTagAsync(tag);
        ViewModel.SearchFilters = MailSearchFilterChip.Remove(ViewModel.SearchFilters ?? MailSearchFilters.Empty, (MailSearchFilterKind)tag.Tag);
        UpdateScopeBar();
        return RerunSearchAsync();
    }

    private Task RerunSearchAsync() => RunSearchOrCloseAsync(_searchText, FilterReach);

    private Task RunOnlineSearchAsync()
    {
        SetSearchReach(SearchBarReach.IncludeServer);
        return RunSearchOrCloseAsync(_searchText);
    }

    /// <summary>Searches again, or returns to the folder when neither a query nor a filter is left.</summary>
    private async Task RunSearchOrCloseAsync(string query, SearchBarReach? reach = null)
    {
        if (!string.IsNullOrWhiteSpace(query) || ViewModel.ActiveSearchFilterCount > 0)
        {
            await RunMailSearchAsync(query, reach);
            return;
        }
        await ViewModel.ClearSearchAsync();
        RunOnUI(UpdateScopeBar);
    }

    private async Task RunMailSearchAsync(string query, SearchBarReach? requested)
    {
        var reach = SearchBarReach.DownloadedOnly;
        await Dispatcher.ExecuteOnUIThread(() => reach = requested ?? (string.IsNullOrWhiteSpace(query) ? FilterReach : _reach));
        if (IsReleased) return;
        await ViewModel.SearchAsync(query, reach, _searchCancellation.Token);
        RunOnUI(UpdateScopeBar);
    }

#if DEBUG
    internal WinoSearchScopeBar? DebugScopeBar => _scopeBar;

    internal string DebugSearchText => _searchText;

    internal bool DebugOnlinePanelVisible => _onlinePanel?.GetVisible() == true;

    internal void DebugChangeScope(int index) => ChangeScope(index);

    internal void DebugClearAll() => ClearAllFilters();

    internal Task DebugRemoveTagAsync(WinoSearchTag tag) => RemoveTagAsync(tag);

    internal Task DebugRunOnlineSearchAsync() => RunOnlineSearchAsync();

    internal Task DebugRerunSearchAsync() => RerunSearchAsync();

    internal Task DebugDoneAsync() => DoneAsync();
#endif
}

using System.Globalization;
using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.Controls.AppKit.MailList;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Search;

namespace Wino.Mail.MacOS.Views.Mail;

public sealed partial class MailListPageViewController : IShellSearchTarget
{
    private WinoSearchScopeBar _scopeBar = null!;
    private string _searchText = string.Empty;
    private MailListSearchFilterPopover? _filterPopover;
    private readonly CancellationTokenSource _searchCancellation = new();
    private bool _scopeBarUpdatePending;

    private NSView BuildScopeBar()
    {
        _scopeBar = new WinoSearchScopeBar { Hidden = true };
        _scopeBar.SetScopes([Translator.SearchBar_CurrentFolder, Translator.SearchBar_ScopeSubfolders, Translator.SearchBar_AllFolders], 0);
        _scopeBar.ScopeChanged += (_, index) =>
        {
            var scopes = MailListPageViewModel.SearchScopes;
            if (index < 0 || index >= scopes.Length || scopes[index] == ViewModel.SearchScope) return;
            ViewModel.SearchScope = scopes[index];
            Observe(RerunSearchAsync());
        };
        _scopeBar.DoneClicked += (_, _) => CloseSearch();
        _scopeBar.TagRemoved += (_, tag) => Observe(RemoveTagAsync(tag));
        _scopeBar.ClearAllClicked += (_, _) => Observe(ClearTagsAsync());
        return _scopeBar;
    }

    private void BindSearch()
    {
        BindSmartSearch();
        Bind(nameof(ViewModel.IsInSearchMode), vm => vm.IsInSearchMode, _ => UpdateScopeBar());
        Bind(nameof(ViewModel.SearchFilters), vm => vm.SearchFilters, _ => UpdateScopeBar());
        Bind(nameof(ViewModel.SearchScope), vm => vm.SearchScope, scope => _scopeBar.SetScopes(
            [Translator.SearchBar_CurrentFolder, Translator.SearchBar_ScopeSubfolders, Translator.SearchBar_AllFolders], MailListPageViewModel.SearchScopes.IndexOf(scope)));
        Bind(nameof(ViewModel.AreSearchResultsOnline), vm => vm.AreSearchResultsOnline, _ => UpdateScopeBar());
        Bind(nameof(ViewModel.IsEmpty), vm => vm.IsEmpty, _ => UpdateScopeBar());
        Bind(nameof(ViewModel.SearchQuery), vm => vm.SearchQuery, ShowSearchQuery);
        ViewModel.SearchReplaced += SearchReplacedOutside;
        Bindings.Own(new ActionDisposable(() => ViewModel.SearchReplaced -= SearchReplacedOutside));
        ViewModel.AdvancedSearchChips.CollectionChanged += AdvancedSearchChipsChanged;
        Bindings.Own(new ActionDisposable(() => ViewModel.AdvancedSearchChips.CollectionChanged -= AdvancedSearchChipsChanged));
    }

    /// <summary>The ViewModel republishes its chips one by one; the scope bar rebuilds once per run-loop turn.</summary>
    private void AdvancedSearchChipsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
    {
        if (_scopeBarUpdatePending) return;
        _scopeBarUpdatePending = true;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            _scopeBarUpdatePending = false;
            if (!_released) UpdateScopeBar();
        });
    }

    /// <summary>A search started outside the field (voice control) sets the ViewModel's query; the toolbar field shows it.</summary>
    private void ShowSearchQuery(string? query)
    {
        var text = query ?? string.Empty;
        if (!string.Equals(text.Trim(), _searchText.Trim(), StringComparison.Ordinal))
        {
            _searchText = text;
            UpdateScopeBar();
        }
        _navigation.Shell?.ShowSearchText(text);
    }

    private void SearchReplacedOutside(object? sender, EventArgs args) => SetReach(ViewModel.CurrentSearchReach);

    private bool IsSearchActive => !string.IsNullOrWhiteSpace(_searchText) || ViewModel.IsInSearchMode || ViewModel.ActiveSearchFilterCount > 0;

    private void UpdateScopeBar()
    {
        RaiseSearchReachStateChanged();
        // A question covers the whole mailbox: there is no scope and no filter to show.
        _scopeBar.Hidden = !IsSearchActive || ViewModel.IsSmartSearch || (_reach == SearchBarReach.Smart && !ViewModel.IsInSearchMode);
        if (_scopeBar.Hidden) return;
        _scopeBar.ShowsScope = ViewModel.IsSearchScopeSelectable;
        _scopeBar.Status = ViewModel.IsInSearchMode
            ? $"{(ViewModel.AreSearchResultsOnline ? Translator.SettingsAppPreferences_SearchMode_Online : Translator.SettingsAppPreferences_SearchMode_Local)} · {ViewModel.MailCollection.Count}"
            : string.Empty;

        var tags = MailSearchFilterChip.From(ViewModel.SearchFilters ?? MailSearchFilters.Empty)
            .Select(static chip => new WinoSearchTag(chip.Kind, chip.Text, string.Format(CultureInfo.CurrentCulture, Translator.SearchBar_RemoveFilter, chip.Text)))
            // What Advanced Search understood in the typed query; removing one searches again without its part.
            .Concat(ViewModel.AdvancedSearchChips.Select(static chip => new WinoSearchTag(chip, chip.Label, string.Format(CultureInfo.CurrentCulture, Translator.AdvancedSearch_RemoveChip, chip.Label))))
            .ToList();
        _scopeBar.SetTags(tags);
    }

    private Task RemoveTagAsync(WinoSearchTag tag)
    {
        if (tag.Tag is AdvancedSearchChip advanced) return RemoveAdvancedSearchChipAsync(advanced);
        if (tag.Tag is not MailSearchFilterKind kind) return Task.CompletedTask;
        ViewModel.SearchFilters = MailSearchFilterChip.Remove(ViewModel.SearchFilters ?? MailSearchFilters.Empty, kind);
        return RerunSearchAsync();
    }

    /// <summary>Removes every tag on screen: the filters and what Advanced Search understood in the query.</summary>
    private Task ClearTagsAsync()
    {
        ViewModel.SearchFilters = MailSearchFilters.Empty;
        while (ViewModel.AdvancedSearchChips.FirstOrDefault() is { } chip)
        {
            var query = ViewModel.GetQueryWithoutAdvancedSearchChip(chip);
            if (string.Equals(query, _searchText, StringComparison.Ordinal)) break;
            _searchText = query;
            ViewModel.SearchQuery = query;
        }
        _navigation.Shell?.SetSearchText(_searchText);
        return RerunSearchAsync();
    }

    /// <summary>Windows AdvancedSearchChipRemoveClicked: the query without the chip's part becomes the search box text.</summary>
    private Task RemoveAdvancedSearchChipAsync(AdvancedSearchChip chip)
    {
        var query = ViewModel.GetQueryWithoutAdvancedSearchChip(chip);
        _searchText = query;
        ViewModel.SearchQuery = query;
        _navigation.Shell?.SetSearchText(query);
        UpdateScopeBar();
        return RunSearchOrCloseAsync(query);
    }

    public Task SearchTextChangedAsync(string text)
    {
        _searchText = text ?? string.Empty;
        ViewModel.SearchQuery = _searchText;
        OnUI(UpdateScopeBar);
        if (!string.IsNullOrWhiteSpace(_searchText)) return Task.CompletedTask;

        // Clearing the text keeps a filtered search on screen; it now runs on the filters alone.
        ViewModel.IsOnlineSearchButtonVisible = false;
        return RunSearchOrCloseAsync(string.Empty);
    }

    public Task SearchSubmittedAsync(string text)
    {
        _searchText = text ?? string.Empty;
        OnUI(UpdateScopeBar);
        return RunSearchOrCloseAsync(_searchText);
    }

    public async Task SearchClearedAsync()
    {
        _searchText = string.Empty;
        await ViewModel.ClearSearchAsync();
        OnUI(UpdateScopeBar);
    }

    /// <summary>Closes the search on screen and empties the toolbar field, also while the field has the focus.</summary>
    private void CloseSearch()
    {
        _navigation.Shell?.SetSearchText(string.Empty);
        Observe(SearchClearedAsync());
    }

    private Task RerunSearchAsync() => RunSearchOrCloseAsync(_searchText);

    // ---- Search filter editor (Windows SearchFilterFlyout) ----

    /// <summary>Opens the filter editor under <paramref name="anchor"/>, loaded with the current search.</summary>
    public void ShowSearchFilters(NSView anchor)
    {
        if (_released || anchor.Window is null) return;
        CloseSearchFilters();
        ViewModel.SearchFilterEditor.Load(ViewModel.SearchScope, _searchText, ViewModel.SearchFilters ?? MailSearchFilters.Empty, _reach != SearchBarReach.IncludeServer);
        var popover = new MailListSearchFilterPopover(ViewModel.SearchFilterEditor, () => Observe(ApplySearchFiltersAsync()), ViewModel.IsSearchScopeSelectable);
        // Released once it closes, outside the popover's own close callback.
        popover.Closed += (_, _) => NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            if (ReferenceEquals(_filterPopover, popover)) CloseSearchFilters();
        });
        _filterPopover = popover;
        popover.Show(anchor);
    }

    private void CloseSearchFilters()
    {
        _filterPopover?.Dispose();
        _filterPopover = null;
    }

    /// <summary>Windows ApplySearchFilterEditorAsync: the keywords become the search box text.</summary>
    private Task ApplySearchFiltersAsync()
    {
        var editor = ViewModel.SearchFilterEditor;
        var keywords = (editor.Keywords ?? string.Empty).Trim();
        ViewModel.SearchScope = editor.Scope;
        ViewModel.SearchFilters = editor.ToFilters();
        _searchText = keywords;
        ViewModel.SearchQuery = keywords;
        _navigation.Shell?.SetSearchText(keywords);
        UpdateScopeBar();
        return RunSearchOrCloseAsync(keywords);
    }

    private async Task RunOnlineSearchAsync()
    {
        await Dispatcher.ExecuteOnUIThread(() => SetReach(SearchBarReach.IncludeServer));
        await RunSearchOrCloseAsync(_searchText);
    }

    /// <summary>Searches again, or returns to the folder when neither a query nor a filter is left.</summary>
    private async Task RunSearchOrCloseAsync(string query)
    {
        if (!string.IsNullOrWhiteSpace(query) || ViewModel.ActiveSearchFilterCount > 0)
        {
            await RunMailSearchAsync(query);
            return;
        }
        await ViewModel.ClearSearchAsync();
        OnUI(UpdateScopeBar);
    }

    private async Task RunMailSearchAsync(string query)
    {
        var reach = SearchBarReach.DownloadedOnly;
        await Dispatcher.ExecuteOnUIThread(() => reach = ViewModel.IsSearchScopeSelectable ? _reach : SearchBarReach.DownloadedOnly);
        if (_released) return;
        await ViewModel.SearchAsync(query, reach, _searchCancellation.Token);
        OnUI(UpdateScopeBar);
    }
}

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
        _scopeBar = new WinoSearchScopeBar(Translator.SettingsAppPreferences_SearchMode_Local, Translator.SettingsAppPreferences_SearchMode_Online, Translator.Buttons_Done)
        {
            Hidden = true,
            FiltersTitle = Translator.SearchBar_Filters
        };
        _scopeBar.SetScopes([Translator.SearchBar_CurrentFolder, Translator.SearchBar_ScopeSubfolders, Translator.SearchBar_AllFolders], 0);
        _scopeBar.IsOnline = IsDefaultSearchOnline;
        _scopeBar.ReachChanged += (_, _) => Observe(RerunSearchAsync());
        _scopeBar.ScopeChanged += (_, index) =>
        {
            var scopes = MailListPageViewModel.SearchScopes;
            if (index < 0 || index >= scopes.Length || scopes[index] == ViewModel.SearchScope) return;
            ViewModel.SearchScope = scopes[index];
            Observe(RerunSearchAsync());
        };
        _scopeBar.DoneClicked += (_, _) => Observe(SearchClearedAsync());
        _scopeBar.ChipClicked += (_, chip) => Observe(ToggleChipAsync(chip));
        _scopeBar.FiltersClicked += (sender, _) => ShowSearchFilters(sender as NSView ?? _scopeBar);
        return _scopeBar;
    }

    private void BindSearch()
    {
        Bind(nameof(ViewModel.IsInSearchMode), vm => vm.IsInSearchMode, _ => UpdateScopeBar());
        Bind(nameof(ViewModel.SearchFilters), vm => vm.SearchFilters, _ => UpdateScopeBar());
        Bind(nameof(ViewModel.SearchScope), vm => vm.SearchScope, scope => _scopeBar.SetScopes(
            [Translator.SearchBar_CurrentFolder, Translator.SearchBar_ScopeSubfolders, Translator.SearchBar_AllFolders], MailListPageViewModel.SearchScopes.IndexOf(scope)));
        Bind(nameof(ViewModel.AreSearchResultsOnline), vm => vm.AreSearchResultsOnline, _ => UpdateScopeBar());
        Bind(nameof(ViewModel.IsEmpty), vm => vm.IsEmpty, _ => UpdateScopeBar());
        Bind(nameof(ViewModel.SearchQuery), vm => vm.SearchQuery, ShowSearchQuery);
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

    /// <summary>Where a new search starts (Windows ApplyDefaultSearchMode); changing the reach during a search still wins.</summary>
    private bool IsDefaultSearchOnline => _preferences.DefaultSearchMode == SearchMode.Online;

    private bool IsSearchActive => !string.IsNullOrWhiteSpace(_searchText) || ViewModel.IsInSearchMode || ViewModel.ActiveSearchFilterCount > 0;

    private void UpdateScopeBar()
    {
        _scopeBar.Hidden = !IsSearchActive;
        if (_scopeBar.Hidden) return;
        _scopeBar.ShowsReachAndScope = ViewModel.IsSearchScopeSelectable;
        _scopeBar.Status = ViewModel.IsInSearchMode
            ? $"{(ViewModel.AreSearchResultsOnline ? Translator.SettingsAppPreferences_SearchMode_Online : Translator.SettingsAppPreferences_SearchMode_Local)} · {ViewModel.MailCollection.Count}"
            : string.Empty;

        var filters = ViewModel.SearchFilters ?? MailSearchFilters.Empty;
        var chips = new List<WinoSearchChip>();
        // Value filters are removable tokens; "Read" is one too, since the Unread toggle below cannot show it.
        foreach (var chip in MailSearchFilterChip.From(filters))
        {
            if (chip.Kind is MailSearchFilterKind.Sender or MailSearchFilterKind.Subject or MailSearchFilterKind.Date
                || (chip.Kind == MailSearchFilterKind.ReadStatus && filters.ReadStatus == MailReadStatusFilter.Read))
                chips.Add(new WinoSearchChip(chip.Kind, chip.Text, null, true, true));
        }
        // What Advanced Search understood in the typed query; removing one searches again without its part.
        foreach (var chip in ViewModel.AdvancedSearchChips)
            chips.Add(new WinoSearchChip(chip, chip.Label, null, IsActive: true, IsRemovable: true));
        chips.Add(new WinoSearchChip(MailSearchFilterKind.ReadStatus, Translator.SearchBar_Unread, null, filters.ReadStatus == MailReadStatusFilter.Unread));
        chips.Add(new WinoSearchChip(MailSearchFilterKind.Attachments, Translator.SearchBar_HasAttachments, null, filters.HasAttachments));
        chips.Add(new WinoSearchChip(MailSearchFilterKind.Flagged, Translator.SearchBar_Flagged, null, filters.IsFlagged));
        _scopeBar.ActiveFilterCount = ViewModel.ActiveSearchFilterCount;
        _scopeBar.SetChips(chips);
    }

    private async Task ToggleChipAsync(WinoSearchChip chip)
    {
        if (chip.Tag is AdvancedSearchChip advanced)
        {
            await RemoveAdvancedSearchChipAsync(advanced);
            return;
        }
        if (chip.Tag is not MailSearchFilterKind kind) return;
        var filters = ViewModel.SearchFilters ?? MailSearchFilters.Empty;
        ViewModel.SearchFilters = kind switch
        {
            // The Unread toggle; a removable "Read" token clears the status instead.
            MailSearchFilterKind.ReadStatus when chip.IsRemovable => filters with { ReadStatus = MailReadStatusFilter.All },
            MailSearchFilterKind.ReadStatus => filters with { ReadStatus = filters.ReadStatus == MailReadStatusFilter.Unread ? MailReadStatusFilter.All : MailReadStatusFilter.Unread },
            MailSearchFilterKind.Attachments => filters with { HasAttachments = !filters.HasAttachments },
            MailSearchFilterKind.Flagged => filters with { IsFlagged = !filters.IsFlagged },
            _ => MailSearchFilterChip.Remove(filters, kind)
        };
        UpdateScopeBar();
        await RunSearchOrCloseAsync(_searchText);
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
        OnUI(() => { _scopeBar.IsOnline = IsDefaultSearchOnline; UpdateScopeBar(); });
    }

    private Task RerunSearchAsync() => RunSearchOrCloseAsync(_searchText);

    // ---- Search filter editor (Windows SearchFilterFlyout) ----

    /// <summary>Opens the filter editor under <paramref name="anchor"/>, loaded with the current search.</summary>
    private void ShowSearchFilters(NSView anchor)
    {
        if (_released || anchor.Window is null) return;
        CloseSearchFilters();
        ViewModel.SearchFilterEditor.Load(ViewModel.SearchScope, _searchText, ViewModel.SearchFilters ?? MailSearchFilters.Empty, !_scopeBar.IsOnline);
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
        await Dispatcher.ExecuteOnUIThread(() => _scopeBar.IsOnline = true);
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
        ViewModel.SetSearchCriteria(MailSearchCriteria.Empty, []);
        await ViewModel.PerformSearchAsync();
        OnUI(UpdateScopeBar);
    }

    private async Task RunMailSearchAsync(string query)
    {
        bool online = false;
        await Dispatcher.ExecuteOnUIThread(() => online = _scopeBar.IsOnline && ViewModel.IsSearchScopeSelectable);
        if (_released) return;
        await ViewModel.SearchAsync(query, online, _searchCancellation.Token);
        OnUI(UpdateScopeBar);
    }
}

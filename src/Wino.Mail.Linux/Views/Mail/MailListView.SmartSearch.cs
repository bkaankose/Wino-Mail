using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.Controls.Linux.MailList;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.Linux.Views.Shell;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// Where a search looks, and Smart Search: the header field shows the pills, this page owns the choice. Local and Online
/// repeat the search on screen; a question runs only on Enter or the search button, because each one costs an answer.
/// The answer card sits above the list and shows the ViewModel's texts.
/// </summary>
internal sealed partial class MailListView : IShellSearchReachTarget
{
    private SearchBarReach _reach;
    private WinoSmartSearchCard? _smartCard;

    public event Action? SearchReachChanged;

    public bool ShowsSearchReach { get; private set; } = true;

    public bool IsSmartSearchAvailable => ViewModel.IsSmartSearchAvailable;

    public SearchBarReach SearchReach => _reach;

    public bool IsSmartSearching => ViewModel.IsSmartSearching;

    public string? SearchPlaceholder => !ShowsSearchReach ? Translator.SearchBarPlaceholder : _reach switch
    {
        SearchBarReach.Smart => Translator.SearchBar_SmartPlaceholder,
        SearchBarReach.IncludeServer => Translator.SearchBar_OnlinePlaceholder,
        _ => Translator.SearchBar_LocalPlaceholder,
    };

    /// <summary>The reach of a search that repeats itself for its filters or its scope: a question has neither and is never asked twice.</summary>
    private SearchBarReach FilterReach => _reach != SearchBarReach.Smart ? _reach
        : ViewModel.CurrentSearchReach == SearchBarReach.IncludeServer ? SearchBarReach.IncludeServer : SearchBarReach.DownloadedOnly;

    public Task SearchReachChosenAsync(SearchBarReach reach)
    {
        SetSearchReach(reach);
        return reach != SearchBarReach.Smart && ViewModel.IsInSearchMode ? RerunSearchAsync() : Task.CompletedTask;
    }

    private void SetSearchReach(SearchBarReach reach)
    {
        if (reach == SearchBarReach.Smart && !IsSmartSearchAvailable) reach = SearchBarReach.DownloadedOnly;
        if (_reach == reach) return;
        _reach = reach;
        SearchReachChanged?.Invoke();
        UpdateScopeBar();
    }

    private void SetUpSmartSearch()
    {
        var self = _self;
        var card = _smartCard = new WinoSmartSearchCard(Translator.SearchBar_Close);
        card.ActionClicked += () =>
        {
            if (self.Value is { } view && view.ViewModel.OpenSmartSearchSettingsCommand.CanExecute(null)) view.ViewModel.OpenSmartSearchSettingsCommand.Execute(null);
        };
        card.PersonClicked += () => self.Value?.ViewModel.ToggleSmartSearchPickerCommand.Execute(null);
        card.CloseClicked += () => self.Value?.Observe(self.Value.DoneAsync());
        Bindings.Own(card);
        Bindings.Own(new ActionDisposable(() => SearchReachChanged = null));
        HeaderSlot.Append(card.Root);

        Bind.BindAny(static vm => (vm.SmartSearchTitle, vm.SmartSearchMessage, vm.SmartSearchNote, vm.SmartSearchActionText), _ => ShowSmartCard());
        Bind.BindAny(static vm => (vm.SmartSearchPersonText, vm.IsSmartSearchPickerVisible, vm.SmartSearchState), _ => ShowSmartPeople());
        Bind.Bind(nameof(MailListPageViewModel.SmartSearchState), static vm => vm.SmartSearchState, state =>
        {
            card.Root.SetVisible(state != SmartSearchCardState.None);
            UpdateScopeBar();
            UpdateState();
            SearchReachChanged?.Invoke();
            if (state != SmartSearchCardState.None)
                card.Root.Announce($"{ViewModel.SmartSearchTitle} {ViewModel.SmartSearchMessage}".Trim(), Gtk.AccessibleAnnouncementPriority.Medium);
        });
        Bind.Bind(nameof(MailListPageViewModel.IsSmartSearch), static vm => vm.IsSmartSearch, _ => UpdateScopeBar());
        Bind.Bind(nameof(MailListPageViewModel.IsSmartSearchAvailable), static vm => vm.IsSmartSearchAvailable, available =>
        {
            if (!available && _reach == SearchBarReach.Smart) SetSearchReach(SearchBarReach.DownloadedOnly);
            SearchReachChanged?.Invoke();
        });
        Subscribe<WinoIntelligenceEntitlementChanged>(_ => Observe(ViewModel.RefreshSmartSearchAvailabilityAsync()));
        Subscribe<WinoIntelligenceAccessChanged>(_ => Observe(ViewModel.RefreshSmartSearchAvailabilityAsync()));
        Observe(ViewModel.RefreshSmartSearchAvailabilityAsync());
    }

    private void ShowSmartPeople()
        => _smartCard?.ShowPeople(new WinoSmartSearchPeople(
            ViewModel.SmartSearchPersonText,
            ViewModel.IsSmartSearchPersonEverybody,
            ViewModel.SmartSearchPickerTitle,
            Translator.SmartSearch_Person_Remembered,
            ViewModel.IsSmartSearchPickerVisible
                ? ViewModel.SmartSearchPeople.Select(static item => new WinoSmartSearchPerson(item.Name, item.Detail, item.Address, item.IsChosen, () => item.ChooseCommand.Execute(item))).ToList()
                : []));

    private void ShowSmartCard()
        => _smartCard?.Show(new WinoSmartSearchCardContent(ViewModel.SmartSearchTitle, ViewModel.SmartSearchMessage, ViewModel.SmartSearchNote, ViewModel.SmartSearchActionText));
}

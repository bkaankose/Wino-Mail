using AppKit;
using CommunityToolkit.Mvvm.Messaging;
using Foundation;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.Controls.Core.MailRow;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>The Local, Online and Smart choice of the toolbar search field, and the answer card above the list.</summary>
public sealed partial class MailListPageViewController : IShellSearchReachTarget
{
    private SmartSearchCard _smartCard = null!;
    private SearchBarReach _reach = SearchBarReach.DownloadedOnly;

    public bool ShowsSearchReach => ViewModel.IsSearchScopeSelectable;

    public bool IsSmartSearchAvailable => ViewModel.IsSmartSearchAvailable;

    public bool IsSmartSearching => ViewModel.IsSmartSearching;

    public SearchBarReach SearchReach => _reach;

    public int ActiveSearchFilterCount => ViewModel.ActiveSearchFilterCount;


    public event EventHandler? SearchReachStateChanged;

    /// <summary>Local and Online repeat the search on screen; a question waits for Return.</summary>
    public async Task SearchReachChosenAsync(SearchBarReach reach)
    {
        SetReach(reach);
        if (reach != SearchBarReach.Smart && ViewModel.IsInSearchMode) await RerunSearchAsync();
    }

    public void Receive(WinoIntelligenceAccessChanged message) => OnUI(() => Observe(ViewModel.RefreshSmartSearchAvailabilityAsync()));

    private NSView BuildSmartSearchCard()
        => _smartCard = new SmartSearchCard(() => ViewModel.OpenSmartSearchSettingsCommand.Execute(null), CloseSearch,
            () => ViewModel.ToggleSmartSearchPickerCommand.Execute(null)) { Hidden = true };

    private void BindSmartSearch()
    {
        Bind(nameof(ViewModel.IsSmartSearchAvailable), vm => vm.IsSmartSearchAvailable, available =>
        {
            if (!available && _reach == SearchBarReach.Smart) SetReach(SearchBarReach.DownloadedOnly);
            else RaiseSearchReachStateChanged();
        });
        Bind(nameof(ViewModel.IsSmartSearch), vm => vm.IsSmartSearch, _ => UpdateScopeBar());
        // The view model sets the state after the texts of the card.
        Bind(nameof(ViewModel.SmartSearchState), vm => vm.SmartSearchState, _ => UpdateSmartSearchCard());
        Bind(nameof(ViewModel.IsSmartSearchPickerVisible), vm => vm.IsSmartSearchPickerVisible, _ => UpdateSmartSearchPeople());
    }

    private void UpdateSmartSearchCard()
    {
        bool visible = ViewModel.IsSmartSearchCardVisible;
        if (visible)
        {
            _smartCard.Show(ViewModel.SmartSearchTitle, ViewModel.SmartSearchMessage, ViewModel.SmartSearchNote, ViewModel.SmartSearchActionText);
            UpdateSmartSearchPeople();
            AnnounceSmartSearch($"{ViewModel.SmartSearchTitle}. {ViewModel.SmartSearchMessage}");
        }
        _smartCard.Hidden = !visible;
        UpdateOverlays();
        RaiseSearchReachStateChanged();
        if (_rowDensity == Density) return;
        _rowDensity = Density;
        ReloadNow();
    }

    private void UpdateSmartSearchPeople()
        => _smartCard.ShowPeople(ViewModel.SmartSearchPersonText, ViewModel.IsSmartSearchPersonEverybody, ViewModel.IsSmartSearchPickerVisible, ViewModel.SmartSearchPickerTitle, ViewModel.SmartSearchPeople);

    /// <summary>The focus stays in the search field, so VoiceOver would not notice the card.</summary>
    private void AnnounceSmartSearch(string text)
    {
        if (View.Window is not { } window) return;
        NSAccessibility.PostNotification(window, new NSString("AXAnnouncementRequested"),
            NSDictionary.FromObjectAndKey(new NSString(text), NSAccessibilityNotificationUserInfoKeys.AnnouncementKey));
    }

    private WinoMailRowDensity? _rowDensity;

    private void SetReach(SearchBarReach reach)
    {
        _reach = reach;
        UpdateScopeBar();
    }

    private void RaiseSearchReachStateChanged() => SearchReachStateChanged?.Invoke(this, EventArgs.Empty);
}

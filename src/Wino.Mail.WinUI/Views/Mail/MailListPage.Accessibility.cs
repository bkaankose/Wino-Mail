using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Automation.Peers;
using Wino.Core.Domain;

namespace Wino.Mail.WinUI.Views.Mail;

public sealed partial class MailListPage
{
    // A search leaves focus in the title bar search box, so the new result count is spoken from
    // a live region instead of through a focus change.
    private void RegisterSearchResultAnnouncements()
    {
        ViewModel.PerformSearchCommand.PropertyChanged += SearchCommandPropertyChanged;
        ViewModel.PerformOnlineSearchCommand.PropertyChanged += SearchCommandPropertyChanged;
    }

    private void UnregisterSearchResultAnnouncements()
    {
        ViewModel.PerformSearchCommand.PropertyChanged -= SearchCommandPropertyChanged;
        ViewModel.PerformOnlineSearchCommand.PropertyChanged -= SearchCommandPropertyChanged;
    }

    private void SearchCommandPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IAsyncRelayCommand.IsRunning))
            return;

        DispatcherQueue.TryEnqueue(AnnounceSearchResults);
    }

    private void AnnounceSearchResults()
    {
        if (IsPreparedForClose ||
            !ViewModel.IsInSearchMode ||
            ViewModel.IsInitializingFolder ||
            ViewModel.PerformSearchCommand.IsRunning ||
            ViewModel.PerformOnlineSearchCommand.IsRunning)
            return;

        var count = ViewModel.MailCollection.Count;
        SearchResultAnnouncement.Text = count switch
        {
            0 => Translator.MailSearch_ResultCountNone,
            1 when ViewModel.FinishedLoading => Translator.MailSearch_ResultCountOne,
            _ when ViewModel.FinishedLoading => string.Format(Translator.MailSearch_ResultCount, count),
            _ => string.Format(Translator.MailSearch_ResultCountMore, count),
        };

        // The answer comes before the number of mails it is based on.
        if (ViewModel.IsSmartSearchCardVisible)
            SearchResultAnnouncement.Text = $"{ViewModel.SmartSearchTitle}. {ViewModel.SmartSearchMessage} {SearchResultAnnouncement.Text}";

        FrameworkElementAutomationPeer.CreatePeerForElement(SearchResultAnnouncement)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}

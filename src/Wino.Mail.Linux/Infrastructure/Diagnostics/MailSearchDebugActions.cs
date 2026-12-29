#if DEBUG
using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.Controls.Linux.MailList;
using Wino.Mail.Linux.Views.Mail;
using Wino.Mail.Linux.Views.Shell;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Search;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-mail-search</c> <c>as</c> on <see cref="MailListView.DebugCurrent"/>: <c>['submit', text]</c> (also shows the
/// text in the header entry), <c>['type', text]</c>, <c>['clear']</c>, <c>['done']</c>, <c>['reach', 'local'|'online'|'smart']</c> (as a click on the pill), <c>['enter']</c>, <c>['smart-available', 'on'|'off']</c>,
/// <c>['card', state]</c>, <c>['reasons', text?]</c>, <c>['animations', 'on'|'off']</c>,
/// <c>['scope', '0'|'1'|'2']</c>, <c>['chip', 'unread'|'attachments'|'flagged'|'today'|'clear-all']</c>,
/// <c>['remove', 'sender'|'subject'|'date'|'read'|'attachments'|'flagged']</c>, <c>['filter-sender', address]</c>, <c>['query', text]</c> (sets the
/// ViewModel's query as another surface does), <c>['online']</c>, <c>['state', path]</c>.
/// </summary>
internal static class MailSearchDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-mail-search", GLib.VariantType.New("as"));
        action.OnActivate += (_, args) => Run(args.Parameter?.GetStrv(out var _) ?? [], services);
        application.AddAction(action);
    }

    private static async void Run(string[] arguments, Func<IServiceProvider?> services)
    {
        try
        {
            var command = Argument(arguments, 0);
            var view = MailListView.DebugCurrent ?? throw new InvalidOperationException("No mail list is shown.");
            var bar = view.DebugScopeBar ?? throw new InvalidOperationException("No scope bar.");
            var target = (Infrastructure.IShellSearchTarget)view;
            switch (command)
            {
                case "submit":
                    services()?.GetService<GtkNavigationService>()?.Shell?.SetSearchText(Argument(arguments, 1));
                    await target.SearchSubmittedAsync(Argument(arguments, 1));
                    break;
                case "type": await target.SearchTextChangedAsync(Argument(arguments, 1)); break;
                case "clear": await target.SearchClearedAsync(); break;
                case "done": await view.DebugDoneAsync(); break;
                case "reach":
                    Header(services).DebugPickReach(Argument(arguments, 1) switch
                    {
                        "online" => SearchBarReach.IncludeServer,
                        "smart" => SearchBarReach.Smart,
                        _ => SearchBarReach.DownloadedOnly,
                    });
                    break;
                case "enter": Header(services).DebugActivateSearch(); break;
                case "smart-available": view.ViewModel.IsSmartSearchAvailable = Argument(arguments, 1) == "on"; break;
                case "card": ShowCard(view.ViewModel, Enum.Parse<SmartSearchCardState>(Argument(arguments, 1), ignoreCase: true)); break;
                case "people": ShowCard(view.ViewModel, SmartSearchCardState.Answered); ShowSamplePeople(view.ViewModel, Argument(arguments, 1)); break;
                case "reasons":
                    for (var index = 0; index < view.RowCount; index++)
                    {
                        if (view.EntryAt((uint)index)?.Row.SourceItem is MailItemViewModel mail) mail.SearchReason = arguments.Length > 1 ? arguments[1] : string.Empty;
                    }
                    break;
                case "animations":
                    if (Gtk.Settings.GetDefault() is { } settings) settings.GtkEnableAnimations = Argument(arguments, 1) == "on";
                    break;
                case "scope": view.DebugChangeScope(int.Parse(Argument(arguments, 1), CultureInfo.InvariantCulture)); break;
                case "chip":
                {
                    var name = Argument(arguments, 1);
                    if (name == "clear-all")
                    {
                        view.DebugClearAll();
                        break;
                    }
                    var filters = view.ViewModel.SearchFilters ?? MailSearchFilters.Empty;
                    view.ViewModel.SearchFilters = name switch
                    {
                        "unread" => filters with { ReadStatus = MailReadStatusFilter.Unread },
                        "attachments" => filters with { HasAttachments = true },
                        "flagged" => filters with { IsFlagged = true },
                        "today" => filters with { DateRange = MailSearchDateRange.Today },
                        _ => throw new ArgumentException($"'{name}' is not a filter."),
                    };
                    await view.DebugRerunSearchAsync();
                    break;
                }
                case "remove":
                {
                    var kind = Argument(arguments, 1) switch
                    {
                        "sender" => MailSearchFilterKind.Sender,
                        "subject" => MailSearchFilterKind.Subject,
                        "date" => MailSearchFilterKind.Date,
                        "read" => MailSearchFilterKind.ReadStatus,
                        "attachments" => MailSearchFilterKind.Attachments,
                        "flagged" => MailSearchFilterKind.Flagged,
                        var other => throw new ArgumentException($"'{other}' is not a value filter."),
                    };
                    await view.DebugRemoveTagAsync(bar.Tags.First(tag => tag.Tag == (int)kind));
                    break;
                }
                case "filter-sender":
                    view.ViewModel.SearchFilters = (view.ViewModel.SearchFilters ?? MailSearchFilters.Empty) with { Sender = Argument(arguments, 1) };
                    await view.DebugRerunSearchAsync();
                    break;
                case "query": view.ViewModel.SearchQuery = Argument(arguments, 1); break;
                case "online": await view.DebugRunOnlineSearchAsync(); break;
                case "state": DebugActions.WriteText(Argument(arguments, 1), State(view, bar)); break;
                default: throw new ArgumentException($"'{command}' is not a debug-mail-search command.");
            }
            Serilog.Log.Information("Debug action: mail search {Command}", command);
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-mail-search failed."); }
    }

    private static string State(MailListView view, WinoSearchScopeBar bar)
    {
        var vm = view.ViewModel;
        var text = new StringBuilder();
        text.Append("searchText=").Append(view.DebugSearchText).Append('\n')
            .Append("query=").Append(vm.SearchQuery).Append('\n')
            .Append("inSearch=").Append(vm.IsInSearchMode).Append(" online=").Append(vm.AreSearchResultsOnline)
            .Append(" onlineButton=").Append(vm.IsOnlineSearchButtonVisible).Append(" panel=").Append(view.DebugOnlinePanelVisible).Append('\n')
            .Append("scope=").Append(vm.SearchScope).Append(" barScope=").Append(bar.SelectedScope).Append(" scopeVisible=").Append(bar.IsScopeVisible).Append(" reach=").Append(view.SearchReach).Append(" smartAvailable=").Append(vm.IsSmartSearchAvailable).Append('\n')
            .Append("filters=").Append(vm.ActiveSearchFilterCount).Append(' ').Append(vm.SearchFilters).Append('\n')
            .Append("bar=").Append(bar.Root.GetVisible()).Append(" status='").Append(bar.StatusText).Append("' clearAll=").Append(bar.IsClearAllVisible).Append('\n')
            .Append("smart=").Append(vm.IsSmartSearch).Append(" card=").Append(vm.SmartSearchState).Append('\n')
            .Append("rows=").Append(view.RowCount).Append(" mails=").Append(vm.MailCollection.Count).Append('\n');
        foreach (var tag in bar.Tags) text.Append("tag=").Append(tag.Text).Append('|').Append(tag.RemoveLabel).Append('\n');
        for (var index = 0; index < view.RowCount; index++)
        {
            if (view.EntryAt((uint)index)?.Row.SourceItem is Wino.Mail.ViewModels.Data.MailItemViewModel item) text.Append("row=").Append(item.Subject).Append('\n');
        }
        return text.ToString();
    }

    private static ShellHeaderBar Header(Func<IServiceProvider?> services)
        => services()?.GetService<GtkNavigationService>()?.Shell?.DebugHeader ?? throw new InvalidOperationException("No shell is shown.");

    /// <summary>Shows the sample answer with a sample list of people: "ask", "one" or "both".</summary>
    private static void ShowSamplePeople(MailListPageViewModel viewModel, string choice)
    {
        List<Wino.Core.Domain.Models.SmartSearch.SmartSearchPerson> people =
            [new("Anna Kowalska", ["anna.kowalska@contoso.com", "anna@example.com"]), new("Anna Berg", ["anna.berg@fabrikam.com"])];
        Wino.Core.Domain.Models.SmartSearch.SmartSearchPeopleChoice? picked = choice switch { "one" => new(people[0]), "both" => new(null), _ => null };
        typeof(MailListPageViewModel).GetMethod("ShowSmartSearchPeople", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(viewModel, [new Wino.Core.Domain.Models.SmartSearch.SmartSearchPeople("Anna", people, picked)]);
    }

    /// <summary>The texts the ViewModel shows for each state, with a sample answer: the live service needs a signed-in account.</summary>
    private static void ShowCard(MailListPageViewModel vm, SmartSearchCardState state)
    {
        (vm.SmartSearchTitle, vm.SmartSearchMessage, vm.SmartSearchNote) = state switch
        {
            SmartSearchCardState.Searching => (Translator.SmartSearch_Searching, string.Empty, string.Empty),
            SmartSearchCardState.Answered => (Translator.SmartSearch_AnswerTitle, "The flight to Lisbon leaves on 14 March at 09:40 from gate B12. Mia sent the itinerary on Monday.", $"{Translator.SmartSearch_CheckAnswer} {Translator.SmartSearch_MailMissing}"),
            SmartSearchCardState.NotFound => (Translator.SmartSearch_NotFoundTitle, Translator.SmartSearch_NotFoundMessage, string.Empty),
            SmartSearchCardState.TurnedOff => (Translator.SmartSearch_NotAllowedTitle, Translator.SmartSearch_NotAllowedMessage, string.Empty),
            SmartSearchCardState.NotReady => (Translator.SmartSearch_NotReadyTitle, Translator.SmartSearch_NotReadyMessage, string.Empty),
            SmartSearchCardState.Failed => (Translator.SmartSearch_FailedTitle, Translator.GeneralTitle_Error, string.Empty),
            _ => (string.Empty, string.Empty, string.Empty),
        };
        vm.SmartSearchState = state;
    }

    private static string Argument(string[] arguments, int index)
        => index < arguments.Length ? arguments[index] : throw new ArgumentException($"Argument {index} is missing.");
}
#endif

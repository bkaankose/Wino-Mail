using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Agent.Runtime.Plan;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Services.Assistant;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.Linux.Infrastructure.Voice;

/// <summary>
/// The Linux side of <see cref="IAgentPlanHost"/> (macOS MacVoicePlanHost): the plan steps that end in Wino's own
/// windows go through the same paths as notifications and launch commands.
/// </summary>
internal sealed class LinuxVoicePlanHost(IServiceProvider services, IDispatcher dispatcher) : IAgentPlanHost
{
    private GtkNavigationService Navigation => services.GetRequiredService<GtkNavigationService>();

    public async Task OpenSearchAsync(MailAccount account, IReadOnlyList<IMailItemFolder> folders, MailSearchCriteria criteria)
    {
        await ShowAsync(WinoApplicationMode.Mail);
        var shell = services.GetRequiredService<MailAppShellViewModel>();
        Task? navigated = null;
        await dispatcher.ExecuteOnUIThread(() => navigated = NavigateSearchFolderAsync(shell, account, folders, criteria));
        if (navigated is not null) await navigated;

        WeakReferenceMessenger.Default.Send(new MailSearchRequested(criteria, folders));
    }

    public Task OpenMailAsync(MailCopy mail) => services.GetRequiredService<INotificationResponseService>().OpenMailAsync(mail.UniqueId);

    public async Task OpenDraftAsync(MailAccount account, MailCopy draft)
    {
        var navigator = services.GetRequiredService<INotificationResponseNavigator>();
        if (await navigator.ShowDraftsAsync(account.Id)) await navigator.OpenComposerAsync(draft);
    }

    public Task OpenEventAsync(CalendarItem calendarItem) => services.GetRequiredService<INotificationResponseService>().OpenCalendarItemAsync(calendarItem.Id);

    public async Task OpenEventEditorAsync(CalendarEventComposeNavigationArgs args)
    {
        await ShowAsync(WinoApplicationMode.Calendar);
        await dispatcher.ExecuteOnUIThread(() => Navigation.Navigate(WinoPage.CalendarEventComposePage, args));
    }

    public Task OpenMailRuleAsync(Guid accountId, Guid filterId)
        => dispatcher.ExecuteOnUIThread(() => Navigation.Navigate(WinoPage.MailFilterEditorPage, new MailFilterEditorNavigationParameter(accountId, filterId)));

    public async Task OpenViewAsync(AgentView view, Guid? accountId)
    {
        switch (view)
        {
            case AgentView.MailRules:
                var account = accountId ?? (await services.GetRequiredService<IAccountService>().GetAccountsAsync()).FirstOrDefault()?.Id;
                if (account is { } id) await dispatcher.ExecuteOnUIThread(() => Navigation.Navigate(WinoPage.MailFiltersPage, id));
                break;
            case AgentView.Settings:
                await dispatcher.ExecuteOnUIThread(() => Navigation.Navigate(WinoPage.SettingsPage));
                break;
            default:
                await ShowAsync(view switch
                {
                    AgentView.Calendar => WinoApplicationMode.Calendar,
                    AgentView.Tasks => WinoApplicationMode.Tasks,
                    AgentView.Contacts => WinoApplicationMode.Contacts,
                    _ => WinoApplicationMode.Mail,
                });
                break;
        }
    }

    private async Task ShowAsync(WinoApplicationMode mode)
    {
        var navigation = Navigation;
        await navigation.EnsureShellAsync(mode);
        await navigation.BringShellToFrontAsync();
    }

    /// <summary>The list loads the folder before it can search it; a search sent earlier would be replaced by the load.</summary>
    private static async Task NavigateSearchFolderAsync(MailAppShellViewModel shell, MailAccount account, IReadOnlyList<IMailItemFolder> folders, MailSearchCriteria criteria)
    {
        // A question covers every account, so the folder on screen stays.
        if (criteria.ExecutionMode == SearchMode.Smart && shell.SelectedMenuItem is IBaseFolderMenuItem) return;

        if (shell.MenuItems.TryGetAccountMenuItem(account.Id, out IAccountMenuItem accountMenuItem))
            await shell.ChangeLoadedAccountAsync(accountMenuItem, navigateInbox: false);

        var folderMenuItem = folders
            .Select(folder => shell.MenuItems.TryGetFolderMenuItem(folder.Id, out IBaseFolderMenuItem item) ? item : null)
            .FirstOrDefault(static item => item is not null);
        if (folderMenuItem is null && shell.MenuItems.TryGetSpecialFolderMenuItem(account.Id, SpecialFolderType.Inbox, out var inbox))
            folderMenuItem = inbox;

        if (folderMenuItem is null) return;

        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await shell.NavigateFolderAsync(folderMenuItem, loaded);
        await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(5)));
    }
}

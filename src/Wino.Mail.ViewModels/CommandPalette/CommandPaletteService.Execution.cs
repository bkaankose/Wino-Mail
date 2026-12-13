#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Settings;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Mail.ViewModels.Activation;
using Wino.Mail.ViewModels.Calendar;

namespace Wino.Mail.ViewModels.CommandPalette;

public sealed partial class CommandPaletteService
{
    private static readonly TimeSpan ShellReadyTimeout = TimeSpan.FromSeconds(10);

    public async Task<CommandPaletteOutcome> ExecuteAsync(CommandPaletteRowViewModel row)
    {
        if (row.Entry is not { } entry || !row.IsEnabled)
            return CommandPaletteOutcome.KeepOpen;

        if (entry.IsChoice)
            return CommandPaletteOutcome.EditChoice;

        if (entry.IsToggle)
        {
            await ToggleAsync(row, entry).ConfigureAwait(false);
            await RecordUseAsync(entry).ConfigureAwait(false);
            return CommandPaletteOutcome.KeepOpen;
        }

        try
        {
            await RunAsync(entry).ConfigureAwait(false);
            await RecordUseAsync(entry).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "The command palette could not run {CommandId}.", entry.Id);
        }

        return CommandPaletteOutcome.Close;
    }

    private Task RunAsync(CommandPaletteEntry entry) => entry.Kind switch
    {
        CommandPaletteItemKind.Folder => OpenFolderAsync(entry),
        CommandPaletteItemKind.Page or CommandPaletteItemKind.Setting when entry.Page is { } page => Shell.ShowSettingsAsync(page, null),
        CommandPaletteItemKind.Mode when entry.Mode is { } mode => Shell.EnsureShellAsync(mode),
        CommandPaletteItemKind.Date when entry.Date is { } date => OpenCalendarDateAsync(date),
        CommandPaletteItemKind.Create => CreateAsync(entry),
        CommandPaletteItemKind.Assistant => SendAssistant(entry.AssistantText),
        CommandPaletteItemKind.Action => RunActionAsync(entry.Key),
        _ => Task.CompletedTask
    };

    private IApplicationShellHost Shell => _services.GetRequiredService<IApplicationShellHost>();

    private IDispatcher Dispatcher => _services.GetRequiredService<IDispatcher>();

    private Task SendAssistant(string text)
    {
        _messenger.Send(new AssistantOpenRequested(text));
        return Task.CompletedTask;
    }

    private Task OpenCalendarDateAsync(DateTime date)
        => Shell.EnsureShellAsync(WinoApplicationMode.Calendar, new CalendarPageNavigationArgs { NavigationDate = date.Date });

    /// <summary>The way a notification opens its folder: the mail shell first, then the folder, loading its account when needed.</summary>
    private async Task OpenFolderAsync(CommandPaletteEntry entry)
    {
        if (entry.Account is not { } account)
            return;

        var shell = await EnsureMailShellAsync().ConfigureAwait(false);
        if (shell is null)
            return;

        await RunOnUIAsync(async () =>
        {
            if (shell.MenuItems.TryGetFolderMenuItem(entry.FolderId, out var folderMenuItem))
            {
                await shell.NavigateFolderAsync(folderMenuItem);
                return;
            }

            if (shell.MenuItems.TryGetAccountMenuItem(account.Id, out var accountMenuItem))
            {
                await shell.ChangeLoadedAccountAsync(accountMenuItem, navigateInbox: false);
                if (shell.MenuItems.TryGetFolderMenuItem(entry.FolderId, out folderMenuItem))
                {
                    await shell.NavigateFolderAsync(folderMenuItem);
                    return;
                }
            }

            _logger.Information("The command palette could not find folder {FolderId} in the folder pane.", entry.FolderId);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Shows the mail shell. A shell that was not showing mail runs its launch navigation (the startup Inbox) first;
    /// anything opened before that would be replaced, so this waits for it.
    /// </summary>
    private async Task<MailAppShellViewModel?> EnsureMailShellAsync()
    {
        var host = Shell;
        var wasActive = host.IsShellActive(WinoApplicationMode.Mail);
        if (!await host.EnsureShellAsync(WinoApplicationMode.Mail).ConfigureAwait(false))
            return null;

        var shell = _services.GetRequiredService<MailAppShellViewModel>();
        if (!wasActive)
        {
            await Dispatcher.ExecuteOnUIThread(static () => { }).ConfigureAwait(false);
            await Task.WhenAny(shell.NavigationInitialization, Task.Delay(ShellReadyTimeout)).ConfigureAwait(false);
        }

        return shell;
    }

    private async Task CreateAsync(CommandPaletteEntry entry)
    {
        switch (entry.Mode)
        {
            case WinoApplicationMode.Mail:
                if (await EnsureMailShellAsync().ConfigureAwait(false) is { } mailShell)
                    await RunOnUIAsync(mailShell.HandleCreateNewMailAsync).ConfigureAwait(false);
                break;

            case WinoApplicationMode.Calendar:
                if (await Shell.EnsureShellAsync(WinoApplicationMode.Calendar).ConfigureAwait(false))
                {
                    var calendar = _services.GetRequiredService<CalendarAppShellViewModel>();
                    await RunOnUIAsync(() => calendar.NewEventCommand.ExecuteAsync(null)).ConfigureAwait(false);
                }
                break;

            case WinoApplicationMode.Contacts:
                if (await Shell.EnsureShellAsync(WinoApplicationMode.Contacts).ConfigureAwait(false))
                {
                    var contacts = _services.GetRequiredService<ContactsPageViewModel>();
                    await RunOnUIAsync(() => contacts.AddContactCommand.CanExecute(null)
                        ? contacts.AddContactCommand.ExecuteAsync(null)
                        : Task.CompletedTask).ConfigureAwait(false);
                }
                break;

            case WinoApplicationMode.Tasks:
                if (await Shell.EnsureShellAsync(WinoApplicationMode.Tasks).ConfigureAwait(false))
                {
                    var toDo = _services.GetRequiredService<ToDoPageViewModel>();
                    await RunOnUIAsync(toDo.OpenTaskComposerAsync).ConfigureAwait(false);
                }
                break;
        }
    }

    private async Task RunActionAsync(string key)
    {
        switch (key)
        {
            case SyncAllKey:
                var accounts = await _services.GetRequiredService<IAccountService>().GetAccountsAsync().ConfigureAwait(false);
                foreach (var account in accounts.Where(account => account.IsMailAccessGranted))
                {
                    _messenger.Send(new NewMailSynchronizationRequested(new MailSynchronizationOptions
                    {
                        AccountId = account.Id,
                        Type = MailSynchronizationType.FullFolders
                    }));
                }
                break;

            case AppLockKey:
                if (Optional<IAppLockService>() is { IsSupported: true, IsEnabled: true } appLock)
                    await Dispatcher.ExecuteOnUIThread(appLock.LockSession).ConfigureAwait(false);
                break;

            case CalendarTodayKey:
                await OpenCalendarDateAsync(DateTime.Today).ConfigureAwait(false);
                break;

            case WhatsNewKey:
                _messenger.Send(new WhatsNewOpenRequested());
                break;

            case LogsKey:
                await OpenLogsFolderAsync().ConfigureAwait(false);
                break;
        }
    }

    private async Task OpenLogsFolderAsync()
    {
        if (Optional<IApplicationConfiguration>() is not { } configuration || Optional<IExternalLauncher>() is not { } launcher)
            return;

        var dataFolder = configuration.ApplicationDataFolderPath;
        var logsSubfolder = Path.Combine(dataFolder, "Logs");
        var result = await launcher.LaunchFolderAsync(Directory.Exists(logsSubfolder) ? logsSubfolder : dataFolder).ConfigureAwait(false);
        if (!result.IsSuccess)
            _logger.Warning("Could not open the log folder: {Error}", result.ErrorMessage);
    }

    private async Task ToggleAsync(CommandPaletteRowViewModel row, CommandPaletteEntry entry)
    {
        switch (entry.Key)
        {
            case ThemeToggleKey:
                if (Optional<INewThemeService>() is { } themes)
                {
                    await Dispatcher.ExecuteOnUIThread(() =>
                        themes.RootTheme = themes.RootTheme == ApplicationElementTheme.Dark ? ApplicationElementTheme.Light : ApplicationElementTheme.Dark)
                        .ConfigureAwait(false);
                }
                break;

            case NotificationsPauseKey:
                if (Optional<INotificationPolicyService>() is { } notifications)
                {
                    var now = DateTimeOffset.Now;
                    if (notifications.GetSnoozeState(now).IsSnoozed)
                        notifications.EndSnooze();
                    else
                        notifications.StartSnooze(NotificationSnoozePreset.OneHour, customUntilLocal: null, now);
                }
                break;

            case nameof(IPreferencesService.IsThreadingEnabled):
                _preferences.IsThreadingEnabled = !_preferences.IsThreadingEnabled;
                break;

            case nameof(IPreferencesService.IsShowPreviewEnabled):
                _preferences.IsShowPreviewEnabled = !_preferences.IsShowPreviewEnabled;
                break;
        }

        await Dispatcher.ExecuteOnUIThread(() => ApplyCurrentState(row)).ConfigureAwait(false);
    }

    public async Task SetChoiceAsync(CommandPaletteRowViewModel row, string optionValue)
    {
        if (row.Entry is not { IsChoice: true } entry || !row.IsEnabled || string.IsNullOrEmpty(optionValue))
            return;

        if (row.SelectedOptionValue == optionValue)
            return;

        try
        {
            switch (entry.Key)
            {
                case SettingsNavigationInfoProvider.ElementThemeKey:
                    if (Optional<INewThemeService>() is { } themes && Enum.TryParse<ApplicationElementTheme>(optionValue, out var theme))
                        await Dispatcher.ExecuteOnUIThread(() => themes.RootTheme = theme).ConfigureAwait(false);
                    break;

                case nameof(IPreferencesService.MailItemDisplayMode):
                    if (Enum.TryParse<MailListDisplayMode>(optionValue, out var density))
                        _preferences.MailItemDisplayMode = density;
                    break;

                case nameof(IPreferencesService.MarkAsPreference):
                    if (Enum.TryParse<MailMarkAsOption>(optionValue, out var markAs))
                        _preferences.MarkAsPreference = markAs;
                    break;

                case CalendarDisplayTypeKey:
                    if (Optional<IStatePersistanceService>() is { } state && Enum.TryParse<CalendarDisplayType>(optionValue, out var displayType))
                        await Dispatcher.ExecuteOnUIThread(() => state.CalendarDisplayType = displayType).ConfigureAwait(false);
                    break;

                case nameof(IPreferencesService.CurrentLanguage):
                    if (Optional<ITranslationService>() is { } translations && Enum.TryParse<AppLanguage>(optionValue, out var language))
                        await translations.InitializeLanguageAsync(language).ConfigureAwait(false);
                    break;
            }

            await RecordUseAsync(entry).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "The command palette could not change {CommandId}.", entry.Id);
        }

        await Dispatcher.ExecuteOnUIThread(() => ApplyCurrentState(row)).ConfigureAwait(false);
    }

    /// <summary>Reads the live value behind a toggle or choice row into it.</summary>
    private void ApplyCurrentState(CommandPaletteRowViewModel row)
    {
        if (row.Entry is not { } entry)
            return;

        if (entry.IsToggle)
        {
            row.IsOn = entry.Key switch
            {
                ThemeToggleKey => Optional<INewThemeService>()?.RootTheme == ApplicationElementTheme.Dark,
                NotificationsPauseKey => Optional<INotificationPolicyService>()?.GetSnoozeState(DateTimeOffset.Now).IsSnoozed ?? false,
                nameof(IPreferencesService.IsThreadingEnabled) => _preferences.IsThreadingEnabled,
                nameof(IPreferencesService.IsShowPreviewEnabled) => _preferences.IsShowPreviewEnabled,
                _ => false
            };

            if (entry.Key == ThemeToggleKey)
                row.Title = entry.Title = ThemeToggleTitle();
            return;
        }

        if (!entry.IsChoice)
            return;

        var value = entry.Key switch
        {
            SettingsNavigationInfoProvider.ElementThemeKey => Optional<INewThemeService>()?.RootTheme.ToString(),
            nameof(IPreferencesService.MailItemDisplayMode) => _preferences.MailItemDisplayMode.ToString(),
            nameof(IPreferencesService.MarkAsPreference) => _preferences.MarkAsPreference.ToString(),
            CalendarDisplayTypeKey => Optional<IStatePersistanceService>()?.CalendarDisplayType.ToString(),
            nameof(IPreferencesService.CurrentLanguage) => _preferences.CurrentLanguage.ToString(),
            _ => null
        };

        row.SelectedOption = row.Options.FirstOrDefault(option => option.Value == value);
    }

    private async Task RunOnUIAsync(Func<Task> action)
    {
        Task inner = Task.CompletedTask;
        await Dispatcher.ExecuteOnUIThread(() => inner = action()).ConfigureAwait(false);
        await inner.ConfigureAwait(false);
    }

    private async Task RunOnUIAsync(Func<Task<bool>> action)
    {
        Task inner = Task.CompletedTask;
        await Dispatcher.ExecuteOnUIThread(() => inner = action()).ConfigureAwait(false);
        await inner.ConfigureAwait(false);
    }
}

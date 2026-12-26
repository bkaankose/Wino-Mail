#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Settings;
using Wino.Core.Domain.Presentation;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Voice;

namespace Wino.Mail.ViewModels.CommandPalette;

internal sealed class CommandPaletteIndex
{
    public static CommandPaletteIndex Empty { get; } = new([], [], false);

    public CommandPaletteIndex(List<CommandPaletteEntry> entries, List<CommandPaletteAccount> accounts, bool isAssistantUsable)
    {
        Entries = entries;
        Accounts = accounts;
        IsAssistantUsable = isAssistantUsable;
        ById = new Dictionary<string, CommandPaletteEntry>(StringComparer.Ordinal);
        foreach (var entry in entries)
            ById.TryAdd(entry.Id, entry);
    }

    public List<CommandPaletteEntry> Entries { get; }
    public List<CommandPaletteAccount> Accounts { get; }
    public Dictionary<string, CommandPaletteEntry> ById { get; }
    public bool IsAssistantUsable { get; }
}

public sealed partial class CommandPaletteService
{
    internal const string ThemeToggleKey = "theme.toggle";
    internal const string NotificationsPauseKey = "notifications.pause";
    internal const string SyncAllKey = "sync.all";
    internal const string AppLockKey = "applock.now";
    internal const string CalendarTodayKey = "calendar.today";
    internal const string WhatsNewKey = "whatsnew";
    internal const string LogsKey = "logs.open";
    internal const string CalendarDisplayTypeKey = "CalendarDisplayType";

    public async Task RefreshIndexAsync(CancellationToken cancellationToken = default)
    {
        await ReloadUsageAsync().ConfigureAwait(false);

        var entries = new List<CommandPaletteEntry>();
        var accounts = await BuildFolderEntriesAsync(cancellationToken).ConfigureAwait(false);
        foreach (var account in accounts)
            entries.AddRange(account.Folders);

        cancellationToken.ThrowIfCancellationRequested();

        var themeLockReason = await GetThemeLockReasonAsync().ConfigureAwait(false);

        AddModes(entries);
        AddQuickActions(entries, themeLockReason);
        AddCreateItems(entries);
        AddSettings(entries, themeLockReason);

        _index = new CommandPaletteIndex(entries, accounts, IsAssistantUsable());
    }

    private bool IsAssistantUsable()
        => _capabilities.VoiceControl
           && Optional<IWinoAccountIntelligenceSnapshotService>() is { } entitlements
           && VoiceBubbleController.IsAssistantUsable(entitlements, _preferences);

    private async Task<List<CommandPaletteAccount>> BuildFolderEntriesAsync(CancellationToken cancellationToken)
    {
        var result = new List<CommandPaletteAccount>();
        var accountService = _services.GetRequiredService<IAccountService>();
        var folderService = _services.GetRequiredService<IFolderService>();
        var pictures = _services.GetRequiredService<IPictureStorageService>();

        try
        {
            var accounts = (await accountService.GetAccountsAsync().ConfigureAwait(false))
                .Where(account => account.IsMailAccessGranted)
                .ToList();

            var unread = new Dictionary<Guid, int>();
            if (accounts.Count > 0)
            {
                foreach (var count in await folderService.GetUnreadItemCountResultsAsync(accounts.Select(account => account.Id)).ConfigureAwait(false))
                    unread[count.FolderId] = count.UnreadItemCount;
            }

            foreach (var account in accounts)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var paletteAccount = new CommandPaletteAccount
                {
                    Id = account.Id,
                    Name = string.IsNullOrWhiteSpace(account.Name) ? account.Address ?? string.Empty : account.Name,
                    Address = account.Address ?? string.Empty,
                    Icon = MailAccountIconInfoFactory.Create(account, pictures)
                };

                var layout = await folderService.GetAccountFolderLayoutAsync(account).ConfigureAwait(false);
                var folders = new List<MailItemFolder>();
                Flatten(layout.RootFolders, folders);
                if (layout.CategoriesFolder is { } categories) Flatten(categories.Children, folders);
                if (layout.MoreFolder is { } more) Flatten(more.Children, folders);

                var order = 0;
                foreach (var folder in folders)
                {
                    paletteAccount.Folders.Add(new CommandPaletteEntry
                    {
                        Id = "folder:" + folder.Id,
                        Kind = CommandPaletteItemKind.Folder,
                        Group = CommandPaletteGroup.Folders,
                        Title = FolderTitle(folder, account),
                        Glyph = SpecialFolderGlyphs.GetGlyphOrFolder(folder),
                        Account = paletteAccount,
                        FolderId = folder.Id,
                        SpecialFolderType = folder.SpecialFolderType,
                        IsSticky = folder.IsSticky,
                        FolderOrder = order++,
                        UnreadCount = folder.ShowUnreadCount && unread.TryGetValue(folder.Id, out var count) ? count : 0
                    });
                }

                result.Add(paletteAccount);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not read the accounts and folders for the command palette.");
        }

        return result;

        static void Flatten(IEnumerable<FolderLayoutNode> nodes, List<MailItemFolder> target)
        {
            foreach (var node in nodes)
            {
                if (node.Folder.IsSelectable)
                    target.Add(node.Folder);

                Flatten(node.Children, target);
            }
        }
    }

    private static string FolderTitle(MailItemFolder folder, MailAccount account)
    {
        if (folder.SpecialFolderType == SpecialFolderType.Archive && account.ProviderType == MailProviderType.Gmail)
            return Translator.GmailArchiveFolderNameOverride;

        return folder.IsSticky ? folder.QualifiedDisplayName : folder.ResolvedDisplayName;
    }

    private async Task<string> GetThemeLockReasonAsync()
    {
        if (Optional<INewThemeService>() is not { } themes)
            return Translator.SettingsElementThemeSelectionDisabled;

        try
        {
            var available = await themes.GetAvailableThemesAsync().ConfigureAwait(false);
            var current = themes.CurrentApplicationThemeId is Guid currentId
                ? available.FirstOrDefault(theme => theme.Id == currentId)
                : available.FirstOrDefault();

            return current?.Compatibility == ThemeCompatibility.Both ? string.Empty : Translator.SettingsElementThemeSelectionDisabled;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not read the current theme for the command palette.");
            return Translator.SettingsElementThemeSelectionDisabled;
        }
    }

    private static void AddModes(List<CommandPaletteEntry> entries)
    {
        entries.Add(Mode(WinoApplicationMode.Mail, Translator.CommandPalette_GoToMail, WinoIconGlyph.AppModeMail, Translator.CommandPalette_Keywords_GoToMail));
        entries.Add(Mode(WinoApplicationMode.Calendar, Translator.CommandPalette_GoToCalendar, WinoIconGlyph.AppModeCalendar, Translator.CommandPalette_Keywords_GoToCalendar));
        entries.Add(Mode(WinoApplicationMode.Contacts, Translator.CommandPalette_GoToContacts, WinoIconGlyph.AppModeContacts, Translator.CommandPalette_Keywords_GoToContacts));
        entries.Add(Mode(WinoApplicationMode.Tasks, Translator.CommandPalette_GoToToDo, WinoIconGlyph.AppModeToDo, Translator.CommandPalette_Keywords_GoToToDo));

        static CommandPaletteEntry Mode(WinoApplicationMode mode, string title, WinoIconGlyph glyph, string keywords) => new()
        {
            Id = "mode:" + mode,
            Kind = CommandPaletteItemKind.Mode,
            Group = CommandPaletteGroup.GoTo,
            Title = title,
            Glyph = glyph,
            Keywords = keywords,
            Mode = mode
        };
    }

    private void AddQuickActions(List<CommandPaletteEntry> entries, string themeLockReason)
    {
        if (Optional<INewThemeService>() is not null)
        {
            entries.Add(Action(ThemeToggleKey, ThemeToggleTitle(), WinoIconGlyph.DarkTheme, Translator.CommandPalette_Keywords_ThemeToggle,
                disabledReason: themeLockReason, isToggle: true));
        }

        if (_capabilities.Notifications && Optional<INotificationPolicyService>() is not null)
        {
            entries.Add(Action(NotificationsPauseKey, Translator.CommandPalette_PauseNotifications, WinoIconGlyph.AlertOff,
                Translator.CommandPalette_Keywords_PauseNotifications, isToggle: true));
        }

        entries.Add(Action(SyncAllKey, Translator.CommandPalette_SyncAll, WinoIconGlyph.Sync, Translator.CommandPalette_Keywords_SyncAll));

        if (_capabilities.AppLock && Optional<IAppLockService>() is { IsSupported: true } appLock)
        {
            entries.Add(Action(AppLockKey, Translator.CommandPalette_LockNow, WinoIconGlyph.LockClosed, Translator.CommandPalette_Keywords_LockNow,
                disabledReason: appLock.IsEnabled ? string.Empty : Translator.CommandPalette_AppLockNotSetUp));
        }

        entries.Add(Action(CalendarTodayKey, Translator.CommandPalette_ShowToday, WinoIconGlyph.CalendarToday, Translator.CommandPalette_Keywords_ShowToday));

        entries.Add(new CommandPaletteEntry
        {
            Id = SettingsSearchIds.Setting(CalendarDisplayTypeKey),
            Kind = CommandPaletteItemKind.Setting,
            Group = CommandPaletteGroup.QuickActions,
            Title = Translator.CommandPalette_CalendarView,
            Subtitle = Translator.SettingsOptions_CalendarSection,
            Glyph = WinoIconGlyph.CalendarWeek,
            Keywords = Translator.CommandPalette_Keywords_CalendarView,
            IsSettingsEntry = true,
            IsChoice = true,
            Key = CalendarDisplayTypeKey,
            Options =
            [
                new(nameof(CalendarDisplayType.Day), Translator.CalendarTypeSelector_Day),
                new(nameof(CalendarDisplayType.Week), Translator.CalendarTypeSelector_Week),
                new(nameof(CalendarDisplayType.WorkWeek), Translator.CalendarTypeSelector_WorkWeek),
                new(nameof(CalendarDisplayType.Month), Translator.CalendarTypeSelector_Month),
                new(nameof(CalendarDisplayType.Year), Translator.CalendarTypeSelector_Year)
            ]
        });

        entries.Add(Action(WhatsNewKey, Translator.CommandPalette_WhatsNew, WinoIconGlyph.Announcement, Translator.CommandPalette_Keywords_WhatsNew));

        if (Optional<IExternalLauncher>() is not null && Optional<IApplicationConfiguration>() is not null)
            entries.Add(Action(LogsKey, Translator.CommandPalette_OpenLogs, WinoIconGlyph.Bug, Translator.CommandPalette_Keywords_OpenLogs));

        static CommandPaletteEntry Action(string key, string title, WinoIconGlyph glyph, string keywords, string disabledReason = "", bool isToggle = false) => new()
        {
            Id = "action:" + key,
            Kind = CommandPaletteItemKind.Action,
            Group = CommandPaletteGroup.QuickActions,
            Title = title,
            Glyph = glyph,
            Keywords = keywords,
            DisabledReason = disabledReason,
            IsToggle = isToggle,
            Key = key
        };
    }

    private string ThemeToggleTitle()
        => Optional<INewThemeService>()?.RootTheme == ApplicationElementTheme.Dark
            ? Translator.CommandPalette_SwitchToLightTheme
            : Translator.CommandPalette_SwitchToDarkTheme;

    private void AddCreateItems(List<CommandPaletteEntry> entries)
    {
        entries.Add(Create(WinoApplicationMode.Mail, KeyboardShortcutAction.NewMail, "mail", Translator.CommandPalette_NewMail, WinoIconGlyph.NewMail, Translator.CommandPalette_Keywords_NewMail));
        entries.Add(Create(WinoApplicationMode.Calendar, KeyboardShortcutAction.NewEvent, "event", Translator.CommandPalette_NewEvent, WinoIconGlyph.CalendarAdd, Translator.CommandPalette_Keywords_NewEvent));
        entries.Add(Create(WinoApplicationMode.Tasks, KeyboardShortcutAction.NewTask, "task", Translator.CommandPalette_NewTask, WinoIconGlyph.TaskList, Translator.CommandPalette_Keywords_NewTask));
        entries.Add(Create(WinoApplicationMode.Contacts, KeyboardShortcutAction.NewContact, "contact", Translator.CommandPalette_NewContact, WinoIconGlyph.PersonAdd, Translator.CommandPalette_Keywords_NewContact));

        CommandPaletteEntry Create(WinoApplicationMode mode, KeyboardShortcutAction action, string key, string title, WinoIconGlyph glyph, string keywords) => new()
        {
            Id = "create:" + key,
            Kind = CommandPaletteItemKind.Create,
            Group = CommandPaletteGroup.Create,
            Title = title,
            Glyph = glyph,
            Keywords = keywords,
            Key = key,
            Mode = mode,
            ShortcutText = ShortcutTextFor(mode, action)
        };
    }

    private string ShortcutTextFor(WinoApplicationMode mode, KeyboardShortcutAction action)
    {
        foreach (var shortcut in _keyboardShortcuts.EnabledShortcutsSnapshot)
        {
            if (shortcut.Mode == mode && shortcut.Action == action && !string.IsNullOrWhiteSpace(shortcut.Key))
                return FormatGesture(new HotKeyGesture(shortcut.Key, shortcut.ModifierKeys));
        }

        return string.Empty;
    }

    private void AddSettings(List<CommandPaletteEntry> entries, string themeLockReason)
    {
        foreach (var setting in _services.GetRequiredService<ISettingsCatalog>().GetSearchEntries())
        {
            if (setting.PageType is not { } page)
                continue;

            var keywords = string.Join(' ', setting.SearchKeywords ?? string.Empty, setting.Description ?? string.Empty);

            if (setting.Kind == SettingsSearchEntryKind.Page)
            {
                entries.Add(new CommandPaletteEntry
                {
                    Id = setting.Id,
                    Kind = CommandPaletteItemKind.Page,
                    Group = CommandPaletteGroup.Settings,
                    Title = setting.Title,
                    Subtitle = setting.Breadcrumb,
                    ShowsSubtitleOnlyWhenSearching = true,
                    Glyph = setting.Icon,
                    Keywords = keywords,
                    IsSettingsEntry = true,
                    Page = page
                });
                continue;
            }

            var options = setting.Options.Select(option => new CommandPaletteOption(option.Value, option.Title)).ToList();
            if (setting.PreferenceKey == nameof(IPreferencesService.CurrentLanguage))
            {
                options = Optional<ITranslationService>()?.GetAvailableLanguages()
                    .Select(language => new CommandPaletteOption(language.Language.ToString(), language.DisplayName))
                    .ToList() ?? [];
            }
            else if (setting.PreferenceKey == nameof(IPreferencesService.MailItemDisplayMode) && !_capabilities.SingleLineMailList)
            {
                options.RemoveAll(option => option.Value == nameof(MailListDisplayMode.SingleLine));
            }

            if (setting.Kind == SettingsSearchEntryKind.Choice && options.Count == 0)
                continue;

            entries.Add(new CommandPaletteEntry
            {
                Id = setting.Id,
                Kind = CommandPaletteItemKind.Setting,
                Group = CommandPaletteGroup.QuickActions,
                Title = setting.Title,
                Subtitle = setting.Breadcrumb,
                Glyph = setting.Icon,
                Keywords = keywords,
                IsSettingsEntry = true,
                IsToggle = setting.Kind == SettingsSearchEntryKind.Toggle,
                IsChoice = setting.Kind == SettingsSearchEntryKind.Choice,
                Options = options,
                Key = setting.PreferenceKey,
                Page = page,
                DisabledReason = setting.PreferenceKey == SettingsNavigationInfoProvider.ElementThemeKey ? themeLockReason : string.Empty
            });
        }
    }
}

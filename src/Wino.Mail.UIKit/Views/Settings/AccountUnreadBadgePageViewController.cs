using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Unread badges of one account (design/pages.js "badge-account"): three independent switches for the account name, the
/// app icon and folders; the account counts as inbox only or selected folders; and two folder lists (to count, and with a
/// badge) as checkmark pages that dim until their switch or option is on.
/// </summary>
public sealed class AccountUnreadBadgePageViewController(AccountUnreadBadgePageViewModel viewModel, IPictureStorageService pictures, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AccountUnreadBadgePageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private WinoSettingsRow? _countedRow;
    private WinoSettingsRow? _badgedRow;

    public string? PageTitle => ViewModel.AccountName;
    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        Bind.Bind(vm, nameof(vm.AccountName), s => s.AccountName, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));

        var error = Banner(WinoSettingsBannerTone.Warning, null);
        Bind.Bind(vm, nameof(vm.PreferenceError), s => s.PreferenceError, text => error.Message = string.IsNullOrEmpty(text) ? null : text);

        AddSection(Translator.Mobile_Badges_ShowOn, Translator.Mobile_Badges_ShowOnFooter,
            Bind.SwitchRow(vm, Translator.AccountHub_NameHeader, nameof(vm.IsAccountBadgeEnabled), s => s.IsAccountBadgeEnabled, (s, v) => s.IsAccountBadgeEnabled = v),
            Bind.SwitchRow(vm, Translator.Mobile_Badges_AppIcon, nameof(vm.IsTaskbarBadgeEnabled), s => s.IsTaskbarBadgeEnabled, (s, v) => s.IsTaskbarBadgeEnabled = v),
            Bind.SwitchRow(vm, Translator.Mobile_AccountMail_Folders, nameof(vm.AreFolderBadgesEnabled), s => s.AreFolderBadgesEnabled, (s, v) => s.AreFolderBadgesEnabled = v));

        var inbox = OptionRow(Translator.UnreadBadges_CountSource_InboxOnly_Title, null, ViewModel.IsInboxOnlySource, () => ViewModel.IsInboxOnlySource = true);
        var selected = OptionRow(Translator.UnreadBadges_CountSource_SelectedFolders_Title, null, !ViewModel.IsInboxOnlySource, () => ViewModel.UseSelectedFoldersCommand.Execute(null));
        Bind.Bind(vm, nameof(vm.IsInboxOnlySource), s => s.IsInboxOnlySource, inboxOnly =>
        {
            inbox.IsChecked = inboxOnly;
            selected.IsChecked = !inboxOnly;
        });
        AddSection(Translator.Mobile_Badges_AccountCounts, null, inbox, selected);

        _countedRow = SubPageRow(Translator.Mobile_Badges_FoldersToCount, null, () => BuildFolderPage(counted: true));
        _badgedRow = SubPageRow(Translator.Mobile_Badges_FoldersWithBadge, null, () => BuildFolderPage(counted: false));
        var folderRows = AddSection(null, null, _countedRow, _badgedRow);
        Bind.Visible(folderRows, vm, nameof(vm.AreFolderBadgesEnabled), s => s.AreFolderBadgesEnabled);
        Bind.Bind(vm, nameof(vm.FolderSummary), s => s.FolderSummary, summary => _countedRow.Value = summary);
        Bind.Collection(vm.Folders, RefreshFolderValues);
        RefreshFolderValues();

        AddSection(null, null, CommandRow(Translator.Mobile_Badges_Restore, vm.RestoreDefaultsCommand));
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeAsync(mode, parameter);

    /// <summary>The badged row names how many folders show a badge, or None.</summary>
    private void RefreshFolderValues()
    {
        if (_badgedRow is null) return;
        var badged = ViewModel.Folders.Count(folder => folder.ShowBadge);
        _badgedRow.Value = badged == 0 ? Translator.CalendarReminder_None : string.Format(Translator.Mobile_Badges_FolderCountFormat, badged);
    }

    /// <summary>A folder list: a checkmark for each folder that is counted, or that shows a badge; dimmed where it cannot change.</summary>
    private void BuildFolderPage(bool counted)
    {
        var vm = ViewModel;
        var rows = new List<WinoSettingsRow>();
        foreach (var folder in vm.Folders.ToList())
        {
            var row = new WinoSettingsRow(folder.FolderName)
            {
                Subtitle = folder.CountDescription,
                Activates = true,
                IsChecked = counted ? folder.IsCounted : folder.ShowBadge,
                IsRowEnabled = counted ? folder.IsCountedEditable : folder.IsBadgeEditable,
            };
            var current = folder;
            row.Activated += (_, _) =>
            {
                if (counted) current.IsCounted = !current.IsCounted;
                else current.ShowBadge = !current.ShowBadge;
                row.IsChecked = counted ? current.IsCounted : current.ShowBadge;
                RefreshFolderValues();
            };
            rows.Add(row);
        }
        AddSection(null, null, rows.ToArray());
    }
}

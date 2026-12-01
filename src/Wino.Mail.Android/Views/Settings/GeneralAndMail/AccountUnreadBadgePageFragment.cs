using Android.Views;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// One account's unread badges (Windows AccountUnreadBadgePage, iOS AccountUnreadBadgePageViewController). Three places
/// that count independently, the count source as a radio list, and the folders that count and carry a badge as two
/// lists of switches; a list dims its switches while its option is off. Restore defaults closes the page.
/// </summary>
public sealed class AccountUnreadBadgePageFragment : SettingsPageFragment<AccountUnreadBadgePageViewModel>, ISettingsPageTitleSource
{
    private WinoSettingsGroup? _counted;
    private WinoSettingsGroup? _badged;
    private BindingScope? _folderScope;

    public string? PageTitle => ViewModel?.AccountName is { Length: > 0 } name ? name : Translator.UnreadBadges_Title;

    protected override void BuildPage()
    {
        var vm = VM;
        Bindings.Own(new ActionDisposable(() => _folderScope?.Dispose()));

        var error = InfoBar(WinoInfoBarSeverity.Error, null, null);
        error.IsClosable = true;
        Bind.Bind(vm, nameof(vm.PreferenceError), s => s.PreferenceError, text =>
        {
            error.Message = text;
            error.Visibility = string.IsNullOrEmpty(text) ? ViewStates.Gone : ViewStates.Visible;
        });
        Add(error);

        var locations = Group(Translator.Mobile_Badges_ShowOn,
            Card(Translator.Mobile_MessageList_AccountName, null, WinoIconGlyph.Person,
                Bind.Switch(vm, nameof(vm.IsAccountBadgeEnabled), s => s.IsAccountBadgeEnabled, (s, v) => s.IsAccountBadgeEnabled = v, Translator.Mobile_MessageList_AccountName)),
            Card(Translator.Mobile_Badges_AppIcon, null, WinoIconGlyph.AlertBadge,
                Bind.Switch(vm, nameof(vm.IsTaskbarBadgeEnabled), s => s.IsTaskbarBadgeEnabled, (s, v) => s.IsTaskbarBadgeEnabled = v, Translator.Mobile_Badges_AppIcon)),
            Card(Translator.Mobile_AccountMail_Folders, null, WinoIconGlyph.Folder,
                Bind.Switch(vm, nameof(vm.AreFolderBadgesEnabled), s => s.AreFolderBadgesEnabled, (s, v) => s.AreFolderBadgesEnabled = v, Translator.Mobile_AccountMail_Folders)));
        locations.Footer = Translator.Mobile_Badges_ShowOnFooter;
        Add(locations);

        var sourceChoice = new WinoSettingsChoice(
            () => new List<string> { Translator.UnreadBadges_CountSource_InboxOnly_Title, Translator.UnreadBadges_CountSource_SelectedFolders_Title },
            () => vm.IsInboxOnlySource ? 0 : 1,
            index =>
            {
                if (index == 0) vm.IsInboxOnlySource = true;
                else if (index == 1) vm.IsInboxOnlySource = false;
            });
        var source = new WinoSettingsChoiceSection(Ctx, sourceChoice, new View(Ctx), Translator.Mobile_Badges_AccountCounts);
        Bind.Bind(vm, nameof(vm.IsInboxOnlySource), s => s.IsInboxOnlySource, _ => source.Refresh());
        Add(source);

        _counted = Group(Translator.Mobile_Badges_FoldersToCount);
        Bind.Visible(_counted, vm, nameof(vm.IsSelectedFoldersSource), s => s.IsSelectedFoldersSource);
        Add(_counted);
        _badged = Group(Translator.Mobile_Badges_FoldersWithBadge);
        Bind.Visible(_badged, vm, nameof(vm.AreFolderBadgesEnabled), s => s.AreFolderBadgesEnabled);
        Add(_badged);
        Bind.Collection(vm.Folders, RebuildFolders);

        AddGroup(null, ActionCard(Translator.Mobile_Badges_Restore, vm.RestoreDefaultsCommand));
    }

    private void RebuildFolders()
    {
        if (_counted is null || _badged is null) return;
        _folderScope?.Dispose();
        var scope = new BindingScope();
        _folderScope = scope;
        var rows = Bind.Child(scope);
        _counted.Clear();
        _badged.Clear();
        foreach (var folder in VM.Folders.ToList())
        {
            var counted = rows.Switch(folder, nameof(folder.IsCounted), f => f.IsCounted, (f, v) => f.IsCounted = v, folder.FolderName);
            rows.Enabled(counted, folder, nameof(folder.IsCountedEditable), f => f.IsCountedEditable);
            _counted.Add(Card(folder.FolderName, null, WinoIconGlyph.Folder, counted));

            var badge = rows.Switch(folder, nameof(folder.ShowBadge), f => f.ShowBadge, (f, v) => f.ShowBadge = v, folder.FolderName);
            rows.Enabled(badge, folder, nameof(folder.IsBadgeEditable), f => f.IsBadgeEditable);
            _badged.Add(Card(folder.FolderName, null, WinoIconGlyph.Folder, badge));
        }
        _counted.Visibility = _counted.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
        _badged.Visibility = _badged.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
    }
}

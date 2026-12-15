using Android.Views;
using Android.Widget;
using Google.Android.Material.MaterialSwitch;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// The Mail app of an account (iOS AccountMailPageViewController, Windows AccountMailSettingsPage): sending, the folder
/// and filter tools, which folders the account synchronizes, and the synchronized folders as switches. Folder switches follow the mailbox's folders; a folder that
/// cannot hold mail has no switch.
/// </summary>
public sealed class AccountMailPageFragment : AccountAppPageFragment<AccountMailSettingsPageViewModel>
{
    private WinoSettingsGroup? _synchronize;
    private BindingScope? _folderScope;

    protected override void BuildAppSettings()
    {
        var vm = VM;
        Bindings.Own(new ActionDisposable(() => _folderScope?.Dispose()));

        var senderName = StackedCard(Translator.Mobile_AccountMail_SenderName, null, WinoIconGlyph.Person,
            Bind.TextField(vm, nameof(vm.SenderName), s => s.SenderName, (s, v) => s.SenderName = v, Translator.AccountSettingsDialog_AccountNamePlaceholder));
        Bind.Visible(senderName, vm, nameof(vm.Account), s => s.IsSenderNameEditable);

        var signature = NavigationCard(Translator.SettingsSignature_Title, null, WinoIconGlyph.Signature, () => AccountSettingsParts.Execute(vm.EditSignatureCommand, null, ReportError));
        Bind.Bind(vm, nameof(vm.IsSignatureEnabled), s => s.IsSignatureEnabled,
            on => signature.Description = on ? Translator.Android_Settings_On : Translator.Android_Settings_Off);

        var aliases = CommandCard(Translator.SettingsManageAliases_Title, null, WinoIconGlyph.PersonSwap, vm.EditAliasesCommand);

        var sharedMailboxes = CommandCard(Translator.SharedMailboxes_Title, null, WinoIconGlyph.People, vm.ManageSharedMailboxesCommand);
        Bind.Visible(sharedMailboxes, vm, nameof(vm.Account), s => s.IsSharedMailboxesEntryVisible);

        var automaticReplies = NavigationCard(Translator.AutomaticReplies_Title, null, WinoIconGlyph.Reply, () => AccountSettingsParts.Execute(vm.ManageAutomaticRepliesCommand, null, ReportError));
        Bind.Bind(vm, nameof(vm.AutomaticRepliesStatusText), s => s.AutomaticRepliesStatusText, text => automaticReplies.Description = text);
        Bind.Visible(automaticReplies, vm, nameof(vm.IsAutomaticRepliesEntryVisible), s => s.IsAutomaticRepliesEntryVisible);

        var appendToSent = Card(Translator.Mobile_AccountMail_SaveSent, null, WinoIconGlyph.MailArrowUp,
            Bind.Switch(vm, nameof(vm.IsAppendMessageSettingEnabled), s => s.IsAppendMessageSettingEnabled, (s, v) => s.IsAppendMessageSettingEnabled = v, Translator.Mobile_AccountMail_SaveSent));
        Bind.Visible(appendToSent, vm, nameof(vm.IsAppendMessageSettingVisible), s => s.IsAppendMessageSettingVisible);

        AddGroup(Translator.AccountMail_SendingHeader, senderName, signature, aliases, sharedMailboxes, automaticReplies, appendToSent);

        AddGroup(Translator.Mobile_AccountMail_Organize,
            CommandCard(Translator.Mobile_AccountMail_FolderList, null, WinoIconGlyph.List, vm.CustomizeFolderListCommand),
            CommandCard(Translator.Mobile_AccountMail_SystemFolders, null, WinoIconGlyph.Settings, vm.SetupSpecialFoldersCommand),
            CommandCard(Translator.SettingsMailCategories_Title, null, WinoIconGlyph.Tag, vm.EditCategoriesCommand),
            CommandCard(Translator.Mobile_AccountMail_Filters, null, WinoIconGlyph.Filter, vm.ManageMailFiltersCommand),
            CommandCard(Translator.SemanticIndex_Title, null, WinoIconGlyph.WinoIntelligence, vm.ManageWinoIntelligenceCommand));

        var folderMode = AddGroup(null,
            Card(Translator.SettingsFolderSyncMode_Title, null, WinoIconGlyph.FolderSync,
                Bind.PopUp(vm, vm.FolderSynchronizationModeLabels, nameof(vm.SelectedFolderSynchronizationModeIndex),
                    s => s.SelectedFolderSynchronizationModeIndex, (s, v) => s.SelectedFolderSynchronizationModeIndex = v)));
        folderMode.Footer = Translator.SettingsFolderSyncMode_Description;
        Bind.Visible(folderMode, vm, nameof(vm.IsFolderSynchronizationModeVisible), s => s.IsFolderSynchronizationModeVisible);

        _synchronize = Group(Translator.SettingsFolderSynchronize_Title);
        _synchronize.Footer = Translator.Mobile_AccountMail_SyncFooter;
        Add(_synchronize);
        Bind.Collection(vm.CurrentFolders, RebuildFolders);

        var focusedInbox = Card(Translator.SettingsFocusedInbox_Title, null, WinoIconGlyph.MailInboxCheckmark,
            Bind.Switch(vm, nameof(vm.IsFocusedInboxEnabled), s => s.IsFocusedInboxEnabled, (s, v) => s.IsFocusedInboxEnabled = v, Translator.SettingsFocusedInbox_Title));
        Bind.Visible(focusedInbox, vm, nameof(vm.IsFocusedInboxSupported), s => s.IsFocusedInboxSupported);
        AddGroup(Translator.Mobile_MessageList_Inbox, focusedInbox);
    }

    private void RebuildFolders()
    {
        if (_synchronize is null) return;
        _folderScope?.Dispose();
        var scope = new BindingScope();
        _folderScope = scope;
        _synchronize.Clear();
        foreach (var folder in VM.CurrentFolders.ToList())
            AddFolder(scope, _synchronize, folder);
        _synchronize.Visibility = _synchronize.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
    }

    private void AddFolder(BindingScope scope, WinoSettingsGroup group, IMailItemFolder folder)
    {
        group.Add(FolderRow(scope, folder));
        foreach (var child in folder.ChildFolders ?? []) AddFolder(scope, group, child);
    }

    private WinoSettingsCard FolderRow(BindingScope scope, IMailItemFolder folder)
    {
        var toggle = new MaterialSwitch(Ctx)
        {
            Checked = folder.IsSynchronizationEnabled,
            Enabled = folder.IsSelectable,
            ContentDescription = $"{folder.ResolvedDisplayName}, {Translator.SettingsFolderSynchronize_Title}"
        };
        WinoMaterialAccent.Tint(toggle);
        EventHandler<CompoundButton.CheckedChangeEventArgs> changed = (_, args) =>
            AccountSettingsParts.Run(VM.FolderSyncToggledAsync(folder, args.IsChecked), ReportError);
        toggle.CheckedChange += changed;
        scope.Own(new ActionDisposable(() => toggle.CheckedChange -= changed));

        var card = Card(folder.ResolvedDisplayName, null, SpecialFolderGlyphs.GetGlyphOrFolder(folder), toggle);
        card.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        return card;
    }
}

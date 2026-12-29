using System.Collections.ObjectModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings.Intelligence;

/// <summary>
/// What Wino remembers (Windows VoiceBrainPage, macOS VoiceBrainPageViewController): the learned people, accounts,
/// folders and defaults with a forget button each, the remembered mailboxes, memory sync across devices, and the way to
/// forget everything.
/// </summary>
internal sealed class VoiceBrainPage(VoiceBrainPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<VoiceBrainPageViewModel>(viewModel, services)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        AddGroup(null, WinoSettingsRows.Custom(WinoSettingsRows.Caption(Translator.VoiceBrain_Intro)));

        var status = Page.AddGroup();
        status.HidesWhenEmpty = false;
        var stack = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        var spinner = Adw.Spinner.New();
        spinner.SetSizeRequest(16, 16);
        var loading = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        loading.Append(spinner);
        loading.Append(WinoSettingsRows.Caption(Translator.VoiceBrain_Loading));
        WinoA11y.Label(loading, Translator.VoiceBrain_Loading);
        stack.Append(Settings.Visible(loading, vm, nameof(vm.IsLoading), static s => s.IsLoading));

        var offline = new WinoInfoBar(WinoInfoBarSeverity.Warning, null, Translator.VoiceBrain_Offline) { IsClosable = false, ActionTitle = Translator.Buttons_TryAgain };
        Settings.Own(offline);
        offline.ActionInvoked += _ => Execute(vm.RefreshCommand);
        Settings.Bind(vm, nameof(vm.IsOffline), static s => s.IsOffline, on => offline.IsOpen = on);
        stack.Append(offline.Root);

        var failed = new WinoInfoBar(WinoInfoBarSeverity.Error, null, Translator.VoiceBrain_ActionFailed) { IsClosable = false };
        Settings.Own(failed);
        Settings.Bind(vm, nameof(vm.IsActionFailed), static s => s.IsActionFailed, on => failed.IsOpen = on);
        stack.Append(failed.Root);
        status.Root.Add(stack);

        AddSyncGroup();

        var empty = AddGroup(null, WinoSettingsRows.Action(Translator.VoiceBrain_Empty_Title, Translator.VoiceBrain_Empty_SharedDescription, WinoIconGlyph.Lightbulb));
        void UpdateEmpty() => empty.Root.SetVisible(vm.IsEmpty);
        Settings.Bind(vm, nameof(vm.IsEmpty), static s => s.IsEmpty, _ => UpdateEmpty());
        Settings.Bind(vm, nameof(vm.HasContent), static s => s.HasContent, _ => UpdateEmpty());

        AddFactGroup(Translator.VoiceBrain_Group_People, vm.People, UpdateEmpty);
        AddFactGroup(Translator.VoiceBrain_Group_Accounts, vm.Accounts, UpdateEmpty);
        AddFactGroup(Translator.VoiceBrain_Group_Folders, vm.Folders, UpdateEmpty);
        AddFactGroup(Translator.VoiceBrain_Group_Defaults, vm.Defaults, UpdateEmpty);

        var sections = Page.AddGroup(Translator.VoiceBrain_Group_Mailboxes);
        Settings.Collection(vm.Sections, () =>
        {
            sections.Clear();
            foreach (var section in vm.Sections.ToList())
                sections.Add(WinoSettingsRows.Action(section.Title, section.Detail, WinoIconGlyph.Mail));
            UpdateEmpty();
        });

        var deleteAll = Settings.Button(Translator.VoiceBrain_DeleteAll_Button, vm.DeleteEverythingCommand, destructive: true);
        WinoA11y.Label(deleteAll, Translator.VoiceBrain_DeleteAll_Title);
        var deleteRow = WinoSettingsRows.Action(Translator.VoiceBrain_DeleteAll_Title, Translator.VoiceBrain_DeleteAll_BackupDescription, WinoIconGlyph.Delete);
        WinoSettingsRows.Suffix(deleteRow, deleteAll);
        Settings.Visible(AddGroup(Translator.VoiceBrain_Group_Forget, deleteRow).Root, vm, nameof(vm.HasLoaded), static s => s.HasLoaded);
    }

    /// <summary>Memory sync: on or off with its state, and the two answers when the server copy was made with another password.</summary>
    private void AddSyncGroup()
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(vm.SyncTitle, vm.SyncDescription, WinoIconGlyph.Cloud);
        Settings.Bind(vm, nameof(vm.SyncTitle), static s => s.SyncTitle, title => row.SetTitle(title));
        Settings.Subtitle(row, vm, nameof(vm.SyncDescription), static s => s.SyncDescription);

        var spinner = Adw.Spinner.New();
        spinner.SetSizeRequest(16, 16);
        WinoA11y.Label(spinner, Translator.VoiceBrain_Backup_Header);
        WinoSettingsRows.Suffix(row, Settings.Visible(spinner, vm, nameof(vm.IsSyncBusy), static s => s.IsSyncBusy));
        WinoSettingsRows.Suffix(row, Settings.Visible(Settings.Button(Translator.VoiceBrain_Sync_TurnOn_Button, vm.TurnOnSyncCommand, suggested: true),
            vm, nameof(vm.CanTurnOnNew), static s => s.CanTurnOnNew));
        WinoSettingsRows.Suffix(row, Settings.Visible(Settings.Button(Translator.VoiceBrain_Sync_ChangePassword_Button, vm.ChangeSyncPasswordCommand),
            vm, nameof(vm.IsSyncOn), static s => s.IsSyncOn));
        WinoSettingsRows.Suffix(row, Settings.Visible(Settings.Button(Translator.VoiceBrain_Sync_TurnOff_Button, vm.TurnOffSyncCommand),
            vm, nameof(vm.IsSyncOn), static s => s.IsSyncOn));

        var stack = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        var found = new WinoInfoBar(WinoInfoBarSeverity.Informational, Translator.VoiceBrain_Backup_Found_Title, Translator.VoiceBrain_Backup_Found_Message)
        {
            IsClosable = false,
            ActionTitle = Translator.VoiceBrain_Backup_Restore
        };
        Settings.Own(found);
        found.ActionInvoked += _ => Execute(vm.RestoreBackupCommand);
        Settings.Bind(vm, nameof(vm.HasBackupToRestore), static s => s.HasBackupToRestore, on => found.IsOpen = on);
        stack.Append(found.Root);
        var startNew = Settings.Button(Translator.VoiceBrain_Backup_StartNew, vm.StartNewBackupCommand);
        startNew.SetHalign(Gtk.Align.Start);
        stack.Append(Settings.Visible(startNew, vm, nameof(vm.HasBackupToRestore), static s => s.HasBackupToRestore));

        var mismatch = new WinoInfoBar(WinoInfoBarSeverity.Warning, Translator.VoiceBrain_Backup_WrongPassword_Title, Translator.VoiceBrain_Backup_WrongPassword_Message)
        {
            IsClosable = false,
            ActionTitle = Translator.VoiceBrain_Sync_EnterPassword_Button
        };
        Settings.Own(mismatch);
        mismatch.ActionInvoked += _ => Execute(vm.EnterSyncPasswordCommand);
        Settings.Bind(vm, nameof(vm.IsSyncPasswordMismatch), static s => s.IsSyncPasswordMismatch, on => mismatch.IsOpen = on);
        stack.Append(mismatch.Root);
        var replace = Settings.Button(Translator.VoiceBrain_Backup_Replace, vm.ReplaceServerCopyCommand);
        replace.SetHalign(Gtk.Align.Start);
        stack.Append(Settings.Visible(replace, vm, nameof(vm.IsSyncPasswordMismatch), static s => s.IsSyncPasswordMismatch));

        var failed = new WinoInfoBar(WinoInfoBarSeverity.Error, null, Translator.VoiceBrain_Sync_Failed) { IsClosable = false };
        Settings.Own(failed);
        Settings.Bind(vm, nameof(vm.IsSyncFailed), static s => s.IsSyncFailed, on => failed.IsOpen = on);
        stack.Append(failed.Root);

        var bars = WinoSettingsRows.Custom(stack);
        void UpdateBars() => bars.SetVisible(vm.HasBackupToRestore || vm.IsSyncPasswordMismatch || vm.IsSyncFailed);
        Settings.Bind(vm, nameof(vm.IsSyncPasswordMismatch), static s => s.IsSyncPasswordMismatch, _ => UpdateBars());
        Settings.Bind(vm, nameof(vm.IsSyncFailed), static s => s.IsSyncFailed, _ => UpdateBars());
        Settings.Bind(vm, nameof(vm.HasBackupToRestore), static s => s.HasBackupToRestore, _ => UpdateBars());

        AddGroup(Translator.VoiceBrain_Backup_Header, row, bars);
    }

    /// <summary>One group of learned facts; each row forgets its fact.</summary>
    private void AddFactGroup(string title, ObservableCollection<VoiceBrainFactItem> items, Action changed)
    {
        var group = Page.AddGroup(title);
        SettingsBinder? rows = null;
        Settings.Collection(items, () =>
        {
            rows?.Scope.Dispose();
            var scope = rows = Settings.Child();
            group.Clear();
            foreach (var item in items.ToList())
            {
                var row = WinoSettingsRows.Action(item.Title, item.HasDetail ? item.Detail : null);
                var forget = WinoSettingsRows.GlyphButton(WinoIconGlyph.Delete, item.DeleteAutomationName);
                forget.SetTooltipText(item.DeleteAutomationName);
                scope.Own(GtkSignals.OnClicked(forget, () => Execute(item.DeleteCommand)));
                scope.Enabled(forget, item, nameof(item.IsDeleting), static i => !i.IsDeleting);
                WinoSettingsRows.Suffix(row, forget);
                group.Add(row);
            }
            changed();
        });
    }

    private static void Execute(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }
}

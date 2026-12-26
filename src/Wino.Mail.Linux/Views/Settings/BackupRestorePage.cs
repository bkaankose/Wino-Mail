using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Backup and restore (Windows BackupRestorePage): the two always-open expanders become two groups, each with a file on
/// this device and the Wino Account, and a third group imports the mail of an Outlook data file. The Wino Account rows stay insensitive while no Wino Account is signed in.
/// </summary>
internal sealed class BackupRestorePage(BackupRestorePageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<BackupRestorePageViewModel>(viewModel, services)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var backup = Page.AddGroup(Translator.SettingsBackupRestore_BackupHeader, Translator.SettingsBackupRestore_BackupDescription);
        backup.AddRange(
            Row(Translator.SettingsBackupRestore_FileTarget_Device, Translator.SettingsBackupRestore_BackupFileDescription_Device, WinoIconGlyph.Save,
                Translator.WinoAccount_Management_LocalDataExportAction, vm.ExportLocalDataCommand, account: false),
            Row(Translator.SettingsBackupRestore_WinoAccountTarget, Translator.SettingsBackupRestore_BackupWinoAccountDescription, WinoIconGlyph.Person,
                Translator.WinoAccount_Management_LocalDataExportAction, vm.ExportToWinoAccountCommand, account: true));

        var restore = Page.AddGroup(Translator.SettingsBackupRestore_RestoreHeader, Translator.SettingsBackupRestore_RestoreDescription);
        restore.AddRange(
            Row(Translator.SettingsBackupRestore_FileTarget_Device, Translator.SettingsBackupRestore_RestoreFileDescription, WinoIconGlyph.ArrowDownload,
                Translator.WinoAccount_Management_LocalDataImportAction, vm.ImportLocalDataCommand, account: false),
            Row(Translator.SettingsBackupRestore_WinoAccountTarget, Translator.SettingsBackupRestore_RestoreWinoAccountDescription, WinoIconGlyph.Person,
                Translator.WinoAccount_Management_LocalDataImportAction, vm.ImportFromWinoAccountCommand, account: true));

        var progress = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        progress.Append(Adw.Spinner.New());
        progress.Append(Gtk.Label.New(Translator.SettingsBackupRestore_InProgress));
        var busy = AddGroup(null, WinoSettingsRows.Custom(progress, Translator.SettingsBackupRestore_InProgress));
        Settings.Visible(busy.Root, vm, nameof(vm.IsDataTransferInProgress), static s => s.IsDataTransferInProgress);

        var import = Page.AddGroup(Translator.SettingsBackupRestore_ImportHeader, Translator.SettingsBackupRestore_ImportDescription);
        import.AddRange(
            Row(Translator.MailFileImport_FileTarget, Translator.MailFileImport_FileDescription, WinoIconGlyph.Mail,
                Translator.MailFileImport_ChooseFile, vm.ImportMailFileCommand, account: false),
            MailFileImportRow());
    }

    private Adw.PreferencesRow MailFileImportRow()
    {
        var vm = ViewModel;

        var status = Gtk.Label.New(string.Empty);
        status.SetXalign(0);
        status.SetWrap(true);
        Settings.Bind(vm, nameof(vm.MailFileImportStatus), static s => s.MailFileImportStatus, status.SetText);

        var bar = Gtk.ProgressBar.New();
        WinoA11y.Label(bar, Translator.SettingsBackupRestore_ImportHeader);
        Settings.Visible(bar, vm, nameof(vm.IsMailFileImportRunning), static s => s.IsMailFileImportRunning);
        Settings.Bind(vm, nameof(vm.MailFileImportPercentage), static s => s.MailFileImportPercentage, value => bar.SetFraction(value / 100));

        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        text.Append(status);
        text.Append(bar);

        var cancel = Settings.Button(Translator.Buttons_Cancel, vm.CancelMailFileImportCommand);
        cancel.SetValign(Gtk.Align.Center);
        WinoA11y.Rename(cancel, $"{Translator.Buttons_Cancel}, {Translator.SettingsBackupRestore_ImportHeader}");
        Settings.Visible(cancel, vm, nameof(vm.IsMailFileImportRunning), static s => s.IsMailFileImportRunning);

        var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        content.Append(text);
        content.Append(cancel);

        var row = WinoSettingsRows.Custom(content, Translator.SettingsBackupRestore_ImportHeader);
        return Settings.Visible(row, vm, nameof(vm.HasMailFileImportStatus), static s => s.HasMailFileImportStatus);
    }

    private Adw.ActionRow Row(string title, string description, WinoIconGlyph glyph, string action, System.Windows.Input.ICommand command, bool account)
    {
        var row = WinoSettingsRows.Action(title, description, glyph);
        var button = WinoSettingsRows.Suffix(row, Settings.Button(action, command));
        button.SetValign(Gtk.Align.Center);
        WinoA11y.Rename(button, $"{action}, {title}");
        if (account) Settings.Enabled(row, ViewModel, nameof(ViewModel.IsWinoAccountSignedIn), static s => s.IsWinoAccountSignedIn);
        return row;
    }
}

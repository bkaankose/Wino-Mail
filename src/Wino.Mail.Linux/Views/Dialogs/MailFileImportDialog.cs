using System.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.MailFileImport;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// Import from an Outlook data file (Windows MailFileImportDialog): the receiving account, the name of the new folder and
/// the folders of the file with a check box each. The file is read when the dialog opens; closing it stops the read.
/// </summary>
internal static class MailFileImportDialog
{
    private const int FolderIndent = 20;

#if DEBUG
    private static FormDialog? _open;
    private static MailFileImportDialogModel? _openModel;
#endif

    /// <summary>Main thread only. The import to start, or null when the dialog was cancelled.</summary>
    public static async Task<MailFileImportRequest?> PresentAsync(Gtk.Widget owner, MailFileImportDialogModel model)
    {
        var form = new FormDialog(Translator.MailFileImport_Title, null, Translator.Buttons_Import)
        {
            ContentWidth = 480,
            CanConfirm = () => model.CanImport,
        };

        var reading = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        var spinner = Adw.Spinner.New();
        spinner.SetSizeRequest(20, 20);
        reading.Append(spinner);
        reading.Append(Gtk.Label.New(Translator.MailFileImport_Reading));
        form.Add(reading);

        var target = form.AddGroup();
        var accounts = Gtk.StringList.New([]);
        var account = WinoSettingsRows.Combo(Translator.MailFileImport_Account);
        account.SetModel(accounts);
        target.Add(account);

        var folderName = WinoSettingsRows.Entry(Translator.MailFileImport_FolderName);
        folderName.SetMaxLength(100);
        folderName.SetText(model.RootFolderName);
        form.Own(GtkSignals.OnChanged(folderName, () => model.RootFolderName = folderName.GetText()));
        target.Add(folderName);

        var selectedCount = WinoSettingsRows.Caption(null);
        selectedCount.SetValign(Gtk.Align.Center);

        var folders = Gtk.ListBox.New();
        folders.SetSelectionMode(Gtk.SelectionMode.None);
        folders.AddCssClass("boxed-list");
        WinoA11y.Label(folders, Translator.MailFileImport_Folders);

        var scroller = Gtk.ScrolledWindow.New();
        scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroller.SetMaxContentHeight(280);
        scroller.SetPropagateNaturalHeight(true);
        scroller.SetChild(folders);

        var folderGroup = form.AddGroup(Translator.MailFileImport_Folders);
        folderGroup.SetHeaderSuffix(selectedCount);
        folderGroup.Add(scroller);

        var range = new WinoInfoBar(WinoInfoBarSeverity.Warning, null, string.Empty) { IsClosable = false };
        form.Own(range);
        form.Add(range.Root);

        var upload = form.Add(WinoSettingsRows.Caption(Translator.MailFileImport_UploadNotice));
        var otherItems = form.Add(WinoSettingsRows.Caption(Translator.MailFileImport_OtherItemsNotice));

        var filled = false;
        void Refresh()
        {
            if (model.IsReady && !filled)
            {
                filled = true;
                foreach (var item in model.Accounts) accounts.Append(item.DisplayName);
                form.Own(GtkSignals.OnNotify(account, "selected", () =>
                {
                    if (account.GetSelected() is var index && index < model.Accounts.Count) model.SelectedAccount = model.Accounts[(int)index];
                }));
                foreach (var item in model.Folders) folders.Append(Row(item, form));
                form.SetInitialFocus(account);
            }

            reading.SetVisible(model.IsReading);
            target.SetVisible(model.IsReady);
            folderGroup.SetVisible(model.IsReady);
            selectedCount.SetText(model.SelectedCountText);
            range.Message = model.RangeNotice;
            range.Root.SetVisible(model.HasRangeNotice);
            upload.SetVisible(model.IsReady);
            otherItems.SetVisible(model.IsReady && model.HasOtherItems);
            form.PrimaryVisible = !model.HasError;
            form.ShowError(model.ErrorMessage);
            form.Refresh();
        }

        // Picking a folder with many folders in it changes the model once per folder.
        var coalescer = new MainLoop.Coalescer(Refresh);
        form.Own(coalescer);
        PropertyChangedEventHandler changed = (_, _) => coalescer.Request();
        model.PropertyChanged += changed;
        form.Own(new ActionDisposable(() => model.PropertyChanged -= changed));
        Refresh();

        using var cancellation = new CancellationTokenSource();
#if DEBUG
        _open = form;
        _openModel = model;
#endif
        try
        {
            var result = form.PresentAsync(owner);
            _ = model.LoadAsync(cancellation.Token);
            return await result ? model.CreateRequest() : null;
        }
        finally
        {
            cancellation.Cancel();
#if DEBUG
            if (ReferenceEquals(_open, form))
            {
                _open = null;
                _openModel = null;
            }
#endif
        }
    }

    private static Adw.ActionRow Row(MailFileImportFolderItem item, FormDialog form)
    {
        var row = Adw.ActionRow.New();
        row.SetUseMarkup(false);
        row.SetTitle(item.Name);
        row.SetTitleLines(1);

        var check = Gtk.CheckButton.New();
        check.SetValign(Gtk.Align.Center);
        check.SetMarginStart(item.Depth * FolderIndent);
        check.SetActive(item.IsSelected);
        WinoA11y.Label(check, item.ToString());
        row.AddPrefix(check);
        row.SetActivatableWidget(check);

        var count = Gtk.Label.New(item.MailCountText);
        count.AddCssClass("dim-label");
        WinoSettingsRows.Suffix(row, count);

        form.Own(GtkSignals.OnToggled(check, () => item.IsSelected = check.GetActive()));
        PropertyChangedEventHandler changed = (_, _) => check.SetActive(item.IsSelected);
        item.PropertyChanged += changed;
        form.Own(new ActionDisposable(() => item.PropertyChanged -= changed));
        return row;
    }

#if DEBUG
    internal static string DebugDescribe()
    {
        if (_open is null || _openModel is not { } model) return "no mail file import dialog open\n";
        var text = new System.Text.StringBuilder();
        text.Append($"reading={model.IsReading} ready={model.IsReady} can={model.CanImport} error='{_open.ErrorText}' name='{model.RootFolderName}' account='{model.SelectedAccount}' count='{model.SelectedCountText}' range='{model.RangeNotice}'\n");
        foreach (var item in model.Folders) text.Append($"{new string(' ', item.Depth * 2)}{item} picked={item.IsSelected}\n");
        return text.ToString();
    }

    /// <summary>Picks or leaves out a folder: AT-SPI offers no action on a GTK 4 check button.</summary>
    internal static bool DebugToggle(string name)
    {
        if (_openModel?.Folders.FirstOrDefault(item => item.Name == name) is not { } folder) return false;
        folder.IsSelected = !folder.IsSelected;
        return true;
    }

    internal static void DebugConfirm() => _open?.DebugConfirm();
#endif
}

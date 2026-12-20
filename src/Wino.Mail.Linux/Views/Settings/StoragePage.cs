using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Storage (Windows StoragePage): the overall download and search state, one expander per account with its state and
/// the user's deletion of downloaded mail, and the search index with its rebuild. States only: no counts or sizes.
/// </summary>
internal sealed class StoragePage(StoragePageViewModel viewModel, WinoViewServices services, IPictureStorageService pictures)
    : SettingsPageView<StoragePageViewModel>(viewModel, services)
{
    private WinoSettingsGroup? _accounts;
    private SettingsBinder? _rows;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var health = WinoSettingsRows.Action(vm.HealthTitle, vm.HealthDescription);
        health.SetSubtitleLines(0);
        var healthIcon = Gtk.Stack.New();
        healthIcon.SetValign(Gtk.Align.Center);
        healthIcon.AddNamed(StateImage("dialog-error-symbolic", "error"), nameof(StorageHealthState.NeedsAttention));
        var working = Adw.Spinner.New();
        working.SetSizeRequest(24, 24);
        healthIcon.AddNamed(working, nameof(StorageHealthState.Working));
        healthIcon.AddNamed(StateImage("media-playback-pause-symbolic", "warning"), nameof(StorageHealthState.Paused));
        healthIcon.AddNamed(StateImage("object-select-symbolic", "success"), nameof(StorageHealthState.UpToDate));
        health.AddPrefix(healthIcon);
        Settings.Bind(vm, nameof(vm.HealthState), static s => s.HealthState, state =>
        {
            health.SetTitle(vm.HealthTitle);
            health.SetSubtitle(vm.HealthDescription);
            healthIcon.SetVisibleChildName(state == StorageHealthState.Rebuilding ? nameof(StorageHealthState.Working) : state.ToString());
        });
        var healthGroup = AddGroup(null, health);
        healthGroup.Root.SetVisible(vm.IsSyncHealthAvailable);

        _accounts = Page.AddGroup(vm.IsSyncHealthAvailable ? Translator.SettingsStorage_AccountsHeader : null);
        Settings.Collection(vm.AccountStorageItems, RebuildAccounts);

        if (!vm.IsSearchIndexAvailable) return;

        var index = WinoSettingsRows.Action(Translator.SettingsStorage_SearchIndex_Title, Translator.SettingsStorage_SearchIndex_Description, WinoIconGlyph.Find);
        index.SetSubtitleLines(0);
        var indexSpinner = Settings.Visible(WinoSettingsRows.Suffix(index, Adw.Spinner.New()), vm, nameof(vm.IsIndexProgressVisible), static s => s.IsIndexProgressVisible);
        indexSpinner.SetSizeRequest(16, 16);
        var indexPill = WinoSettingsRows.Suffix(index, Pill());
        Settings.Bind(vm, nameof(vm.IndexPillText), static s => s.IndexPillText, _ => ApplyPill(indexPill, vm.IndexPillText, vm.IndexTone));
        WinoSettingsRows.Suffix(index, Settings.Button(Translator.SettingsStorage_SearchIndex_Rebuild, vm.RebuildIndexCommand));
        AddGroup(Translator.SettingsStorage_SearchHeader, index);
    }

    protected override Task NavigateAsync(NavigationMode mode, object? parameter) => ViewModel.InitializeNavigationAsync(mode, parameter);

    private void RebuildAccounts()
    {
        if (_accounts is null) return;
        _rows?.Scope.Dispose();
        _accounts.Clear();
        var rows = _rows = Settings.Child();
        foreach (var item in ViewModel.AccountStorageItems.ToList())
        {
            static bool Idle(AccountStorageItemViewModel i) => !i.IsBusy;

            var deleteAll = WinoSettingsRows.Action(Translator.SettingsStorage_DeleteAll_Title, Translator.SettingsStorage_DeleteAll_Description);
            WinoSettingsRows.Suffix(deleteAll, rows.Button(Translator.SettingsStorage_DeleteAll_Button, item.DeleteAllCommand, () => item, destructive: true));
            rows.Enabled(deleteAll, item, nameof(item.IsBusy), Idle);

            // Four buttons beside the text do not fit a narrow window, so they wrap in a row of their own.
            var olderTitle = rows.Enabled(WinoSettingsRows.Action(Translator.SettingsStorage_DeleteOld_Title, Translator.SettingsStorage_DeleteOld_Description),
                item, nameof(item.IsBusy), Idle);
            var buttons = Adw.WrapBox.New();
            buttons.SetChildSpacing(8);
            buttons.SetLineSpacing(8);
            buttons.Append(rows.Button(Translator.SettingsStorage_DeleteOld_1Month, item.DeleteOneMonthCommand, () => item));
            buttons.Append(rows.Button(Translator.SettingsStorage_DeleteOld_3Months, item.DeleteThreeMonthsCommand, () => item));
            buttons.Append(rows.Button(Translator.SettingsStorage_DeleteOld_6Months, item.DeleteSixMonthsCommand, () => item));
            buttons.Append(rows.Button(Translator.SettingsStorage_DeleteOld_1Year, item.DeleteYearCommand, () => item));
            var older = rows.Enabled(WinoSettingsRows.Custom(buttons, Translator.SettingsStorage_DeleteOld_Title), item, nameof(item.IsBusy), Idle);

            var name = item.AccountName ?? string.Empty;
            var expander = WinoSettingsRows.Expander(name, null, WinoIconGlyph.None, false, deleteAll, olderTitle, older);
            var icon = new WinoAccountIcon(28) { Account = MailAccountIconInfoFactory.Create(item.Account, pictures), AccessibleName = name };
            expander.AddPrefix(icon.Root);

            if (ViewModel.IsSyncHealthAvailable)
            {
                // GNOME shows ongoing work with a spinner; the pill carries the state in words and color.
                var spinner = WinoSettingsRows.Suffix(expander, Adw.Spinner.New());
                spinner.SetSizeRequest(16, 16);
                var pill = WinoSettingsRows.Suffix(expander, Pill());
                if (item.SignInCommand is { } signIn)
                    rows.Visible(WinoSettingsRows.Suffix(expander, rows.Button(Translator.SettingsStorage_SignIn, signIn, () => item, suggested: true)),
                        item, nameof(item.IsSignInVisible), static i => i.IsSignInVisible);

                rows.Bind(item, nameof(item.DownloadStatus), static i => i.DownloadStatus, _ =>
                {
                    expander.SetSubtitle(item.HasStatus ? $"{item.AccountAddress}\n{item.StatusText}" : item.AccountAddress);
                    spinner.SetVisible(item.State == Core.Domain.Models.MimeBackfill.AccountDownloadState.Downloading);
                    pill.SetVisible(item.HasStatus);
                    ApplyPill(pill, item.PillText, item.Tone);
                });
            }
            else
            {
                rows.Subtitle(expander, item, nameof(item.SizeDescription), static i => i.SizeDescription);
            }

            _accounts.Add(expander);
        }
    }

    private static Gtk.Image StateImage(string iconName, string cssClass)
    {
        var image = Gtk.Image.NewFromIconName(iconName);
        image.SetPixelSize(24);
        image.AddCssClass(cssClass);
        return image;
    }

    private static Gtk.Label Pill()
    {
        var label = Gtk.Label.New(string.Empty);
        label.AddCssClass("caption-heading");
        label.SetValign(Gtk.Align.Center);
        return label;
    }

    // Accent text is left uncoloured: with an orange or red system accent it reads like an error.
    private static readonly string[] ToneClasses = ["dim-label", "", "warning", "error", "success"];

    private static void ApplyPill(Gtk.Label pill, string text, StorageStatusTone tone)
    {
        pill.SetText(text);
        foreach (var cssClass in ToneClasses)
        {
            if (cssClass.Length > 0) pill.RemoveCssClass(cssClass);
        }

        if (ToneClasses[(int)tone] is { Length: > 0 } toneClass) pill.AddCssClass(toneClass);
    }
}

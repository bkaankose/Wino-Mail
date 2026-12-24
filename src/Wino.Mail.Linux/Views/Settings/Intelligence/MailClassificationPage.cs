using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings.Intelligence;

/// <summary>
/// Smart labels and the daily briefing per mailbox (Windows MailClassificationPage, macOS
/// MailClassificationPageViewController): the data error, the consent warning with a way to the Intelligence page, the
/// briefing entry and one row per mailbox with its switch; a row of a mailbox on this device opens its management page.
/// </summary>
internal sealed class MailClassificationPage(WinoAccountManagementPageViewModel viewModel, WinoViewServices services, IPictureStorageService pictures)
    : SettingsPageView<WinoAccountManagementPageViewModel>(viewModel, services)
{
    private WinoSettingsGroup? _mailboxes;
    private SettingsBinder? _rows;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var bars = Page.AddGroup();
        bars.HidesWhenEmpty = false;
        var stack = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        var error = new WinoInfoBar(WinoInfoBarSeverity.Error);
        Settings.Own(error);
        Settings.Bind(vm, nameof(vm.IntelligenceDataError), static s => s.IntelligenceDataError, text =>
        {
            error.Message = text ?? string.Empty;
            error.IsOpen = !string.IsNullOrWhiteSpace(text);
        });
        var consent = new WinoInfoBar(WinoInfoBarSeverity.Warning, null, Translator.WinoAccount_IntelligenceConsentNotGranted)
        {
            ActionTitle = Translator.WinoIntelligence_Privacy_Title
        };
        Settings.Own(consent);
        consent.ActionInvoked += _ => Execute(vm.OpenIntelligencePageCommand, null);
        Settings.Bind(vm, nameof(vm.IsConsentGranted), static s => s.IsConsentGranted, granted => consent.IsOpen = !granted);
        stack.Append(error.Root);
        stack.Append(consent.Root);
        bars.Root.Add(stack);

        var open = WinoA11y.Rename(Settings.Button(Translator.Buttons_Open, vm.OpenDailyBriefingCommand), $"{Translator.Buttons_Open} {Translator.WinoIntelligence_Briefing_OpenTitle}");
        open.SetValign(Gtk.Align.Center);
        var briefing = WinoSettingsRows.Action(Translator.WinoIntelligence_Briefing_OpenTitle, Translator.WinoIntelligence_Briefing_OpenDescription, WinoIconGlyph.DailyBriefing);
        WinoSettingsRows.Suffix(briefing, open);
        AddGroup(null, briefing);

        _mailboxes = Page.AddGroup(Translator.WinoIntelligence_MailAccountsHeader);
        Settings.Collection(vm.IntelligenceMailboxes, Rebuild);
#if DEBUG
        Current = this;
#endif
    }

    protected override Task NavigateAsync(NavigationMode mode, object? parameter) => ViewModel.InitializeAsync(mode, parameter!);

    protected override Task DeactivateAsync()
    {
#if DEBUG
        if (ReferenceEquals(Current, this)) Current = null;
#endif
        return base.DeactivateAsync();
    }

    private void Rebuild()
    {
        if (_mailboxes is not { } group) return;
        _rows?.Scope.Dispose();
        var rows = _rows = Settings.Child();
        group.Clear();
        foreach (var item in ViewModel.IntelligenceMailboxes.ToList()) group.Add(MailboxRow(item, rows));
    }

    /// <summary>
    /// One mail account (Windows SmartLabelsMailboxTemplate): its setup status, Set up while it is not set up (enabled after
    /// the first synchronization and with Intelligence access), Disconnect once it is; a set-up row opens its details.
    /// </summary>
    private Adw.ActionRow MailboxRow(WinoIntelligenceMailboxItemViewModel item, SettingsBinder rows)
    {
        var row = WinoSettingsRows.Action(item.Address, item.SetupStatusText);
        var icon = new WinoAccountIcon(28)
        {
            Account = item.Account is not null
                ? MailAccountIconInfoFactory.Create(item.Account, pictures)
                : MailAccountIconInfoFactory.CreateProviderFallback(item.ProviderType, item.SpecialProvider),
            AccessibleName = item.Address,
        };
        row.AddPrefix(icon.Root);
        rows.Subtitle(row, item, nameof(item.SetupStatusText), static i => i.SetupStatusText);

        var setup = Gtk.Button.NewWithLabel(Translator.IntelligenceSetup_SetupButton);
        setup.AddCssClass("suggested-action");
        setup.SetValign(Gtk.Align.Center);
        WinoA11y.Label(setup, item.SetupButtonName);
        rows.Visible(setup, item, nameof(item.IsSetupButtonVisible), static i => i.IsSetupButtonVisible);
        rows.Enabled(setup, item, nameof(item.CanSetUp), static i => i.CanSetUp);
        rows.Own(GtkSignals.OnClicked(setup, () => Execute(item.SetupCommand, item)));
        WinoSettingsRows.Suffix(row, setup);

        var disconnect = Gtk.Button.NewWithLabel(Translator.IntelligenceSetup_DisconnectButton);
        disconnect.SetValign(Gtk.Align.Center);
        WinoA11y.Label(disconnect, item.DisconnectButtonName);
        rows.Visible(disconnect, item, nameof(item.IsSetUp), static i => i.IsSetUp);
        rows.Enabled(disconnect, item, nameof(item.CanDisconnect), static i => i.CanDisconnect);
        rows.Own(GtkSignals.OnClicked(disconnect, () => Execute(item.DisconnectCommand, item)));
        WinoSettingsRows.Suffix(row, disconnect);

        if (item.OpenCommand is { } openCommand)
        {
            var open = WinoSettingsRows.Suffix(row, WinoSettingsRows.ChevronButton($"{Translator.Buttons_Open} {item.Address}"));
            rows.Visible(open, item, nameof(item.CanOpenDetails), static i => i.CanOpenDetails);
            rows.Bind(item, nameof(item.CanOpenDetails), static i => i.CanOpenDetails, canOpen => row.SetActivatableWidget(canOpen ? open : null));
            rows.Own(GtkSignals.OnClicked(open, () => Execute(openCommand, item)));
        }
        return row;
    }

    private static bool Execute(System.Windows.Input.ICommand? command, object? parameter)
    {
        if (command?.CanExecute(parameter) != true) return false;
        command.Execute(parameter);
        return true;
    }

#if DEBUG
    internal static MailClassificationPage? Current { get; private set; }

    internal string Describe()
        => $"consent={ViewModel.IsConsentGranted} mailboxes={ViewModel.IntelligenceMailboxes.Count} rows={_mailboxes?.Count ?? 0} "
           + string.Join(" ", ViewModel.IntelligenceMailboxes.Select(static m => $"[{m.Address} setUp={m.IsSetUp} canSetUp={m.CanSetUp} canDisconnect={m.CanDisconnect} status='{m.SetupStatusText}']"));
#endif
}

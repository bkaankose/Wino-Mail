using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Smart Labels and Daily Briefing (Windows MailClassificationPage, Mac MailClassificationPageViewController) on the shared
/// WinoAccountManagementPageViewModel: Open daily briefing, then one row per mail account with its Wino Intelligence state
/// under the address. An account that is not set up has Set up at the trailing edge; a set-up account opens its details
/// page, and a long press offers Disconnect.
/// </summary>
public sealed class MailClassificationPageViewController(WinoAccountManagementPageViewModel viewModel, IPictureStorageService pictures,
    IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<WinoAccountManagementPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private readonly WinoSettingsGroup _accounts = new(Translator.WinoIntelligence_MailAccountsHeader);
    private BindingScope? _rowScope;
    private bool _rebuildQueued;

    public string? PageTitle => Translator.SemanticIndex_Title;
    /// <summary>The title is fixed.</summary>
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var dataError = InfoBar(WinoInfoBarSeverity.Error, null, null);
        Bind.Bind(vm, nameof(vm.IntelligenceDataError), s => s.IntelligenceDataError, text => { dataError.Message = text; dataError.Hidden = string.IsNullOrWhiteSpace(text); });
        Add(dataError);

        var consent = InfoBar(WinoInfoBarSeverity.Informational, null, Translator.WinoAccount_IntelligenceConsentNotGranted);
        consent.AccessibilityIdentifier = "SmartLabelsConsentRequiredInfoBar";
        consent.ActionTitle = Translator.WinoIntelligence_Privacy_Title;
        EventHandler openPrivacy = (_, _) => { if (vm.OpenIntelligencePageCommand.CanExecute(null)) vm.OpenIntelligencePageCommand.Execute(null); };
        consent.ActionInvoked += openPrivacy;
        Bindings.Own(new ActionDisposable(() => consent.ActionInvoked -= openPrivacy));
        Add(Bind.Visible(consent, vm, nameof(vm.IsConsentGranted), s => !s.IsConsentGranted));

        var briefing = CommandRow(Translator.WinoIntelligence_Briefing_OpenTitle, vm.OpenDailyBriefingCommand);
        briefing.AccessibilityIdentifier = "SmartLabelsOpenBriefingButton";
        AddGroup(null, briefing);

        _accounts.AccessibilityIdentifier = "SmartLabelsAccountList";
        Add(_accounts);
        Bind.Collection(vm.IntelligenceMailboxes, QueueRebuild);
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
        => await ViewModel.InitializeAsync(mode, parameter);

    /// <summary>A snapshot apply clears and refills the collection; the rows are rebuilt once per batch.</summary>
    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        BeginInvokeOnMainThread(() =>
        {
            _rebuildQueued = false;
            if (!Bindings.IsDisposed) Rebuild();
        });
    }

    private void Rebuild()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        var scope = _rowScope;
        var rows = Bind.Child(scope);
        _accounts.Clear();
        foreach (var item in ViewModel.IntelligenceMailboxes.ToList()) _accounts.Add(MailboxRow(item, rows, scope));
        _accounts.Hidden = _accounts.RowCount == 0;
    }

    private WinoSettingsRow MailboxRow(WinoIntelligenceMailboxItemViewModel item, SettingsBinder rows, BindingScope scope)
    {
        var icon = new WinoAccountIconView(28)
        {
            Account = item.Account is not null
                ? MailAccountIconInfoFactory.Create(item.Account, pictures)
                : MailAccountIconInfoFactory.CreateProviderFallback(item.ProviderType, item.SpecialProvider)
        };

        var setup = new SettingsPillButton(Translator.IntelligenceSetup_SetupButton) { AccessibilityIdentifier = item.SetupAutomationId };
        WinoAccessibility.Label(setup, item.SetupButtonName);
        rows.OnActivated(setup, () => Execute(item.SetupCommand, item));

        // The row lets its trailing view grow on wide pages; the button keeps its own width at the trailing edge.
        var setupSlot = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        setupSlot.AddSubview(setup);
        NSLayoutConstraint.ActivateConstraints(
        [
            setup.TrailingAnchor.ConstraintEqualTo(setupSlot.TrailingAnchor),
            setup.LeadingAnchor.ConstraintGreaterThanOrEqualTo(setupSlot.LeadingAnchor),
            setup.TopAnchor.ConstraintEqualTo(setupSlot.TopAnchor),
            setup.BottomAnchor.ConstraintEqualTo(setupSlot.BottomAnchor)
        ]);
        var compact = setupSlot.WidthAnchor.ConstraintEqualTo(setup.WidthAnchor);
        compact.Priority = 500;
        compact.Active = true;
        setup.SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);
        var row = new WinoSettingsRow(item.Address, icon) { Trailing = setupSlot };
        row.AccessibilityIdentifier = item.ManageAutomationId;
        rows.Bind(item, nameof(item.SetupStatusText), i => i.SetupStatusText, text => row.Subtitle = text);
        rows.Bind(item, nameof(item.CanSetUp), i => i.CanSetUp, on => setup.Enabled = on);
        // Until the first sync the status line says so; the button would only cut that line short.
        rows.Bind(item, nameof(item.SetupStatusText), i => (i.IsSetUp, i.IsInitialSyncDone, i.CanOpenDetails), state =>
        {
            row.Trailing = state.IsSetUp || !state.IsInitialSyncDone ? null : setupSlot;
            row.Accessory = state.CanOpenDetails ? WinoSettingsAccessory.Chevron : WinoSettingsAccessory.None;
            row.Activates = state.CanOpenDetails;
        });
        row.Activated += (_, _) => { if (item.CanOpenDetails) Execute(item.OpenCommand, item); };

        var menu = new DisconnectMenuDelegate(item, () => Execute(item.DisconnectCommand, item));
        row.AddInteraction(new UIContextMenuInteraction(menu));
        scope.Own(new ActionDisposable(() => menu.Detach()));
        return row;
    }

    private void Execute(System.Windows.Input.ICommand? command, object? parameter)
    {
        try
        {
            if (command?.CanExecute(parameter) == true) command.Execute(parameter);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    /// <summary>A long press on a set-up account: Disconnect.</summary>
    private sealed class DisconnectMenuDelegate(WinoIntelligenceMailboxItemViewModel item, Action disconnect) : UIContextMenuInteractionDelegate
    {
        private WinoIntelligenceMailboxItemViewModel? _item = item;

        public void Detach() => _item = null;

        public override UIContextMenuConfiguration? GetConfigurationForMenu(UIContextMenuInteraction interaction, CoreGraphics.CGPoint location)
        {
            if (_item is not { IsSetUp: true } current) return null;
            return UIContextMenuConfiguration.Create(null, null, _ =>
            {
                var action = UIAction.Create(Translator.IntelligenceSetup_DisconnectButton, WinoIcons.Image(WinoIconGlyph.LinkDismiss, 17, WinoStyle.Critical), null, _ => disconnect());
                action.Attributes = current.CanDisconnect ? UIMenuElementAttributes.Destructive : UIMenuElementAttributes.Destructive | UIMenuElementAttributes.Disabled;
                return UIMenu.Create([action]);
            });
        }
    }
}

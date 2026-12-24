using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>A Wino Intelligence sub-page on the shared WinoAccountManagementPageViewModel, with one row per mailbox.</summary>
public abstract class IntelligenceSubPageViewController(WinoAccountManagementPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<WinoAccountManagementPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly NSStackView _mailboxRows = WinoLayout.VStack(4);
    private WinoSettingsGroup? _mailboxGroup;
    private BindingScope? _rowScope;
    private bool _rebuildQueued;

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
        => await ViewModel.InitializeAsync(mode, parameter!);

    /// <summary>The mailbox list; rows come from <see cref="CreateMailboxRow"/> and are rebuilt once per collection batch.</summary>
    protected NSStackView MailboxList()
    {
        _mailboxRows.Alignment = NSLayoutAttribute.Leading;
        Bind.Collection(ViewModel.IntelligenceMailboxes, QueueRebuild);
#if DEBUG
        WinoIntelligenceDebug.Current = ViewModel;
#endif
        return _mailboxRows;
    }

    /// <summary>The mailbox list under its group header; the header hides while there is no mailbox to list.</summary>
    protected void AddMailboxGroup(string title)
    {
        _mailboxGroup = AddGroup(title, MailboxList());
        _mailboxGroup.Hidden = ViewModel.IntelligenceMailboxes.Count == 0;
    }

    protected virtual NSView CreateMailboxRow(WinoIntelligenceMailboxItemViewModel item, SettingsBinder rows) => new();

    protected void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            _rebuildQueued = false;
            if (!Bindings.IsDisposed) Rebuild();
        });
    }

    private void Rebuild()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_rowScope);
        IntelligenceSettingsViews.Clear(_mailboxRows);
        foreach (var item in ViewModel.IntelligenceMailboxes.ToList())
        {
            var row = CreateMailboxRow(item, rows);
            row.TranslatesAutoresizingMaskIntoConstraints = false;
            _mailboxRows.AddArrangedSubview(row);
            row.WidthAnchor.ConstraintEqualTo(_mailboxRows.WidthAnchor).Active = true;
        }
        if (_mailboxGroup is not null) _mailboxGroup.Hidden = _mailboxRows.ArrangedSubviews.Length == 0;
    }

    protected WinoInfoBar Bar(WinoInfoBarSeverity severity, string property, Func<WinoAccountManagementPageViewModel, string?> message)
    {
        var bar = InfoBar(severity, null, null);
        Bind.Bind(ViewModel, property, message, text => { bar.Message = text; bar.Hidden = string.IsNullOrWhiteSpace(text); });
        return bar;
    }

    protected static bool Execute(System.Windows.Input.ICommand? command, object? parameter)
    {
        if (command?.CanExecute(parameter) != true) return false;
        command.Execute(parameter);
        return true;
    }
}

/// <summary>
/// Windows MailClassificationPage (Smart Labels and Daily Briefing): open the briefing, then one row per account with its
/// Wino Intelligence state and Set up or Disconnect. A set-up account's row opens its details page.
/// </summary>
public sealed class MailClassificationPageViewController(WinoAccountManagementPageViewModel viewModel, IPictureStorageService pictures,
    IDispatcher dispatcher, IWinoLogger logger) : IntelligenceSubPageViewController(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;
        Add(Bar(WinoInfoBarSeverity.Error, nameof(vm.IntelligenceDataError), s => s.IntelligenceDataError));
        var consent = InfoBar(WinoInfoBarSeverity.Warning, null, Translator.WinoAccount_IntelligenceConsentNotGranted);
        consent.ActionTitle = Translator.WinoIntelligence_Privacy_Title;
        consent.ActionInvoked += (_, _) => Execute(vm.OpenIntelligencePageCommand, null);
        Add(Bind.Visible(consent, vm, nameof(vm.IsConsentGranted), s => !s.IsConsentGranted));
        AddGroup(null, Card(Translator.WinoIntelligence_Briefing_OpenTitle, Translator.WinoIntelligence_Briefing_OpenDescription, WinoIconGlyph.DailyBriefing,
            Bind.Button(Translator.Buttons_Open, vm.OpenDailyBriefingCommand)));
        AddMailboxGroup(Translator.WinoIntelligence_MailAccountsHeader);
    }

    protected override NSView CreateMailboxRow(WinoIntelligenceMailboxItemViewModel item, SettingsBinder rows)
    {
        var setup = SettingsBinder.CreateButton(Translator.IntelligenceSetup_SetupButton, primary: true);
        WinoAccessibility.Label(setup, item.SetupButtonName);
        rows.OnActivated(setup, () => Execute(item.SetupCommand, item));
        var disconnect = SettingsBinder.CreateButton(Translator.IntelligenceSetup_DisconnectButton);
        WinoAccessibility.Label(disconnect, item.DisconnectButtonName);
        rows.OnActivated(disconnect, () => Execute(item.DisconnectCommand, item));

        // The card enables its content when it is set, so the state bindings come after it.
        var card = Card(item.Address, item.SetupStatusText, WinoIconGlyph.None, Row(setup, disconnect));
        rows.Visible(setup, item, nameof(item.IsSetupButtonVisible), i => i.IsSetupButtonVisible);
        rows.Enabled(setup, item, nameof(item.CanSetUp), i => i.CanSetUp);
        rows.Visible(disconnect, item, nameof(item.IsSetUp), i => i.IsSetUp);
        rows.Enabled(disconnect, item, nameof(item.CanDisconnect), i => i.CanDisconnect);
        card.LeadingView = IntelligenceSettingsViews.MailboxIcon(item, pictures);
        rows.Bind(item, nameof(item.SetupStatusText), i => i.SetupStatusText, text => card.Description = text);
        rows.Bind(item, nameof(item.CanOpenDetails), i => i.CanOpenDetails, open => card.IsClickable = open);
        if (item.OpenCommand is { } openDetails)
        {
            EventHandler handler = (_, _) => { if (item.CanOpenDetails) Execute(openDetails, item); };
            card.Activated += handler;
            Bindings.Own(new ActionDisposable(() => card.Activated -= handler));
        }
        return card;
    }
}

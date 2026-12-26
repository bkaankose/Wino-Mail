using Android.Views;
using Android.Widget;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.WinoAccountSettings;

/// <summary>
/// Smart Labels and Daily Briefing (Windows MailClassificationPage, Mac MailClassificationPageViewController): the
/// provider access notice, Open daily briefing, then one row per mail account with its Wino Intelligence state as the
/// summary line and Setup or Disconnect; a set-up account's row opens its details page.
/// </summary>
public sealed class MailClassificationPageFragment : SettingsPageFragment<WinoAccountManagementPageViewModel>, ISettingsPageTitleSource
{
    public string? PageTitle => Translator.SemanticIndex_PageTitle;

    private IPictureStorageService? _pictures;
    private WinoSettingsGroup? _mailboxes;
    private BindingScope? _rowScope;
    private bool _rebuildQueued;

    protected override void BuildPage()
    {
        var vm = VM;
        var services = MainApplication.Services;
        _pictures = services?.GetService<IPictureStorageService>();
        // The presenter receives "Open daily briefing"; it must exist before the request is sent.
        _ = services?.GetService<Extras.AndroidDailyBriefingPresenter>();
        _rebuildQueued = false;
        Bindings.Own(new ActionDisposable(() =>
        {
            _rowScope?.Dispose();
            _rowScope = null;
            _mailboxes = null;
        }));

        var dataError = InfoBar(WinoInfoBarSeverity.Error, null, null);
        Bind.Bind(vm, nameof(vm.IntelligenceDataError), s => s.IntelligenceDataError, text =>
        {
            dataError.Message = text;
            dataError.Visibility = string.IsNullOrWhiteSpace(text) ? ViewStates.Gone : ViewStates.Visible;
        });
        Add(dataError);

        var consent = InfoBar(WinoInfoBarSeverity.Informational, null, Translator.WinoAccount_IntelligenceConsentNotGranted);
        consent.ActionTitle = Translator.WinoIntelligence_Privacy_Title;
        EventHandler openPrivacy = (_, _) =>
        {
            try { if (vm.OpenIntelligencePageCommand.CanExecute(null)) vm.OpenIntelligencePageCommand.Execute(null); }
            catch (Exception exception) { ReportError(exception); }
        };
        consent.ActionInvoked += openPrivacy;
        Bindings.Own(new ActionDisposable(() => consent.ActionInvoked -= openPrivacy));
        Add(Bind.Visible(consent, vm, nameof(vm.IsConsentGranted), s => !s.IsConsentGranted));

        AddGroup(null, ActionCard(Translator.WinoIntelligence_Briefing_OpenTitle, vm.OpenDailyBriefingCommand));

        _mailboxes = AddGroup(Translator.WinoIntelligence_MailAccountsHeader);
        Bind.Collection(vm.IntelligenceMailboxes, QueueRebuild);
        QueueRebuild();
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        var scope = Bindings;
        Page.Post(() =>
        {
            _rebuildQueued = false;
            if (scope.IsDisposed) return;
            try { Rebuild(); }
            catch (Exception exception) { ReportError(exception); }
        });
    }

    private void Rebuild()
    {
        if (_mailboxes is not { } group) return;
        _rowScope?.Dispose();
        _rowScope = new BindingScope();
        var rows = Bind.Child(_rowScope);
        group.Clear();
        foreach (var item in VM.IntelligenceMailboxes.ToList()) group.Add(MailboxRow(item, rows));
        group.Visibility = group.Sources.Count > 0 ? ViewStates.Visible : ViewStates.Gone;
    }

    /// <summary>Account picture and address, the setup state as the summary line, Setup or Disconnect; a set-up account's row opens its page.</summary>
    private WinoSettingsCard MailboxRow(WinoIntelligenceMailboxItemViewModel item, SettingsBinder rows)
    {
        var context = Ctx;
        var icon = new WinoAccountIconView(context)
        {
            Size = WinoTokens.Dp(context, Resource.Dimension.wino_winoaccount_mailbox_icon),
            DisplayName = string.IsNullOrWhiteSpace(item.Account?.Name) ? item.Address : item.Account.Name,
            Account = item.Account is not null && _pictures is not null
                ? MailAccountIconInfoFactory.Create(item.Account, _pictures)
                : MailAccountIconInfoFactory.CreateProviderFallback(item.ProviderType, item.SpecialProvider)
        };
        var setup = rows.Views.Click(SettingsBinder.CreateButton(context, Translator.IntelligenceSetup_SetupButton, outlined: false), () => Execute(item.SetupCommand, item));
        setup.ContentDescription = item.SetupButtonName;
        var disconnect = rows.Views.Click(SettingsBinder.CreateButton(context, Translator.IntelligenceSetup_DisconnectButton), () => Execute(item.DisconnectCommand, item));
        disconnect.ContentDescription = item.DisconnectButtonName;
        var buttons = new FrameLayout(context);
        buttons.AddView(setup);
        buttons.AddView(disconnect);

        // The card enables its content when it is set, so the state bindings come after it.
        var card = new WinoSettingsCard(context, item.Address, null, WinoIconGlyph.None, buttons) { LeadingView = icon };
        rows.Bind(item, nameof(item.SetupStatusText), i => i.SetupStatusText, text => card.Description = text);
        rows.Bind(item, nameof(item.IsSetupButtonVisible), i => i.IsSetupButtonVisible, on => setup.Visibility = on ? ViewStates.Visible : ViewStates.Gone);
        rows.Bind(item, nameof(item.CanSetUp), i => i.CanSetUp, on => setup.Enabled = on);
        rows.Bind(item, nameof(item.IsSetUp), i => i.IsSetUp, on => disconnect.Visibility = on ? ViewStates.Visible : ViewStates.Gone);
        rows.Bind(item, nameof(item.CanDisconnect), i => i.CanDisconnect, on => disconnect.Enabled = on);
        // A set-up account's row opens its page; the others keep Setup on the row instead of opening a detail page.
        rows.Bind(item, nameof(item.CanOpenDetails), i => i.CanOpenDetails, open =>
        {
            card.IsClickable = open;
            card.RowKind = open ? WinoSettingsRowKind.Navigate : WinoSettingsRowKind.Plain;
        });
        if (item.OpenCommand is { } open)
        {
            EventHandler handler = (_, _) => { if (item.CanOpenDetails) Execute(open, item); };
            card.Activated += handler;
            _rowScope?.Own(new ActionDisposable(() => card.Activated -= handler));
        }
        return card;
    }

    private void Execute(System.Windows.Input.ICommand? command, object? parameter)
    {
        try { if (command?.CanExecute(parameter) == true) command.Execute(parameter); }
        catch (Exception exception) { ReportError(exception); }
    }
}

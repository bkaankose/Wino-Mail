using System.ComponentModel;
using System.Windows.Input;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Per-mailbox Wino Intelligence (Windows WinoIntelligenceManagementPage): the status bars, the Index this account
/// switch, then the indexing state and its start or cancel row, What gets indexed (folders and new mail), Show in Wino
/// (the label list on its own page, and the daily briefing) and the delete of the indexed data. The navigation title
/// follows the mailbox address.
/// </summary>
public sealed class WinoIntelligenceManagementPageViewController(WinoIntelligenceManagementPageViewModel viewModel,
    IIntelligenceCoverageHandoff coverageHandoff, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<WinoIntelligenceManagementPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private WinoSettingsRow? _labelsRow;

    public string? PageTitle => string.IsNullOrWhiteSpace(ViewModel.AccountAddress) ? Translator.SemanticIndex_Title : ViewModel.AccountAddress;
    public event EventHandler? PageTitleChanged;

    private void Watch<TValue>(Func<WinoIntelligenceManagementPageViewModel, TValue> read, Action<TValue> apply)
        => Bindings.Own(new AnyPropertyBinding<WinoIntelligenceManagementPageViewModel, TValue>(ViewModel, read, apply, Dispatcher, ReportError));

    protected override void BuildPage()
    {
        var vm = ViewModel;
        Bind.Bind(vm, nameof(vm.AccountAddress), s => s.AccountAddress, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));

        var spinner = IntelligenceViews.Spinner();
        var updating = Row(spinner, WinoStyle.Label(Translator.WinoIntelligence_Updating, WinoStyle.Body, WinoStyle.PrimaryText));
        // Only a slow network refresh shows the row, so a quick one does not shift the rows.
        var showUpdating = IntelligenceViews.DelayedProgressRow(updating, spinner, () => !Bindings.IsDisposed);
        Watch(s => s.IsRemoteRefreshInProgress, showUpdating);
        Add(updating);
        Add(Bar(s => s.HasPurchaseStatus ? s.PurchaseStatusMessage : null, WinoInfoBarSeverity.Informational, Translator.WinoAccount_Management_RefreshPurchases, vm.RetryRemoteRefreshCommand));
        // Windows: only the remote-refresh error bar is IsClosable="True"; the others are not closable.
        Add(Bar(s => s.HasRemoteRefreshError ? s.RemoteRefreshError : null, WinoInfoBarSeverity.Warning, Translator.Buttons_Retry, vm.RetryRemoteRefreshCommand, closable: true));
        Add(StatusBar());
        Add(Bar(s => s.ShouldShowEverythingWarning ? Translator.SemanticIndex_EverythingWarning : null, WinoInfoBarSeverity.Warning));

        var (indexRow, indexSwitch) = ApplyingSwitchRow(vm, Translator.Mobile_SmartMailbox_IndexThisAccount, nameof(vm.IsSemanticIndexingEnabled),
            s => s.IsSemanticIndexingEnabled, (s, on) => s.SetSemanticIndexingEnabledAsync(on), emphasized: true);
        Watch(s => s.CanChangeSemanticIndexingState, on => indexSwitch.Enabled = on);
        AddGroup(null, indexRow);

        var state = Group(null, StateRows(vm).ToArray());
        Watch(s => (s.PlanCardDescription, s.IsJobActive), value => state.Footer = value.PlanCardDescription);
        Watch(s => s.IsEnabledContentVisible, on => state.Hidden = !on);
        Add(state);

        var coverage = Group(Translator.SemanticIndex_CoverageGroupTitle, FolderRow(vm), NewMailRow(vm));
        Watch(s => s.IsEnabledContentVisible, on => coverage.Hidden = !on);
        Add(coverage);

        _labelsRow = SubPageRow(Translator.SemanticIndex_IntelligenceIndicatorsTitle, null, BuildIndicatorsPage);
        var (briefing, briefingSwitch) = ApplyingSwitchRow(vm, Translator.DailyBriefing_Title, nameof(vm.IsDailyBriefingEnabled),
            s => s.IsDailyBriefingEnabled, (s, on) => s.SetDailyBriefingEnabledAsync(on));
        Watch(s => s.CanChangeIntelligencePreferences, on => briefingSwitch.Enabled = on);
        var features = Group(Translator.Mobile_SmartMailbox_ShowInWino, _labelsRow, briefing);
        Watch(s => s.IsFeaturesGroupVisible, on => features.Hidden = !on);
        Add(features);
        RefreshLabelsValue();

        var delete = CommandRow(Translator.Mobile_SmartMailbox_DeleteIndexedData, vm.WipeIntelligenceDataCommand, destructive: true);
        var data = Group(null, delete);
        data.Footer = Translator.Mobile_SmartMailbox_DeviceFooter;
        Watch(s => s.IsIndexedDataGroupVisible, on => data.Hidden = !on);
        Add(data);

        Bind.Collection(vm.IntelligenceIndicatorSettings, RefreshLabelsValue);
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        RefreshLabelsValue();
    }

    /// <summary>
    /// Windows keeps this page cached so the coverage editor can hand its result back on Back. The Settings sheet
    /// builds a new page, so on Back the page loads first and then applies the handoff (the Mac flow).
    /// </summary>
    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        if (mode != NavigationMode.Back || !coverageHandoff.TryTake(out var result) || result is null)
        {
            await ViewModel.InitializeAsync(mode, parameter);
            return;
        }
        await ViewModel.InitializeAsync(NavigationMode.New, parameter);
        coverageHandoff.Publish(result);
        await ViewModel.InitializeAsync(NavigationMode.Back, parameter);
    }

    /// <summary>The indexed count, then Cancel indexing while a job runs, otherwise the Start button with the plan.</summary>
    private List<UIView> StateRows(WinoIntelligenceManagementPageViewModel vm)
    {
        var indexed = InfoRow(Translator.Mobile_SmartMailbox_Indexed, null);
        Bind.Bind(vm, nameof(vm.IndexedMessageCountDetail), s => s.IndexedMessageCountDetail, text => indexed.Value = string.IsNullOrWhiteSpace(text) ? null : text);

        var cancel = CommandRow(Translator.SemanticIndex_CancelIndexing, vm.CancelIndexingCommand);
        Bind.Visible(cancel, vm, nameof(vm.IsJobActive), s => s.IsJobActive);

        var start = ActionRowFor(vm.StartButtonText, () => Run(vm.StartIndexingCommand));
        Watch(s => (s.StartButtonText, s.IsJobActive), value =>
        {
            start.Title = value.StartButtonText ?? string.Empty;
            start.Hidden = value.IsJobActive;
        });
        return [indexed, cancel, start];
    }

    private WinoSettingsRow FolderRow(WinoIntelligenceManagementPageViewModel vm)
    {
        var folders = NavigationRow(Translator.Mobile_AccountMail_Folders, () => Run(vm.OpenCoverageEditorCommand));
        Watch(s => s.SelectedIntelligenceFoldersDescription, text => folders.Value = text);
        Watch(s => s.CanEditIntelligenceFolders, on => folders.IsRowEnabled = on);
        return folders;
    }

    private WinoSettingsRow NewMailRow(WinoIntelligenceManagementPageViewModel vm)
    {
        var mode = Bind.ChoiceRow(vm, Translator.SemanticIndex_CoverageNewMailTitle,
            new string[] { Translator.SemanticIndex_AutomaticNewMessages, Translator.SemanticIndex_ManualNewMessages },
            nameof(vm.NewMessageModeIndex), s => s.NewMessageModeIndex, (s, v) => s.NewMessageModeIndex = v);
        Watch(s => s.IsCoverageEditable, on => mode.IsRowEnabled = on);
        return mode;
    }

    /// <summary>The label list: one switch per label, each applied through the ViewModel and reverted when refused.</summary>
    private void BuildIndicatorsPage()
    {
        var vm = ViewModel;
        var rows = ViewModel.IntelligenceIndicatorSettings.ToList()
            .Select(item => ApplyingSwitchRow(item, item.DisplayName, nameof(item.IsVisible), i => i.IsVisible,
                async (i, on) =>
                {
                    i.IsBusy = true;
                    try
                    {
                        i.IsVisible = await vm.SetIntelligenceIndicatorVisibilityAsync(i.Identifier, on);
                        return i.IsVisible;
                    }
                    finally { i.IsBusy = false; }
                }).Row)
            .ToArray();
        AddSection(null, null, rows);
    }

    private void RefreshLabelsValue()
    {
        if (_labelsRow is null) return;
        var items = ViewModel.IntelligenceIndicatorSettings.ToList();
        _labelsRow.Value = string.Format(Translator.Mobile_Personalization_ModesCount, items.Count(item => item.IsVisible), items.Count);
    }

    /// <summary>
    /// A switch row whose change waits for the ViewModel: the switch shows the state the source reports, and it moves back
    /// when the change is refused or fails. Row taps toggle it like the other switch rows.
    /// </summary>
    private (WinoSettingsRow Row, UISwitch Switch) ApplyingSwitchRow<T>(T source, string title, string property, Func<T, bool> read, Func<T, bool, Task<bool>> apply, bool emphasized = false)
        where T : INotifyPropertyChanged
    {
        var toggle = new UISwitch { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoAccessibility.Label(toggle, title);
        toggle.On = read(source);
        var applying = false;
        Bind.Bind(source, property, read, on => { if (!applying) toggle.On = on; });

        async Task ApplyAsync()
        {
            if (applying || toggle.On == read(source)) return;
            applying = true;
            try { toggle.On = await apply(source, toggle.On); }
            catch (Exception exception) { ReportError(exception); }
            finally
            {
                applying = false;
                if (!Bindings.IsDisposed && toggle.Handle != IntPtr.Zero) toggle.On = read(source);
            }
        }

        Bind.OnActivated(toggle, () => _ = ApplyAsync(), UIControlEvent.ValueChanged);
        var row = new WinoSettingsRow(title) { Trailing = toggle, Activates = true, IsEmphasized = emphasized };
        row.Activated += (_, _) =>
        {
            toggle.SetState(!toggle.On, true);
            toggle.SendActionForControlEvents(UIControlEvent.ValueChanged);
        };
        return (row, toggle);
    }

    private WinoInfoBar Bar(Func<WinoIntelligenceManagementPageViewModel, string?> message, WinoInfoBarSeverity severity, string? action = null, ICommand? command = null, bool closable = false)
    {
        var bar = InfoBar(severity, null, null);
        bar.IsClosable = closable;
        Watch(message, text => { bar.Message = text; bar.Hidden = string.IsNullOrWhiteSpace(text); });
        if (action is not null && command is not null)
        {
            bar.ActionTitle = action;
            EventHandler handler = (_, _) => { if (command.CanExecute(null)) command.Execute(null); };
            bar.ActionInvoked += handler;
            Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= handler));
        }
        return bar;
    }

    private WinoInfoBar StatusBar()
    {
        var vm = ViewModel;
        var bar = InfoBar(WinoInfoBarSeverity.Informational, null, null);
        Watch(s => (s.IsStatusInfoBarVisible, s.StatusInfoBarTitle, s.StatusInfoBarMessage, s.StatusInfoBarType, s.IsConsentActionVisible), state =>
        {
            bar.Hidden = !state.IsStatusInfoBarVisible;
            bar.Title = state.StatusInfoBarTitle;
            bar.Message = state.StatusInfoBarMessage;
            bar.Severity = Severity(state.StatusInfoBarType);
            bar.ActionTitle = state.IsConsentActionVisible ? Translator.Intelligence_ReviewPrivacyPolicyButton : null;
        });
        EventHandler handler = (_, _) => vm.OpenIntelligenceSettingsCommand.Execute(null);
        bar.ActionInvoked += handler;
        Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= handler));
        return bar;
    }

    private static WinoInfoBarSeverity Severity(InfoBarMessageType type) => type switch
    {
        InfoBarMessageType.Success => WinoInfoBarSeverity.Success,
        InfoBarMessageType.Warning => WinoInfoBarSeverity.Warning,
        InfoBarMessageType.Error => WinoInfoBarSeverity.Error,
        _ => WinoInfoBarSeverity.Informational
    };

    private void Run(ICommand? command, object? parameter = null)
    {
        try
        {
            if (command?.CanExecute(parameter) == true) command.Execute(parameter);
        }
        catch (Exception exception) { ReportError(exception); }
    }
}

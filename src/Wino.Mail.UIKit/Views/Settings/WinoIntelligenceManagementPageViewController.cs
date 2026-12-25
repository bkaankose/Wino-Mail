using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// One mail account set up for Wino Intelligence (Windows WinoIntelligenceManagementPage, Mac
/// WinoIntelligenceManagementPageViewController): its status, Change folders, the labels shown in the mail list on their
/// own page, and the delete of the data on this device. The navigation title follows the account address.
/// </summary>
public sealed class WinoIntelligenceManagementPageViewController(IntelligenceAccountPageViewModel viewModel,
    IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<IntelligenceAccountPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private WinoSettingsRow? _labelsRow;

    public string? PageTitle => string.IsNullOrWhiteSpace(ViewModel.AccountAddress) ? Translator.SemanticIndex_Title : ViewModel.AccountAddress;
    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        Bind.Bind(vm, nameof(vm.AccountAddress), s => s.AccountAddress, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));

        var status = InfoRow(Translator.WinoIntelligence_SettingsTitle, vm.StatusText);
        Bind.Bind(vm, nameof(vm.StatusText), s => s.StatusText, text => status.Value = text);
        var change = NavigationRow(Translator.IntelligenceSetup_ChangeFoldersTitle, () =>
        {
            if (vm.ChangeFoldersCommand.CanExecute(null)) vm.ChangeFoldersCommand.Execute(null);
        });
        change.AccessibilityHint = Translator.IntelligenceSetup_ChangeFoldersDescription;
        void RefreshChange() => change.IsRowEnabled = vm.ChangeFoldersCommand.CanExecute(null);
        vm.ChangeFoldersCommand.CanExecuteChanged += OnChangeCanExecute;
        Bindings.Own(new ActionDisposable(() => vm.ChangeFoldersCommand.CanExecuteChanged -= OnChangeCanExecute));
        void OnChangeCanExecute(object? sender, EventArgs args) => BeginInvokeOnMainThread(RefreshChange);
        RefreshChange();
        AddSection(null, Translator.IntelligenceSetup_ChangeFoldersDescription, status, change);

        _labelsRow = SubPageRow(Translator.SemanticIndex_IntelligenceIndicatorsTitle, null, BuildIndicatorsPage);
        Bind.Bind(vm, nameof(vm.IsPageReady), s => s.IsPageReady, on => _labelsRow.IsRowEnabled = on);
        AddGroup(Translator.SemanticIndex_CoverageFeaturesGroupTitle, _labelsRow);
        RefreshLabelsValue();

        var delete = CommandRow(Translator.IntelligenceSetup_DeleteDataButton, vm.DeleteDataCommand, destructive: true);
        AddSection(Translator.IntelligenceSetup_DataGroupTitle, Translator.IntelligenceSetup_DataDescription, delete);

        var disconnect = CommandRow(Translator.IntelligenceSetup_DisconnectButton, vm.DisconnectCommand, destructive: true);
        AddSection(null, null, disconnect);

        var wasSetUp = false;
        Bind.Bind(vm, nameof(vm.IsSetUp), s => s.IsSetUp, setUp =>
        {
            if (wasSetUp && !setUp && vm.IsPageReady) NavigationController?.PopViewController(true);
            wasSetUp = setUp;
        });

        Bind.Collection(vm.IntelligenceIndicatorSettings, RefreshLabelsValue);
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        RefreshLabelsValue();
    }

    /// <summary>The label list: one switch per label, applied through the ViewModel and moved back when refused.</summary>
    private void BuildIndicatorsPage()
    {
        var vm = ViewModel;
        var rows = vm.IntelligenceIndicatorSettings.ToList().Select(item => IndicatorRow(vm, item)).ToArray();
        AddSection(null, null, rows);
    }

    private WinoSettingsRow IndicatorRow(IntelligenceAccountPageViewModel vm, IntelligenceIndicatorSettingsItem item)
    {
        var toggle = new UISwitch { TranslatesAutoresizingMaskIntoConstraints = false, On = item.IsVisible };
        WinoAccessibility.Label(toggle, item.DisplayName);
        var applying = false;
        Bind.Bind(item, nameof(item.IsVisible), i => i.IsVisible, on => { if (!applying) toggle.On = on; });

        async Task ApplyAsync()
        {
            if (applying || item.IsBusy || toggle.On == item.IsVisible) return;
            applying = true;
            item.IsBusy = true;
            try { item.IsVisible = await vm.SetIntelligenceIndicatorVisibilityAsync(item.Identifier, toggle.On); }
            catch (Exception exception) { ReportError(exception); }
            finally
            {
                item.IsBusy = false;
                applying = false;
                if (!Bindings.IsDisposed && toggle.Handle != IntPtr.Zero) toggle.On = item.IsVisible;
                RefreshLabelsValue();
            }
        }

        Bind.OnActivated(toggle, () => _ = ApplyAsync(), UIControlEvent.ValueChanged);
        var row = new WinoSettingsRow(item.DisplayName) { Trailing = toggle, Activates = true };
        row.Activated += (_, _) =>
        {
            toggle.SetState(!toggle.On, true);
            toggle.SendActionForControlEvents(UIControlEvent.ValueChanged);
        };
        return row;
    }

    private void RefreshLabelsValue()
    {
        if (_labelsRow is null) return;
        var items = ViewModel.IntelligenceIndicatorSettings.ToList();
        _labelsRow.Value = string.Format(Translator.Mobile_Personalization_ModesCount, items.Count(item => item.IsVisible), items.Count);
    }
}

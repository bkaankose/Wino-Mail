using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels.DeviceAi;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Settings › General › On-Device AI (Windows OnDeviceAiPage, Mac OnDeviceAiPageViewController): why the Apple Intelligence
/// model cannot be used, the Wino AI features of Wino Mail Pro, then the free features of Apple Intelligence. iOS has no
/// address for the Apple Intelligence settings, so the message names them without a button.
/// </summary>
public sealed class OnDeviceAiPageViewController(OnDeviceAiPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<OnDeviceAiPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var status = Banner(WinoSettingsBannerTone.Warning, vm.DeviceProblemText);
        Bind.Bind(vm, nameof(vm.DeviceProblemText), s => s.DeviceProblemText, text => status.Message = text);
        Bind.Visible(status, vm, nameof(vm.HasDeviceProblem), s => s.HasDeviceProblem);

        if (vm.IsWinoAiSectionVisible) AddWinoAiSection(vm);
        if (vm.DeviceModelKind != DeviceTextModelKind.None) AddDeviceSection(vm);

        // The user may come back from the system settings.
        var observer = NSNotificationCenter.DefaultCenter.AddObserver(UIApplication.WillEnterForegroundNotification, _ => Refresh());
        Bindings.Own(new ActionDisposable(() => NSNotificationCenter.DefaultCenter.RemoveObserver(observer)));
    }

    private void AddWinoAiSection(OnDeviceAiPageViewModel vm)
    {
        var unsupported = Banner(WinoSettingsBannerTone.Warning, Translator.OnDeviceAi_WinoFeatures_Unsupported);
        Bind.Visible(unsupported, vm, nameof(vm.IsWinoAiUnsupported), s => s.IsWinoAiUnsupported);
        var failed = Banner(WinoSettingsBannerTone.Warning, Translator.OnDeviceAi_WinoFeatures_Failed);
        Bind.Visible(failed, vm, nameof(vm.IsWinoAiFailed), s => s.IsWinoAiFailed);
        var needsPro = Banner(WinoSettingsBannerTone.Info, Translator.OnDeviceAi_WinoFeatures_NeedsPro, Translator.WinoPlan_SeePlans, () => vm.OpenPlansCommand.Execute(null));
        Bind.Visible(needsPro, vm, nameof(vm.IsWinoAiPlanNeeded), s => s.IsWinoAiPlanNeeded);

        var toggle = Bind.SwitchRow(vm, Translator.OnDeviceAi_WinoFeatures_Title, nameof(vm.IsWinoAiEnabled), s => s.IsWinoAiEnabled, (s, value) => s.IsWinoAiEnabled = value);
        Bind.Bind(vm, nameof(vm.CanChangeWinoAi), s => s.CanChangeWinoAi, enabled => toggle.IsRowEnabled = enabled);
        AddSection(Translator.OnDeviceAi_WinoFeatures_Section, Translator.OnDeviceAi_WinoFeatures_Description, toggle);
    }

    private void AddDeviceSection(OnDeviceAiPageViewModel vm)
    {
        var coverage = Banner(WinoSettingsBannerTone.Info, vm.CoverageText);
        Bind.Bind(vm, nameof(vm.CoverageText), s => s.CoverageText, text => coverage.Message = text);
        void ShowCoverage() => coverage.Hidden = !(vm.HasCoverage && vm.IsDeviceSectionVisible);
        Bind.Bind(vm, nameof(vm.HasCoverage), s => s.HasCoverage, _ => ShowCoverage());

        var model = Bind.SwitchRow(vm, vm.DeviceSwitchTitle, nameof(vm.IsDeviceAiEnabled), s => s.IsDeviceAiEnabled, (s, value) => s.IsDeviceAiEnabled = value);
        Bind.Bind(vm, nameof(vm.CanChangeDeviceAi), s => s.CanChangeDeviceAi, enabled => model.IsRowEnabled = enabled);
        var modelSection = AddSection(vm.DeviceSectionTitle, vm.DeviceSwitchDescription, model);

        var summary = Bind.SwitchRow(vm, Translator.OnDeviceAi_ShortSummary_Title, nameof(vm.IsShortSummaryEnabled), s => s.IsShortSummaryEnabled, (s, value) => s.IsShortSummaryEnabled = value);
        Bind.Bind(vm, nameof(vm.CanChangeShortSummary), s => s.CanChangeShortSummary, enabled => summary.IsRowEnabled = enabled);
        var summarySection = AddSection(null, Translator.OnDeviceAi_ShortSummary_Description, summary);

        Bind.Bind(vm, nameof(vm.IsDeviceSectionVisible), s => s.IsDeviceSectionVisible, visible =>
        {
            modelSection.Hidden = !visible;
            summarySection.Hidden = !visible;
            ShowCoverage();
        });
    }

    private async void Refresh()
    {
        try { await ViewModel.RefreshAsync(); }
        catch (Exception exception) { ReportError(exception); }
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter);
}

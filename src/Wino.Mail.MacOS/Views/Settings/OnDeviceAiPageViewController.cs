using AppKit;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.DeviceAi;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings › General › On-Device AI (Windows OnDeviceAiPage): why the Apple Intelligence model cannot be used, the Wino AI
/// features of Wino Mail Pro, then the free features of Apple Intelligence. The system downloads that model itself, so
/// the page offers the system settings instead of a download.
/// </summary>
public sealed class OnDeviceAiPageViewController(OnDeviceAiPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<OnDeviceAiPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;
#if DEBUG
        DeviceAiDebug.Page = vm;
#endif

        var status = InfoBar(WinoInfoBarSeverity.Informational, Translator.OnDeviceAi_Status_Title, null);
        status.AccessibilityIdentifier = "OnDeviceAiStatusInfoBar";
        status.ActionInvoked += (_, _) => vm.OpenSystemSettingsCommand.Execute(null);
        Bind.Bind(vm, nameof(vm.DeviceProblemText), s => s.DeviceProblemText, text => status.Message = text);
        Bind.Bind(vm, nameof(vm.DeviceProblemSeverity), s => s.DeviceProblemSeverity, severity => status.Severity = severity switch
        {
            InfoBarMessageType.Error => WinoInfoBarSeverity.Error,
            InfoBarMessageType.Warning => WinoInfoBarSeverity.Warning,
            _ => WinoInfoBarSeverity.Informational
        });
        Bind.Bind(vm, nameof(vm.IsOpenSystemSettingsVisible), s => s.IsOpenSystemSettingsVisible,
            visible => status.ActionTitle = visible ? Translator.OnDeviceAi_OpenSystemSettings : null);
        Add(Bind.Visible(status, vm, nameof(vm.HasDeviceProblem), s => s.HasDeviceProblem));

        if (vm.IsWinoAiSectionVisible) AddWinoAiGroup(vm);
        if (vm.DeviceModelKind != DeviceTextModelKind.None) AddDeviceGroup(vm);

        // The user may come back from the system settings.
        var observer = NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidBecomeActiveNotification, _ => Refresh());
        Bindings.Own(new ActionDisposable(() => NSNotificationCenter.DefaultCenter.RemoveObserver(observer)));
    }

    private void AddWinoAiGroup(OnDeviceAiPageViewModel vm)
    {
        var toggle = Bind.Switch(vm, nameof(vm.IsWinoAiEnabled), s => s.IsWinoAiEnabled, (s, value) => s.IsWinoAiEnabled = value, Translator.OnDeviceAi_WinoFeatures_Title);
        Bind.Enabled(toggle, vm, nameof(vm.CanChangeWinoAi), s => s.CanChangeWinoAi);

        var unsupported = InfoBar(WinoInfoBarSeverity.Warning, null, Translator.OnDeviceAi_WinoFeatures_Unsupported);
        Bind.Visible(unsupported, vm, nameof(vm.IsWinoAiUnsupported), s => s.IsWinoAiUnsupported);
        var failed = InfoBar(WinoInfoBarSeverity.Error, null, Translator.OnDeviceAi_WinoFeatures_Failed);
        Bind.Visible(failed, vm, nameof(vm.IsWinoAiFailed), s => s.IsWinoAiFailed);
        var needsPro = InfoBar(WinoInfoBarSeverity.Informational, null, Translator.OnDeviceAi_WinoFeatures_NeedsPro);
        needsPro.AccessibilityIdentifier = "OnDeviceAiWinoFeaturesProInfoBar";
        needsPro.ActionTitle = Translator.WinoPlan_SeePlans;
        needsPro.ActionInvoked += (_, _) => vm.OpenPlansCommand.Execute(null);
        Bind.Visible(needsPro, vm, nameof(vm.IsWinoAiPlanNeeded), s => s.IsWinoAiPlanNeeded);

        AddGroup(Translator.OnDeviceAi_WinoFeatures_Section, unsupported, failed, needsPro,
            Card(Translator.OnDeviceAi_WinoFeatures_Title, Translator.OnDeviceAi_WinoFeatures_Description, WinoIconGlyph.Sparkle, toggle));
    }

    private void AddDeviceGroup(OnDeviceAiPageViewModel vm)
    {
        var coverage = InfoBar(WinoInfoBarSeverity.Informational, null, null);
        coverage.AccessibilityIdentifier = "OnDeviceAiCoverageInfoBar";
        Bind.Bind(vm, nameof(vm.CoverageText), s => s.CoverageText, text => coverage.Message = text);
        Bind.Visible(coverage, vm, nameof(vm.HasCoverage), s => s.HasCoverage);

        var model = Bind.Switch(vm, nameof(vm.IsDeviceAiEnabled), s => s.IsDeviceAiEnabled, (s, value) => s.IsDeviceAiEnabled = value, vm.DeviceSwitchTitle);
        Bind.Enabled(model, vm, nameof(vm.CanChangeDeviceAi), s => s.CanChangeDeviceAi);
        var modelCard = Card(vm.DeviceSwitchTitle, vm.DeviceSwitchDescription, content: model);
        var symbol = WinoStyle.SymbolView("apple.intelligence", null, 18, WinoStyle.PrimaryText);
        // As wide as the icon tiles of the other cards, so the titles line up.
        WinoLayout.Size(symbol, 30, 30);
        modelCard.LeadingView = symbol;

        var summary = Bind.Switch(vm, nameof(vm.IsShortSummaryEnabled), s => s.IsShortSummaryEnabled, (s, value) => s.IsShortSummaryEnabled = value, Translator.OnDeviceAi_ShortSummary_Title);
        Bind.Enabled(summary, vm, nameof(vm.CanChangeShortSummary), s => s.CanChangeShortSummary);

        var group = AddGroup(vm.DeviceSectionTitle, coverage, modelCard,
            Card(Translator.OnDeviceAi_ShortSummary_Title, Translator.OnDeviceAi_ShortSummary_Description, WinoIconGlyph.Mail, summary));
        Bind.Visible(group, vm, nameof(vm.IsDeviceSectionVisible), s => s.IsDeviceSectionVisible);
    }

    private async void Refresh()
    {
        try { await ViewModel.RefreshAsync(); }
        catch (Exception exception) { ReportError(exception); }
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter);
}

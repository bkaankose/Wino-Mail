using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.DeviceAi;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Settings › General › AI Features (Windows AiFeaturesPage). Linux has no text model of its own, so the page holds the
/// Wino AI features (the switch, its unsupported and failed notes, and "See plans" while the plan has no Wino Mail Pro)
/// and the MCP server.
/// </summary>
internal sealed partial class AiFeaturesPage(AiFeaturesPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<AiFeaturesPageViewModel>(viewModel, services)
{
    protected override void BuildPage()
    {
        if (ViewModel.IsOnDeviceAiAvailable) AddOnDeviceAi(ViewModel.OnDeviceAi);
        AddMcpServer(ViewModel.McpServer);
    }

    private void AddOnDeviceAi(OnDeviceAiSettingsViewModel vm)
    {
        var enabled = Settings.Switch(vm, Translator.OnDeviceAi_WinoFeatures_Title, Translator.OnDeviceAi_WinoFeatures_Description,
            WinoIconGlyph.Lightbulb, nameof(vm.IsWinoAiEnabled), static s => s.IsWinoAiEnabled, static (s, value) => s.IsWinoAiEnabled = value);
        Settings.Enabled(enabled, vm, nameof(vm.CanChangeWinoAi), static s => s.CanChangeWinoAi);

        var unsupported = WinoSettingsRows.Caption(Translator.OnDeviceAi_WinoFeatures_Unsupported);
        unsupported.RemoveCssClass("dim-label");
        unsupported.AddCssClass("warning");
        var failed = WinoSettingsRows.Caption(Translator.OnDeviceAi_WinoFeatures_Failed);
        failed.RemoveCssClass("dim-label");
        failed.AddCssClass("error");

        var needsPro = WinoSettingsRows.Action(Translator.OnDeviceAi_WinoFeatures_NeedsPro, null, WinoIconGlyph.Info);
        var seePlans = Settings.Button(Translator.WinoPlan_SeePlans, vm.OpenPlansCommand);
        seePlans.SetValign(Gtk.Align.Center);
        WinoA11y.Rename(seePlans, Translator.WinoPlan_SeePlans);
        WinoSettingsRows.Suffix(needsPro, seePlans);
        needsPro.SetActivatableWidget(seePlans);

        AddGroup(Translator.OnDeviceAi_Title,
            Settings.Visible(WinoSettingsRows.Custom(unsupported), vm, nameof(vm.IsWinoAiUnsupported), static s => s.IsWinoAiUnsupported),
            Settings.Visible(WinoSettingsRows.Custom(failed), vm, nameof(vm.IsWinoAiFailed), static s => s.IsWinoAiFailed),
            Settings.Visible(needsPro, vm, nameof(vm.IsWinoAiPlanNeeded), static s => s.IsWinoAiPlanNeeded),
            enabled);
    }
}

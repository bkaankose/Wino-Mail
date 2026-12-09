using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Settings › Mail › Advanced Search (Windows AdvancedSearchPage): the experimental intro, the switch, the index status,
/// its disk usage and Delete local data, which the ViewModel confirms first. Listed only with
/// <c>IPlatformCapabilities.AdvancedSearch</c>, which Debug builds alone set.
/// </summary>
internal sealed class AdvancedSearchPage(AdvancedSearchPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<AdvancedSearchPageViewModel>(viewModel, services)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var intro = WinoSettingsRows.Action(Translator.AdvancedSearch_Title, Translator.AdvancedSearch_Intro, WinoIconGlyph.Find);
        var badge = Gtk.Label.New(Translator.AdvancedSearch_Experimental);
        badge.AddCssClass("caption-heading");
        badge.AddCssClass("accent");
        badge.SetValign(Gtk.Align.Center);
        WinoSettingsRows.Suffix(intro, badge);
        AddGroup(null, intro);

        var enable = Settings.Switch(vm, Translator.AdvancedSearch_Enable_Title, Translator.AdvancedSearch_Enable_Description, WinoIconGlyph.None,
            nameof(vm.IsAdvancedSearchEnabled), static s => s.IsAdvancedSearchEnabled, static (s, value) => s.IsAdvancedSearchEnabled = value);

        var status = Settings.Subtitle(WinoSettingsRows.Action(Translator.AdvancedSearch_Status_Title), vm, nameof(vm.StatusText), static s => s.StatusText);

        var disk = WinoSettingsRows.Action(Translator.AdvancedSearch_DiskUsage_Title);
        WinoSettingsRows.Suffix(disk, Settings.LabelSuffix(vm, nameof(vm.DiskUsageText), static s => s.DiskUsageText));

        var delete = WinoSettingsRows.Action(Translator.AdvancedSearch_DeleteData_Title, Translator.AdvancedSearch_DeleteData_Description);
        var deleteButton = WinoSettingsRows.Suffix(delete, Settings.Button(Translator.AdvancedSearch_DeleteData_Button, vm.DeleteLocalDataCommand, destructive: true));
        deleteButton.SetValign(Gtk.Align.Center);

        AddGroup(null, enable, status, disk, delete);
    }
}

using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Settings › Mail › Search (Windows SearchSettingsPage): the switch for full-content search and its status in words.
/// Listed only with <c>IPlatformCapabilities.LocalSearch</c>.
/// </summary>
internal sealed class SearchSettingsPage(SearchSettingsPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<SearchSettingsPageViewModel>(viewModel, services)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var enable = Settings.Switch(vm, Translator.SearchSettings_Enable_Title, Translator.SearchSettings_Enable_Description, WinoIconGlyph.Find,
            nameof(vm.IsSearchEnabled), static s => s.IsSearchEnabled, static (s, value) => s.IsSearchEnabled = value);

        var status = Settings.Subtitle(WinoSettingsRows.Action(Translator.SearchSettings_Title), vm, nameof(vm.StatusText), static s => s.StatusText);
        Settings.Visible(status, vm, nameof(vm.IsSearchEnabled), static s => s.IsSearchEnabled);

        AddGroup(null, enable, status);
    }
}

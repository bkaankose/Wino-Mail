using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings → Search (Windows SearchSettingsPage): the switch for full-content search and its status in words.
/// </summary>
public sealed class SearchSettingsPageViewController(SearchSettingsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<SearchSettingsPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var enable = Bind.Switch(vm, nameof(vm.IsSearchEnabled), s => s.IsSearchEnabled,
            (s, value) => s.IsSearchEnabled = value, Translator.SearchSettings_Enable_Title);

        var status = Card(Translator.SearchSettings_Title, null);
        Bind.Bind(vm, nameof(vm.StatusText), s => s.StatusText, text => status.Description = string.IsNullOrWhiteSpace(text) ? null : text);
        Bind.Visible(status, vm, nameof(vm.IsSearchEnabled), s => s.IsSearchEnabled);

        AddGroup(null,
            Card(Translator.SearchSettings_Enable_Title, Translator.SearchSettings_Enable_Description, WinoIconGlyph.Find, enable),
            status);
    }
}

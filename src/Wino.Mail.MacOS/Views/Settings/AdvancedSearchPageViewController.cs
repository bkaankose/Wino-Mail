using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings → Advanced Search (Windows AdvancedSearchPage): what the local index does, the switch for its results in
/// the search box, the index status and disk usage, and Delete local data.
/// </summary>
public sealed class AdvancedSearchPageViewController(AdvancedSearchPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AdvancedSearchPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var intro = Card(Translator.AdvancedSearch_Title, null, WinoIconGlyph.Find, Caption(Translator.AdvancedSearch_Experimental));
        intro.BottomContent = WinoStyle.Label(Translator.AdvancedSearch_Intro, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        AddGroup(null, intro);

        var enable = Bind.Switch(vm, nameof(vm.IsAdvancedSearchEnabled), s => s.IsAdvancedSearchEnabled,
            (s, value) => s.IsAdvancedSearchEnabled = value, Translator.AdvancedSearch_Enable_Title);

        var status = Card(Translator.AdvancedSearch_Status_Title, null);
        Bind.Bind(vm, nameof(vm.StatusText), s => s.StatusText, text => status.Description = string.IsNullOrWhiteSpace(text) ? null : text);

        var disk = Bind.Label(vm, nameof(vm.DiskUsageText), s => s.DiskUsageText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText);

        var delete = Bind.Button(Translator.AdvancedSearch_DeleteData_Button, vm.DeleteLocalDataCommand);

        AddGroup(null,
            Card(Translator.AdvancedSearch_Enable_Title, Translator.AdvancedSearch_Enable_Description, WinoIconGlyph.None, enable),
            status,
            Card(Translator.AdvancedSearch_DiskUsage_Title, null, WinoIconGlyph.None, disk),
            Card(Translator.AdvancedSearch_DeleteData_Title, Translator.AdvancedSearch_DeleteData_Description, WinoIconGlyph.None, delete));
    }
}

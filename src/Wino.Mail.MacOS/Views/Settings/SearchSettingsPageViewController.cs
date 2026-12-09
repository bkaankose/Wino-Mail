using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings → Mail → Search (Windows SearchSettingsPage): the switch for full-content search and its status in words.
/// </summary>
public sealed class SearchSettingsPageViewController(SearchSettingsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<SearchSettingsPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var enable = Bind.Switch(vm, nameof(vm.IsSearchEnabled), s => s.IsSearchEnabled,
            (s, value) => s.IsSearchEnabled = value, Translator.SearchSettings_Enable_Title);

        var spinner = new NSProgressIndicator
        {
            Style = NSProgressIndicatorStyle.Spinning,
            ControlSize = NSControlSize.Small,
            Indeterminate = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        var check = new WinoIconView(WinoIconGlyph.CheckmarkCircleFilled, 20, WinoStyle.Success) { Colorful = false };

        var status = Card(string.Empty, null, content: spinner);

        Bind.Bind(vm, nameof(vm.StatusText), s => s.StatusText, text => status.Header = text ?? string.Empty);
        Bind.Bind(vm, nameof(vm.IsPreparing), s => s.IsPreparing, preparing =>
        {
            spinner.Hidden = !preparing;
            if (preparing) spinner.StartAnimation(null); else spinner.StopAnimation(null);
        });
        // The check leaves the card while preparing, so the status text does not sit behind an empty icon column.
        Bind.Bind(vm, nameof(vm.IsReady), s => s.IsReady, ready =>
        {
            if (ready != ReferenceEquals(status.LeadingView, check)) status.LeadingView = ready ? check : null;
        });
        Bind.Visible(status, vm, nameof(vm.IsSearchEnabled), s => s.IsSearchEnabled);

        AddGroup(null,
            Card(Translator.SearchSettings_Enable_Title, Translator.SearchSettings_Enable_Description, WinoIconGlyph.Find, enable),
            status);
    }
}

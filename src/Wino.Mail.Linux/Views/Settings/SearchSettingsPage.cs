using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Settings › Mail › Search (Windows SearchSettingsPage): the switch for full-content search and its status in words,
/// with a spinner while search is being prepared and a green check once it is ready. Listed only with
/// <c>IPlatformCapabilities.LocalSearch</c>.
/// </summary>
internal sealed class SearchSettingsPage(SearchSettingsPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<SearchSettingsPageViewModel>(viewModel, services)
{
    private const int StatusSlotWidth = 28;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var enable = Settings.Switch(vm, Translator.SearchSettings_Enable_Title, Translator.SearchSettings_Enable_Description, WinoIconGlyph.Find,
            nameof(vm.IsSearchEnabled), static s => s.IsSearchEnabled, static (s, value) => s.IsSearchEnabled = value);

        var status = WinoSettingsRows.Action(string.Empty);
        status.SetActivatable(false);
        status.AddPrefix(BuildStatusIndicator());
        Settings.Bind(vm, nameof(vm.StatusText), static s => s.StatusText, text => status.SetTitle(text ?? string.Empty));
        Settings.Visible(status, vm, nameof(vm.IsSearchEnabled), static s => s.IsSearchEnabled);

        AddGroup(null, enable, status);
    }

    private Gtk.Box BuildStatusIndicator()
    {
        var vm = ViewModel;

        var slot = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        slot.SetHomogeneous(true);
        slot.SetSizeRequest(StatusSlotWidth, -1);
        slot.SetValign(Gtk.Align.Center);

        var spinner = WinoA11y.Label(Adw.Spinner.New(), Translator.SearchSettings_Status_Preparing);
        spinner.SetHalign(Gtk.Align.Center);
        Settings.Visible(spinner, vm, nameof(vm.IsPreparing), static s => s.IsPreparing);
        slot.Append(spinner);

        var check = WinoIcons.Label(WinoIconGlyph.CheckmarkCircleFilled, WinoSettingsRows.GlyphSize);
        check.AddCssClass("success");
        Settings.Visible(check, vm, nameof(vm.IsReady), static s => s.IsReady);
        slot.Append(check);

        return slot;
    }
}

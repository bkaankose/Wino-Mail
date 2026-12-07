using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Platform.Linux.Security;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// MCP / CLI (Windows AgentServerSettingsPage): the server switch with its status, the error banner, what agents can do,
/// how to connect an agent and the recent activity. The shared controller follows the settings by itself.
/// </summary>
internal sealed class AgentServerSettingsPage(AgentServerSettingsPageViewModel viewModel, WinoViewServices services, LinuxProtectionKeySetup keySetup)
    : SettingsPageView<AgentServerSettingsPageViewModel>(viewModel, services)
{
    private WinoSettingsGroup? _activity;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var error = Page.AddBanner();
        Settings.Bind(vm, nameof(vm.ErrorText), static s => s.ErrorText, text => error.SetTitle(text ?? string.Empty));
        Settings.Bind(vm, nameof(vm.HasError), static s => s.HasError, error.SetRevealed);

        var enable = WinoSettingsRows.Action(Translator.AgentServerSettings_EnableHeader, Translator.AgentServerSettings_EnableDescription, WinoIconGlyph.Link);
        WinoSettingsRows.Suffix(enable, Settings.LabelSuffix(vm, nameof(vm.StatusText), static s => s.StatusText));
        var toggle = WinoSettingsRows.Suffix(enable, Settings.SwitchSuffix(vm, Translator.AgentServerSettings_EnableHeader,
            nameof(vm.IsEnabled), static s => s.IsEnabled, (s, value) =>
            {
                if (value && keySetup.IsPending) Observe(EnableAfterKeyAsync());
                else s.IsEnabled = value;
            }));
        enable.SetActivatableWidget(toggle);
        Page.AddGroup(null, null, enable);

        BuildAccess();
        BuildConnection();

        _activity = Page.AddGroup(Translator.AgentServerSettings_ActivityHeader);
        _activity.HidesWhenEmpty = false;
        Settings.Enabled(_activity.Root, vm, nameof(vm.IsEnabled), static s => s.IsEnabled);
        Settings.Collection(vm.Activity, RebuildActivity);
    }

    /// <summary>
    /// The server writes its token through the secure store, whose key a new installation creates only on first need
    /// (an installation without accounts has none yet), so the keyring prompt answers this switch. A dismissed prompt
    /// leaves the server off.
    /// </summary>
    private async Task EnableAfterKeyAsync()
    {
        if (!await keySetup.EnsureKeyAsync()) return;
        RunOnUI(() =>
        {
            if (!IsReleased) ViewModel.IsEnabled = true;
        });
    }

    private void BuildAccess()
    {
        var vm = ViewModel;
        var readOnly = AccessRow(Translator.AgentServerSettings_AccessReadOnly, 0, null);
        var organize = AccessRow(Translator.AgentServerSettings_AccessOrganize, 1, (Gtk.CheckButton)readOnly.GetActivatableWidget()!);

        var sending = Settings.Switch(vm, Translator.AgentServerSettings_SendingHeader, Translator.AgentServerSettings_SendingDescription, WinoIconGlyph.Send,
            nameof(vm.IsSendingAllowed), static s => s.IsSendingAllowed, static (s, value) => s.IsSendingAllowed = value);
        Settings.Enabled(sending, vm, nameof(vm.CanAllowSending), static s => s.CanAllowSending);

        var group = Page.AddGroup(Translator.AgentServerSettings_AccessHeader, Translator.AgentServerSettings_AccessDescription, readOnly, organize, sending);
        Settings.Enabled(group.Root, vm, nameof(vm.IsEnabled), static s => s.IsEnabled);
    }

    /// <summary>One choice of the access radio group; the row activates its check button, so the whole row is the target.</summary>
    private Adw.ActionRow AccessRow(string title, int index, Gtk.CheckButton? group)
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(title);
        var check = Gtk.CheckButton.New();
        check.SetValign(Gtk.Align.Center);
        if (group is not null) check.SetGroup(group);
        WinoA11y.Label(check, title);
        row.AddPrefix(check);
        row.SetActivatableWidget(check);
        Settings.Bind(vm, nameof(vm.AccessIndex), static s => s.AccessIndex, selected =>
        {
            if (selected == index && !check.GetActive()) check.SetActive(true);
        });
        Settings.Own(GtkSignals.OnNotify(check, "active", () =>
        {
            if (check.GetActive() && !IsReleased && ViewModel.AccessIndex != index) ViewModel.AccessIndex = index;
        }));
        return row;
    }

    private void BuildConnection()
    {
        var vm = ViewModel;

        var address = WinoSettingsRows.Action(Translator.AgentServerSettings_Address);
        var addressLabel = WinoSettingsRows.Suffix(address, Settings.LabelSuffix(vm, nameof(vm.Address), static s => s.Address));
        addressLabel.SetSelectable(true);
        addressLabel.RemoveCssClass("dim-label");
        WinoA11y.Label(addressLabel, Translator.AgentServerSettings_Address);

        var port = Settings.Number(vm, Translator.AgentServerSettings_PortHeader, Translator.AgentServerSettings_PortDescription, WinoIconGlyph.None,
            nameof(vm.Port), static s => (int)Math.Round(s.Port), static (s, value) => s.Port = value, 1024, 65535);

        var buttons = Adw.WrapBox.New();
        buttons.SetChildSpacing(8);
        buttons.SetLineSpacing(8);
        buttons.Append(Settings.Button(Translator.AgentServerSettings_CopyClaudeCode, vm.CopyClaudeCodeCommandCommand, suggested: true));
        buttons.Append(Settings.Button(Translator.AgentServerSettings_CopyJson, vm.CopyJsonConfigurationCommand));
        buttons.Append(Settings.Button(Translator.AgentServerSettings_CopyToken, vm.CopyTokenCommand));
        var copy = WinoSettingsRows.Custom(buttons, Translator.AgentServerSettings_ConnectionHeader);

        var regenerate = WinoSettingsRows.Action(Translator.AgentServerSettings_RegenerateToken, Translator.AgentServerSettings_RegenerateTokenDescription);
        WinoSettingsRows.Suffix(regenerate, Settings.Button(Translator.AgentServerSettings_RegenerateToken, vm.RegenerateTokenCommand));

        var group = Page.AddGroup(Translator.AgentServerSettings_ConnectionHeader, Translator.AgentServerSettings_ConnectionDescription,
            address, port, copy, regenerate);
        Settings.Enabled(group.Root, vm, nameof(vm.IsEnabled), static s => s.IsEnabled);
    }

    private void RebuildActivity()
    {
        if (_activity is null || IsReleased) return;
        _activity.Clear();

        if (ViewModel.Activity.Count == 0)
        {
            _activity.Add(WinoSettingsRows.Custom(WinoSettingsRows.Caption(Translator.AgentServerSettings_ActivityEmpty), Translator.AgentServerSettings_ActivityEmpty));
            return;
        }

        foreach (var entry in ViewModel.Activity.ToList())
        {
            var row = WinoSettingsRows.Action(entry.Line, entry.Summary);
            var time = WinoSettingsRows.Suffix(row, Gtk.Label.New(entry.Time));
            time.AddCssClass("dim-label");
            _activity.Add(row);
        }
    }
}

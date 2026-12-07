using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Core.VoiceBubble;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.Linux.Infrastructure.Voice;
using Wino.Mail.ViewModels.Common;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings.Intelligence;

/// <summary>
/// Wino Assistant (Windows VoiceControlSettingsPage, macOS VoiceControlSettingsPageViewController): the switch, then
/// "How you ask" (shortcuts, microphone) and "How Wino answers" (What Wino remembers, run requests without asking).
/// The desktop owns the shortcut keys through the GlobalShortcuts portal, so each row shows its trigger and a switch
/// instead of a recorder. Wayland cannot place a window, so there is no bubble position.
/// </summary>
internal sealed class VoiceControlSettingsPage(VoiceControlSettingsPageViewModel viewModel, WinoViewServices services, LinuxVoiceHotKeyAccess hotKeys)
    : SettingsPageView<VoiceControlSettingsPageViewModel>(viewModel, services)
{
    // The in-app fallback keys of LinuxKeymap, used while the desktop has no GlobalShortcuts portal.

    private readonly LinuxVoiceHotKeyAccess _hotKeys = hotKeys;
    private readonly List<ShortcutRow> _shortcuts = [];
    private WinoInfoBar? _refused;
    private Gtk.Label? _unavailable;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var upgrade = WinoSettingsRows.Action(Translator.VoiceControlSettings_Upgrade_Title, Translator.VoiceControlSettings_Upgrade_Description);
        upgrade.AddPrefix(IntelligenceViews.BrandTile(32, 16));
        WinoSettingsRows.Suffix(upgrade, Settings.Button(Translator.VoiceControlSettings_Upgrade_Button, vm.GetWinoIntelligenceCommand, suggested: true));
        Settings.Visible(AddGroup(null, upgrade).Root, vm, nameof(vm.IsLocked), static s => s.IsLocked);

        var enabled = Settings.Switch(vm, Translator.VoiceControlSettings_Enable_Title, Translator.Linux_VoiceControl_Enable_Description, WinoIconGlyph.None,
            nameof(vm.IsVoiceControlEnabled), static s => s.IsVoiceControlEnabled, static (s, v) => s.IsVoiceControlEnabled = v);
        enabled.AddPrefix(IntelligenceViews.BrandTile(32, 16));
        var top = AddGroup(null, enabled);

        var howYouAsk = AddGroup(Translator.VoiceControlSettings_HowYouAsk_Header, BuildShortcuts());
        howYouAsk.AddRange(BuildMicrophone());

        var brain = Settings.Command(Translator.VoiceBrain_Title, Translator.VoiceBrain_Description, WinoIconGlyph.Lightbulb, vm.OpenVoiceBrainCommand);
        var autoConfirm = Settings.Switch(vm, Translator.VoiceControlSettings_AutoConfirm_Title, Translator.VoiceControlSettings_AutoConfirm_Description, WinoIconGlyph.Shield,
            nameof(vm.IsAutoConfirmEnabled), static s => s.IsAutoConfirmEnabled, static (s, v) => s.IsAutoConfirmEnabled = v);
        Settings.Enabled(autoConfirm, vm, nameof(vm.IsVoiceControlEnabled), static s => s.IsVoiceControlEnabled);
        var howWinoAnswers = AddGroup(Translator.VoiceControlSettings_HowWinoAnswers_Header, brain, autoConfirm);

        foreach (var group in new[] { top, howYouAsk, howWinoAnswers })
            Settings.Visible(group.Root, vm, nameof(vm.IsAvailable), static s => s.IsAvailable);

        _hotKeys.Changed += RefreshShortcuts;
        Settings.Own(new ActionDisposable(() => _hotKeys.Changed -= RefreshShortcuts));
        Settings.Bind(vm, nameof(vm.IsVoiceControlEnabled), static s => s.IsVoiceControlEnabled, _ => RefreshShortcuts());
    }

    #region Shortcuts

    private Adw.ExpanderRow BuildShortcuts()
    {
        var preferences = ViewModel.PreferencesService;
        var expander = WinoSettingsRows.Expander(Translator.VoiceControlSettings_Shortcuts_Title, Translator.VoiceControlSettings_Shortcuts_Description, WinoIconGlyph.Keyboard);
        expander.SetExpanded(true);

        var bars = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        _refused = new WinoInfoBar(WinoInfoBarSeverity.Error, null, Translator.Linux_VoiceControl_Shortcut_Refused) { IsClosable = false, IsOpen = false };
        Settings.Own(_refused);
        _unavailable = WinoSettingsRows.Caption(string.Format(Translator.Linux_VoiceControl_Shortcut_Unavailable,
            WinoMenus.AcceleratorLabel(LinuxKeymap.AcceleratorFor(LinuxKeymap.AssistantVoice) ?? string.Empty), WinoMenus.AcceleratorLabel(LinuxKeymap.AcceleratorFor(LinuxKeymap.AssistantText) ?? string.Empty)));
        bars.Append(_unavailable);
        bars.Append(_refused.Root);

        _shortcuts.Add(new ShortcutRow(this, VoiceBubbleInputMode.Voice, Translator.VoiceControlSettings_HotKey_Title, Translator.VoiceControlSettings_HotKey_Description,
            () => preferences.IsVoiceHotKeyEnabled, value => preferences.IsVoiceHotKeyEnabled = value));
        _shortcuts.Add(new ShortcutRow(this, VoiceBubbleInputMode.Text, Translator.VoiceControlSettings_TextHotKey_Title, Translator.VoiceControlSettings_TextHotKey_Description,
            () => preferences.IsVoiceTextHotKeyEnabled, value => preferences.IsVoiceTextHotKeyEnabled = value));

        foreach (var shortcut in _shortcuts) expander.AddRow(shortcut.Row);
        expander.AddRow(WinoSettingsRows.Custom(bars));
        return expander;
    }

    private void RefreshShortcuts()
    {
        if (IsReleased) return;
        var voice = ViewModel.IsVoiceControlEnabled;
        var portal = _hotKeys.PortalAvailable;
        _unavailable?.SetVisible(!portal);
        foreach (var shortcut in _shortcuts) shortcut.Refresh(voice, portal, _hotKeys.CanOpenSystemSettings);
    }

    private sealed class ShortcutRow
    {
        private readonly VoiceControlSettingsPage _page;
        private readonly VoiceBubbleInputMode _mode;
        private readonly Func<bool> _getEnabled;
        private readonly Action<bool> _setEnabled;
        private readonly Gtk.Switch _switch;
        private readonly Gtk.Button _change;
        private bool _applying;

        public ShortcutRow(VoiceControlSettingsPage page, VoiceBubbleInputMode mode, string title, string description, Func<bool> getEnabled, Action<bool> setEnabled)
        {
            _page = page;
            _mode = mode;
            _getEnabled = getEnabled;
            _setEnabled = setEnabled;
            Row = WinoSettingsRows.Action(title, description);

            _change = page.Settings.Button(Translator.Linux_VoiceControl_Shortcut_Change, page._hotKeys.OpenSystemSettings);
            WinoA11y.Label(_change, $"{Translator.Linux_VoiceControl_Shortcut_Change}: {title}");
            WinoSettingsRows.Suffix(Row, _change);

            _switch = Gtk.Switch.New();
            WinoA11y.Label(_switch, title);
            _switch.SetActive(getEnabled());
            WinoSettingsRows.Suffix(Row, _switch);
            page.Settings.Own(GtkSignals.OnNotify(_switch, "active", Toggled));
        }

        public Adw.ActionRow Row { get; }

        public void Refresh(bool voiceControlEnabled, bool portal, bool canChange)
        {
            Row.SetSensitive(voiceControlEnabled);
            SetSwitch(_getEnabled());
            _change.SetVisible(portal && canChange);
            var trigger = portal ? _page._hotKeys.TriggerDescription(_mode) : null;
            Row.SetSubtitle(!portal
                ? string.Empty
                : string.IsNullOrWhiteSpace(trigger)
                    ? Translator.Linux_VoiceControl_Shortcut_NotSet
                    : string.Format(Translator.Linux_VoiceControl_Shortcut_Current, trigger));
        }

        private void Toggled()
        {
            if (_applying) return;
            var requested = _switch.GetActive();
            if (_page._refused is { } refused) refused.IsOpen = false;
            if (!_page._hotKeys.TryConfigure(_mode, requested))
            {
                if (_page._refused is { } bar) bar.IsOpen = true;
                SetSwitch(_getEnabled());
                return;
            }
            _setEnabled(requested);
        }

        private void SetSwitch(bool on)
        {
            _applying = true;
            try { _switch.SetActive(on); }
            finally { _applying = false; }
        }
    }

    #endregion

    /// <summary>The device, a Test toggle with the live level, and the access problem.</summary>
    private Gtk.Widget[] BuildMicrophone()
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(Translator.VoiceControlSettings_Microphone_Title, Translator.VoiceControlSettings_Microphone_Description, WinoIconGlyph.Microphone);

        var level = Gtk.LevelBar.New();
        level.SetMinValue(0);
        level.SetMaxValue(1);
        level.SetSizeRequest(100, -1);
        WinoA11y.Label(level, Translator.VoiceControlSettings_Microphone_Level);
        Settings.Bind(vm, nameof(vm.MicrophoneLevel), static s => s.MicrophoneLevel, value => level.SetValue(Math.Clamp(value, 0, 1)));
        WinoSettingsRows.Suffix(row, Settings.Visible(level, vm, nameof(vm.IsTestingMicrophone), static s => s.IsTestingMicrophone));

        var devices = Settings.ChoiceSuffix<VoiceControlSettingsPageViewModel, MicrophoneOption>(vm, Translator.VoiceControlSettings_Microphone_Title,
            static s => s.Microphones, static option => option.DisplayName,
            nameof(vm.SelectedMicrophone), static s => s.SelectedMicrophone, static (s, v) => s.SelectedMicrophone = v, itemsCollection: vm.Microphones);
        WinoSettingsRows.Suffix(row, devices);

        var test = Gtk.ToggleButton.NewWithLabel(Translator.VoiceControlSettings_Microphone_Test);
        WinoA11y.Label(test, Translator.VoiceControlSettings_Microphone_Test);
        var applying = false;
        Settings.Bind(vm, nameof(vm.IsTestingMicrophone), static s => s.IsTestingMicrophone, on =>
        {
            applying = true;
            try { test.SetActive(on); }
            finally { applying = false; }
        });
        Settings.Own(GtkSignals.OnToggled(test, () =>
        {
            if (!applying) vm.IsTestingMicrophone = test.GetActive();
        }));
        WinoSettingsRows.Suffix(row, test);
        Settings.Enabled(row, vm, nameof(vm.IsVoiceControlEnabled), static s => s.IsVoiceControlEnabled);

        var problem = new WinoInfoBar(WinoInfoBarSeverity.Warning) { IsClosable = false };
        Settings.Own(problem);
        Settings.Bind(vm, nameof(vm.MicrophoneProblemMessage), static s => s.MicrophoneProblemMessage, message => problem.Message = message);
        Settings.Bind(vm, nameof(vm.HasMicrophoneProblem), static s => s.HasMicrophoneProblem, on => problem.IsOpen = on);
        var problemRow = WinoSettingsRows.Custom(problem.Root);
        Settings.Visible(problemRow, vm, nameof(vm.HasMicrophoneProblem), static s => s.HasMicrophoneProblem);

        return [row, problemRow];
    }
}

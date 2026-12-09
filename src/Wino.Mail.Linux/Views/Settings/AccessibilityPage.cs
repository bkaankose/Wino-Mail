using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Settings > General > Accessibility (Windows AccessibilityPage): the master switch, then the options in the same
/// groups, insensitive while the mode is off so a screen reader still reads them. "Fewer Tab stops in the reading pane"
/// is left out: GTK has no single-Tab-stop group like WinUI's <c>TabFocusNavigation="Once"</c>.
/// </summary>
internal sealed class AccessibilityPage(AccessibilityPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<AccessibilityPageViewModel>(viewModel, services)
{
    private WinoSettingsGroup? _keys;
    private SettingsBinder? _rows;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var master = Settings.Switch(vm, Translator.AccessibilityMode_Title, vm.ModeDescription, WinoIconGlyph.Speaker,
            nameof(vm.IsAccessibilityModeEnabled), static s => s.IsAccessibilityModeEnabled, static (s, value) => s.IsAccessibilityModeEnabled = value);
        Settings.Subtitle(master, vm, nameof(vm.ModeDescription), static s => s.ModeDescription);
        Settings.Bind(vm, nameof(vm.IsAccessibilityModeEnabled), static s => s.IsAccessibilityModeEnabled, _ => master.SetSubtitle(vm.ModeDescription));
        AddGroup(null, master);

        AddGroup(Translator.AccessibilityMode_GroupFocus,
            Option(Translator.AccessibilityMode_StartInList_Title, Translator.AccessibilityMode_StartInList_Description,
                nameof(vm.IsStartInListEnabled), static s => s.IsStartInListEnabled, static (s, value) => s.IsStartInListEnabled = value),
            Option(Translator.AccessibilityMode_FocusListAfterFolder_Title, Translator.AccessibilityMode_FocusListAfterFolder_Description,
                nameof(vm.IsFocusListAfterFolderEnabled), static s => s.IsFocusListAfterFolderEnabled, static (s, value) => s.IsFocusListAfterFolderEnabled = value),
            Option(Translator.AccessibilityMode_KeepFocusAfterRemoval_Title, Translator.AccessibilityMode_KeepFocusAfterRemoval_Description,
                nameof(vm.IsKeepFocusAfterRemovalEnabled), static s => s.IsKeepFocusAfterRemovalEnabled, static (s, value) => s.IsKeepFocusAfterRemovalEnabled = value));

        AddGroup(Translator.AccessibilityMode_GroupNavigationKeys,
            Option(Translator.AccessibilityMode_PaneKeys_Title, Translator.AccessibilityMode_PaneKeys_Description,
                nameof(vm.IsPaneKeysEnabled), static s => s.IsPaneKeysEnabled, static (s, value) => s.IsPaneKeysEnabled = value, WinoIconGlyph.Keyboard));
        _keys = Page.AddGroup(null, null);
        Settings.Enabled(_keys.Root, vm, nameof(vm.IsAccessibilityModeEnabled), static s => s.IsAccessibilityModeEnabled);
        Settings.Collection(vm.ShortcutRows, RebuildKeys);
        RebuildKeys();

        AddGroup(Translator.AccessibilityMode_GroupAnnouncements,
            Option(Translator.AccessibilityMode_AnnounceResults_Title, Translator.AccessibilityMode_AnnounceResults_Description,
                nameof(vm.IsAnnounceResultsEnabled), static s => s.IsAnnounceResultsEnabled, static (s, value) => s.IsAnnounceResultsEnabled = value));

        var arrows = Settings.Choice(vm, Translator.AccessibilityMode_ArrowKeys_Title, Translator.AccessibilityMode_ArrowKeys_Description, WinoIconGlyph.None,
            [.. vm.ArrowKeyOptions], nameof(vm.SelectedArrowKeyOptionIndex), static s => s.SelectedArrowKeyOptionIndex,
            static (s, index) => s.SelectedArrowKeyOptionIndex = index);
        AddGroup(Translator.AccessibilityMode_GroupReadingMail,
            Settings.Enabled(arrows, vm, nameof(vm.IsAccessibilityModeEnabled), static s => s.IsAccessibilityModeEnabled),
            Option(Translator.AccessibilityMode_EnterOpensText_Title, Translator.AccessibilityMode_EnterOpensText_Description,
                nameof(vm.IsEnterOpensTextEnabled), static s => s.IsEnterOpensTextEnabled, static (s, value) => s.IsEnterOpensTextEnabled = value));
    }

    private Adw.SwitchRow Option(string title, string description, string property, Func<AccessibilityPageViewModel, bool> read,
        Action<AccessibilityPageViewModel, bool> write, WinoIconGlyph icon = WinoIconGlyph.None)
    {
        var vm = ViewModel;
        var row = Settings.Switch(vm, title, description, icon, property, read, write);
        return Settings.Enabled(row, vm, nameof(vm.IsAccessibilityModeEnabled), static s => s.IsAccessibilityModeEnabled);
    }

    private void RebuildKeys()
    {
        if (_keys is null || IsReleased) return;
        _rows?.Scope.Dispose();
        _keys.Clear();
        var rows = _rows = Settings.Child();
        var vm = ViewModel;
        foreach (var shortcut in vm.ShortcutRows.ToList())
        {
            if (shortcut is null) continue;
            var row = WinoSettingsRows.Action(shortcut.Title, shortcut.ScopeText);
            var keys = WinoSettingsRows.Suffix(row, Gtk.Label.New(shortcut.KeyText));
            keys.AddCssClass("dim-label");
            var change = WinoSettingsRows.Suffix(row, rows.Button(Translator.AccessibilityMode_ChangeKey, vm.ChangeShortcutCommand, () => shortcut));
            change.AddCssClass("flat");
            change.SetValign(Gtk.Align.Center);
            WinoA11y.Rename(change, shortcut.ChangeButtonAutomationName);
            WinoA11y.Label(row, shortcut.AutomationName);
            rows.Bind(shortcut, nameof(AccessibilityShortcutRowViewModel.KeyText), static s => s.KeyText, text =>
            {
                keys.SetText(text);
                WinoA11y.Label(row, shortcut.AutomationName);
            });
            rows.Visible(change, shortcut, nameof(AccessibilityShortcutRowViewModel.CanChange), static s => s.CanChange);
            rows.Enabled(row, shortcut, nameof(AccessibilityShortcutRowViewModel.IsActive), static s => s.IsActive);
            _keys.Add(row);
        }
    }
}

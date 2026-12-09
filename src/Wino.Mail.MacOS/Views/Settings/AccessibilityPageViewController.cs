using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings › General › Accessibility: the Accessibility mode switch, then the Focus, Navigation keys, Announcements and
/// Reading mail groups. With the mode off every option stays visible with its stored value but is disabled.
/// </summary>
public sealed class AccessibilityPageViewController(AccessibilityPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AccessibilityPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var mode = Card(Translator.AccessibilityMode_Title, vm.ModeDescription, WinoIconGlyph.Speaker,
            Bind.Switch(vm, nameof(vm.IsAccessibilityModeEnabled), s => s.IsAccessibilityModeEnabled,
                (s, v) => s.IsAccessibilityModeEnabled = v, Translator.AccessibilityMode_Title));
        Bind.Bind(vm, nameof(vm.ModeDescription), s => s.ModeDescription, text => mode.Description = text);
        AddGroup(null, mode);

        AddGroup(Translator.AccessibilityMode_GroupFocus,
            Option(Translator.AccessibilityMode_StartInList_Title, Translator.AccessibilityMode_StartInList_Description,
                nameof(vm.IsStartInListEnabled), s => s.IsStartInListEnabled, (s, v) => s.IsStartInListEnabled = v),
            Option(Translator.AccessibilityMode_FocusListAfterFolder_Title, Translator.AccessibilityMode_FocusListAfterFolder_Description,
                nameof(vm.IsFocusListAfterFolderEnabled), s => s.IsFocusListAfterFolderEnabled, (s, v) => s.IsFocusListAfterFolderEnabled = v),
            Option(Translator.AccessibilityMode_KeepFocusAfterRemoval_Title, Translator.AccessibilityMode_KeepFocusAfterRemoval_Description,
                nameof(vm.IsKeepFocusAfterRemovalEnabled), s => s.IsKeepFocusAfterRemovalEnabled, (s, v) => s.IsKeepFocusAfterRemovalEnabled = v));

        var keys = Group(Translator.AccessibilityMode_GroupNavigationKeys,
            Option(Translator.AccessibilityMode_PaneKeys_Title, Translator.AccessibilityMode_PaneKeys_Description,
                nameof(vm.IsPaneKeysEnabled), s => s.IsPaneKeysEnabled, (s, v) => s.IsPaneKeysEnabled = v, WinoIconGlyph.Keyboard));
        foreach (var row in vm.ShortcutRows) keys.Add(ShortcutRow(row));
        Add(keys);

        AddGroup(Translator.AccessibilityMode_GroupAnnouncements,
            Option(Translator.AccessibilityMode_AnnounceResults_Title, Translator.AccessibilityMode_AnnounceResults_Description,
                nameof(vm.IsAnnounceResultsEnabled), s => s.IsAnnounceResultsEnabled, (s, v) => s.IsAnnounceResultsEnabled = v));

        var arrowKeys = Card(Translator.AccessibilityMode_ArrowKeys_Title, Translator.AccessibilityMode_ArrowKeys_Description, WinoIconGlyph.None,
            Bind.PopUp(vm, vm.ArrowKeyOptions, nameof(vm.SelectedArrowKeyOptionIndex), s => s.SelectedArrowKeyOptionIndex,
                (s, v) => s.SelectedArrowKeyOptionIndex = v, width: 220));
        AddGroup(Translator.AccessibilityMode_GroupReadingMail,
            EnabledWithMode(arrowKeys),
            Option(Translator.AccessibilityMode_EnterOpensText_Title, Translator.AccessibilityMode_EnterOpensText_Description,
                nameof(vm.IsEnterOpensTextEnabled), s => s.IsEnterOpensTextEnabled, (s, v) => s.IsEnterOpensTextEnabled = v),
            Option(Translator.AccessibilityMode_FewerTabStops_Title, Translator.AccessibilityMode_FewerTabStops_Description,
                nameof(vm.IsFewerTabStopsEnabled), s => s.IsFewerTabStopsEnabled, (s, v) => s.IsFewerTabStopsEnabled = v));
    }

    private WinoSettingsCard Option(string title, string description, string property,
        Func<AccessibilityPageViewModel, bool> read, Action<AccessibilityPageViewModel, bool> write, WinoIconGlyph icon = WinoIconGlyph.None)
        => EnabledWithMode(Card(title, description, icon, Bind.Switch(ViewModel, property, read, write, title)));

    private WinoSettingsCard EnabledWithMode(WinoSettingsCard card)
        => Bind.Enabled(card, ViewModel, nameof(ViewModel.IsAccessibilityModeEnabled), s => s.IsAccessibilityModeEnabled);

    /// <summary>
    /// One key of "Pane and item keys": its title and scope, the key in menu notation, and Change while the mode is on.
    /// The row is dimmed while the keys are not in effect.
    /// </summary>
    private WinoSettingsCard ShortcutRow(AccessibilityShortcutRowViewModel row)
    {
        var key = WinoStyle.Label(string.Empty, WinoSettingsStyle.CardDescription, WinoStyle.PrimaryText);
        var change = Bind.Button(Translator.AccessibilityMode_ChangeKey, ViewModel.ChangeShortcutCommand, () => row);
        WinoAccessibility.Label(change, row.ChangeButtonAutomationName);
        var card = Card(row.Title, row.ScopeText, WinoIconGlyph.None, Row(key, change));
        card.IsNested = true;

        Bind.Bind(row, nameof(row.KeyText), s => s.Shortcut is { } shortcut ? ShortcutKeys.Display(shortcut.ModifierKeys, shortcut.Key) : s.KeyText,
            text =>
            {
                key.StringValue = text;
                WinoAccessibility.Label(card, $"{row.Title}, {text}");
            });
        Bind.Bind(row, nameof(row.CanChange), s => s.CanChange, canChange => change.Hidden = !canChange);
        Bind.Bind(row, nameof(row.IsActive), s => s.IsActive, isActive =>
        {
            card.HeaderColor = isActive ? WinoStyle.PrimaryText : WinoStyle.TertiaryText;
            key.TextColor = isActive ? WinoStyle.PrimaryText : WinoStyle.TertiaryText;
        });
        return card;
    }
}

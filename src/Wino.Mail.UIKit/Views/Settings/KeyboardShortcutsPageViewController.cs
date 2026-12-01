using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Keyboard shortcuts (iPad with a hardware keyboard, design/pages.js "keyboard"): one row per shortcut showing its key
/// combination; a tap opens the recorder, a disabled shortcut is dimmed. The switch and delete sit at the trailing edge.
/// The recorder sheet comes from the shared dialog service.
/// </summary>
public sealed class KeyboardShortcutsPageViewController(KeyboardShortcutsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<KeyboardShortcutsPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoSettingsGroup _shortcuts = new();
    private BindingScope? _rowScope;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        BarButton(WinoIconGlyph.Add, Translator.KeyboardShortcuts_Add, vm.StartAddingShortcutCommand);

        var spinner = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium) { HidesWhenStopped = true, TranslatesAutoresizingMaskIntoConstraints = false };
        Add(spinner);
        Bind.Bind(vm, nameof(vm.IsLoading), s => s.IsLoading, loading => { if (loading) spinner.StartAnimating(); else spinner.StopAnimating(); });

        var error = Banner(WinoSettingsBannerTone.Warning, null);
        Bind.Bind(vm, nameof(vm.ErrorMessage), s => s.ErrorMessage, text => error.Message = string.IsNullOrWhiteSpace(text) ? null : text);

        var empty = WinoStyle.Label(Translator.KeyboardShortcuts_Empty, WinoSettingsStyle.Subhead, WinoSettingsStyle.SecondaryLabel, 0);
        Bind.Visible(Add(empty), vm, nameof(vm.IsEmpty), s => s.IsEmpty);

        Add(_shortcuts);
        Bind.Collection(vm.Shortcuts, Rebuild);

        AddSection(null, null, CommandRow(Translator.KeyboardShortcuts_ResetToDefaults, vm.ResetToDefaultsCommand));
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter);

    private void Rebuild()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_rowScope);
        _shortcuts.Clear();

        foreach (var shortcut in ViewModel.Shortcuts.ToList())
        {
            var toggle = new WinoLabeledSwitch { IsOn = shortcut.IsEnabled };
            WinoAccessibility.Label(toggle.Switch, shortcut.ActionDisplayName);
            rows.Bind(shortcut, nameof(shortcut.IsEnabled), s => s.IsEnabled, value => toggle.IsOn = value);
            rows.OnActivated(toggle.Switch, () =>
            {
                shortcut.IsEnabled = toggle.IsOn;
                ViewModel.ToggleShortcutCommand.Execute(shortcut);
            }, UIControlEvent.ValueChanged);
            var delete = rows.Button(string.Empty, ViewModel.DeleteShortcutCommand, () => shortcut, icon: WinoIconGlyph.Delete);
            WinoAccessibility.Label(delete, Translator.Buttons_Delete);
            WinoLayout.Size(delete, 44, 44);

            var row = new WinoSettingsRow(shortcut.ActionDisplayName)
            {
                Subtitle = shortcut.ModeDisplayName,
                Value = shortcut.DisplayName,
                Trailing = WinoLayout.HStack(4, toggle, delete),
                Activates = true,
            };
            row.Activated += (_, _) => ViewModel.StartEditingShortcutCommand.Execute(shortcut);
            rows.Bind(shortcut, nameof(shortcut.IsEnabled), s => s.IsEnabled, enabled => row.Alpha = enabled ? 1 : (nfloat)WinoSettingsStyle.DisabledAlpha);
            _shortcuts.Add(row);
        }
        _shortcuts.Hidden = _shortcuts.RowCount == 0;
    }
}

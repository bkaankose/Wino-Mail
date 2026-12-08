using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Personalization;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Personalization (design/pages.js "personalization"): appearance, the Wino themes and backdrop, and navigation. The
/// accent and the app modes are detail pages. iOS has no window material choice, so the Mac material row is absent.
/// </summary>
/// <remarks>
/// The shared ViewModel's initialization drives the Windows accent and backdrop pickers, which iOS lays out natively,
/// so this page reads and writes <see cref="INewThemeService"/> through <see cref="UIKitAppearanceModel"/> and keeps
/// the ViewModel for preferences and commands (Mac PersonalizationPageViewController).
/// </remarks>
public sealed class PersonalizationPageViewController(PersonalizationPageViewModel viewModel, UIKitThemeService themeService, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<PersonalizationPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly UIKitAppearanceModel _appearance = new(themeService);
    private WinoSettingsRow? _themesRow;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;
        Bindings.Own(_appearance);

        AddSection(Translator.Mobile_Personalization_Appearance, null,
            new WinoSettingsRow(string.Empty)
            {
                Detail = Bind.Segmented(_appearance, vm.ElementThemes.Select(theme => theme.Title).ToArray(),
                    nameof(UIKitAppearanceModel.ThemeIndex), s => s.ThemeIndex, (s, v) => s.ThemeIndex = v),
            },
            SubPageRow(Translator.Mobile_Personalization_AccentColor, null, BuildAccent),
            Bind.ChoiceRow(p, Translator.SettingsIconStyle_Title, vm.IconStyles.Select(style => style.Title).ToArray(), nameof(p.IconStyle),
                s => vm.IconStyles.FindIndex(style => style.IconStyle == s.IconStyle),
                (s, v) => { if (v >= 0 && v < vm.IconStyles.Count) s.IconStyle = vm.IconStyles[v].IconStyle; }));

        _themesRow = NavigationRow(Translator.ApplicationThemeGallery_Title, () => vm.NavigateApplicationThemesCommand.Execute(null));
        EventHandler appearanceChanged = (_, _) => _ = RefreshCurrentThemeAsync();
        UIKitThemeService.AppearanceChanged += appearanceChanged;
        Bindings.Own(new ActionDisposable(() => UIKitThemeService.AppearanceChanged -= appearanceChanged));
        AddSection(Translator.Mobile_Personalization_Theme, Translator.Mobile_Personalization_ThemeFooter, _themesRow,
            Bind.SwitchRow(_appearance, Translator.Mobile_Personalization_ThemeBackdrop, nameof(UIKitAppearanceModel.IsBackdropEnabled),
                s => s.IsBackdropEnabled, (s, v) => s.IsBackdropEnabled = v));

        var modes = SubPageRow(Translator.SettingsPersonalization_AppModes_Title, null, BuildAppModes);
        foreach (var option in vm.AppModeOptions)
            Bind.Bind(option, nameof(option.IsShown), s => s.IsShown, _ => modes.Value = AppModesCount());
        modes.Value = AppModesCount();
        // The page skips the ViewModel's initialization (class remarks), so the compact switch follows the preference here.
        Bind.Bind(p, nameof(p.MailFolderNavigationStyle), s => (int)s.MailFolderNavigationStyle, index => vm.SelectedFolderNavigationStyleIndex = index);
        var folderNavigation = Bind.ChoiceRow(p, Translator.SettingsFolderNavigation_Title,
            new[] { Translator.SettingsFolderNavigation_OneAccount, Translator.SettingsFolderNavigation_Tree },
            nameof(p.MailFolderNavigationStyle), s => (int)s.MailFolderNavigationStyle,
            (s, v) =>
            {
                if (!Enum.IsDefined(typeof(MailFolderNavigationStyle), v)) return;
                s.MailFolderNavigationStyle = (MailFolderNavigationStyle)v;
            });
        // The tree always uses compact account rows: the switch shows on, disabled, with the reason as its second line.
        var compact = Bind.SwitchRow(vm, Translator.SettingsCompactAccountMenuItem_Title, nameof(vm.IsCompactAccountMenuOn),
            s => s.IsCompactAccountMenuOn, (s, v) => s.IsCompactAccountMenuOn = v);
        Bind.Bind(vm, nameof(vm.IsCompactAccountMenuToggleEnabled), s => s.IsCompactAccountMenuToggleEnabled, enabled =>
        {
            compact.IsRowEnabled = enabled;
            compact.Subtitle = enabled ? null : Translator.SettingsCompactAccountMenuItem_TreeReason;
        });
        AddSection(Translator.Mobile_Personalization_Navigation, Translator.SettingsFolderNavigation_Description,
            modes,
            folderNavigation,
            compact,
            Bind.SwitchRow(p, Translator.Mobile_Personalization_HideWinoAccount, nameof(p.IsWinoAccountButtonHidden),
                s => s.IsWinoAccountButtonHidden, (s, v) => s.IsWinoAccountButtonHidden = v));
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        // Deliberately not ViewModel.OnNavigatedTo: see the class remarks.
        => Task.WhenAll(RefreshCurrentThemeAsync(), ViewModel.ActivateAppModeOptionsAsync());

    protected override Task DeactivateAsync()
    {
        ViewModel.DeactivateAppModeOptions();
        return Task.CompletedTask;
    }

    /// <summary>The accent detail page: the system-accent switch and the swatches under it.</summary>
    private void BuildAccent()
    {
        var swatches = new WinoColorSwatchPicker { Colors = AppearanceSettingsModel.AccentPalette };
        Bind.Bind(_appearance, nameof(UIKitAppearanceModel.AccentHex), s => s.AccentHex, hex => swatches.SelectedHex = hex);
        EventHandler<string> picked = (_, hex) => _appearance.AccentHex = hex;
        swatches.SelectionChanged += picked;
        Bindings.Own(new ActionDisposable(() => swatches.SelectionChanged -= picked));

        AddSection(null, null, Bind.SwitchRow(_appearance, Translator.Mobile_Personalization_UseSystemAccent, nameof(UIKitAppearanceModel.UseSystemAccent),
            s => s.UseSystemAccent, (s, v) => s.UseSystemAccent = v));
        var colors = AddSection(null, null, new WinoSettingsRow(string.Empty) { Detail = swatches });
        Bind.Enabled(colors, _appearance, nameof(UIKitAppearanceModel.UseSystemAccent), s => !s.UseSystemAccent);
    }

    /// <summary>The app modes detail page: one switch per mode; a mode no account provides keeps a second line and is off.</summary>
    private void BuildAppModes()
    {
        var vm = ViewModel;
        AddSection(null, Translator.Mobile_AppModes_Footer, vm.AppModeOptions.Select(AppModeRow).ToArray());
    }

    private WinoSettingsRow AppModeRow(AppModeOptionViewModel option)
    {
        var row = Bind.SwitchRow(option, option.Title, nameof(option.IsShown), s => s.IsShown, (s, v) => s.IsShown = v);
        Bind.Bind(option, nameof(option.CanToggle), s => s.CanToggle, canToggle =>
        {
            row.IsRowEnabled = canToggle;
            row.Subtitle = canToggle ? null : Translator.Mobile_AppModes_NoAccount;
        });
        return row;
    }

    /// <summary>"3 of 4": the number of modes shown on the Personalization row.</summary>
    private string AppModesCount()
    {
        var options = ViewModel.AppModeOptions;
        return string.Format(Translator.Mobile_Personalization_ModesCount, options.Count(option => option.IsShown), options.Count);
    }

    /// <summary>Shows the current theme's name on the Application themes row.</summary>
    private async Task RefreshCurrentThemeAsync()
    {
        try
        {
            var themes = await themeService.GetAvailableThemesAsync();
            var currentId = themeService.CurrentApplicationThemeId ?? UIKitThemeService.DefaultThemeId;
            var current = themes.FirstOrDefault(theme => theme.Id == currentId) ?? themes.FirstOrDefault();
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                if (_themesRow is { } row) row.Value = current?.ThemeName;
            });
        }
        catch (Exception exception) { ReportError(exception); }
    }
}

/// <summary>The shared appearance model plus the iOS wallpaper backdrop switch.</summary>
public sealed class UIKitAppearanceModel : AppearanceSettingsModel
{
    private readonly UIKitThemeService _themes;

    public UIKitAppearanceModel(UIKitThemeService themes) : base(themes)
    {
        _themes = themes;
        UIKitThemeService.AppearanceChanged += AppearanceChanged;
    }

    public bool IsBackdropEnabled
    {
        get => _themes.IsBackdropEnabled;
        set
        {
            if (value == _themes.IsBackdropEnabled) return;
            _themes.IsBackdropEnabled = value;
            OnPropertyChanged();
        }
    }

    protected override void NotifyAppearanceChanged()
    {
        base.NotifyAppearanceChanged();
        OnPropertyChanged(nameof(IsBackdropEnabled));
    }

    private void AppearanceChanged(object? sender, EventArgs args) => NotifyAppearanceChanged();

    public override void Dispose()
    {
        UIKitThemeService.AppearanceChanged -= AppearanceChanged;
        base.Dispose();
    }
}

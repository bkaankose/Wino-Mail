using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Translations;
using Wino.Mail.ViewModels;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Presentation.AppKit;
#if !WINO_APPSTORE
using Wino.Core.Apple.Bindings.Sparkle;
#endif

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// General: display language, open at login, close behaviour, AI Features with its language and, in DMG builds,
/// automatic updates (Windows AppPreferencesPage).
/// </summary>
public sealed class AppPreferencesPageViewController(AppPreferencesPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AppPreferencesPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var language = Bind.PopUp<AppPreferencesPageViewModel, AppLanguageModel>(vm,
            source => source.AvailableLanguages, item => item.DisplayName,
            nameof(vm.SelectedLanguage), source => source.SelectedLanguage, (source, value) => source.SelectedLanguage = value,
            itemsProperty: nameof(vm.AvailableLanguages), width: 180);

        var startup = Bind.CommandSwitch(vm, nameof(vm.IsStartupBehaviorEnabled), source => source.IsStartupBehaviorEnabled,
            vm.ToggleStartupBehaviorCommand, Translator.SettingsAppPreferences_LaunchAtSignIn_Title);

        var closeBehavior = Bind.PopUp<AppPreferencesPageViewModel, string>(vm,
            source => source.CloseBehaviorModes, item => CloseBehaviorTitle(vm, item),
            nameof(vm.SelectedCloseBehaviorMode), source => source.SelectedCloseBehaviorMode, (source, value) => source.SelectedCloseBehaviorMode = value,
            itemsProperty: nameof(vm.CloseBehaviorModes), width: 180);

        AddGroup(null,
            Card(Translator.SettingsLanguage_Title, Translator.SettingsLanguage_Description, WinoIconGlyph.Translate, language),
            vm.IsLaunchAtSignInAvailable
                ? Card(Translator.SettingsAppPreferences_LaunchAtSignIn_Title, Translator.SettingsAppPreferences_LaunchAtSignIn_Description, WinoIconGlyph.Power, startup)
                : null,
            vm.IsCloseBehaviorAvailable
                ? Card(Translator.SettingsAppPreferences_CloseBehavior_Title, Translator.MacOS_AppPreferences_CloseBehavior_Description, WinoIconGlyph.Desktop, closeBehavior)
                : null);

        if (vm.IsLocalAiSettingAvailable)
            AddLocalAiGroup(vm);
#if !WINO_APPSTORE
        AddUpdateCards();
#endif
        // Mac App Store builds have no update cards: the App Store updates the app.
    }

    /// <summary>
    /// AI Features (Windows AppPreferencesAiFeaturesSettingsCard): the one switch, a bar when the device cannot run the
    /// models, and the language the models read text in, with a note while that language's pack is not on the Mac.
    /// </summary>
    private void AddLocalAiGroup(AppPreferencesPageViewModel vm)
    {
        var preferences = vm.PreferencesService;
        var aiSwitch = Bind.Switch(preferences, nameof(preferences.IsLocalAiEnabled), source => source.IsLocalAiEnabled,
            (source, value) => source.IsLocalAiEnabled = value, Translator.SettingsAppPreferences_AiFeatures_Title);
        Bind.Enabled(aiSwitch, vm, nameof(vm.CanChangeLocalAi), source => source.CanChangeLocalAi);

        var language = Bind.PopUp<AppPreferencesPageViewModel, LocalAiLanguageOption>(vm,
            source => source.LocalAiLanguageOptions, item => item.DisplayName,
            nameof(vm.SelectedLocalAiLanguage), source => source.SelectedLocalAiLanguage, (source, value) => source.SelectedLocalAiLanguage = value,
            itemsProperty: nameof(vm.LocalAiLanguageOptions), width: 240);
        WinoAccessibility.Label(language, Translator.SettingsAppPreferences_AiLanguage_Title);
        var languageCard = Card(Translator.SettingsAppPreferences_AiLanguage_Title, Translator.SettingsAppPreferences_AiLanguage_Description, WinoIconGlyph.Translate, language);
        Bind.Enabled(languageCard, preferences, nameof(preferences.IsLocalAiEnabled), source => source.IsLocalAiEnabled);

        var missing = InfoBar(WinoInfoBarSeverity.Warning, null, Translator.SettingsAppPreferences_AiLanguage_Missing);
        Bind.Visible(missing, vm, nameof(vm.IsLocalAiLanguageMissing), source => source.IsLocalAiLanguageMissing);

        var unsupported = InfoBar(WinoInfoBarSeverity.Warning, null, Translator.SettingsAppPreferences_AiFeatures_Unsupported);
        Bind.Visible(unsupported, vm, nameof(vm.IsLocalAiUnsupported), source => source.IsLocalAiUnsupported);
        var failed = InfoBar(WinoInfoBarSeverity.Error, null, Translator.SettingsAppPreferences_AiFeatures_Failed);
        Bind.Visible(failed, vm, nameof(vm.IsLocalAiFailed), source => source.IsLocalAiFailed);

        Add(unsupported);
        Add(failed);
        var aiFeatures = Expander(Translator.SettingsAppPreferences_AiFeatures_Title, Translator.SettingsAppPreferences_AiFeatures_Description, WinoIconGlyph.Sparkle, aiSwitch,
            languageCard);
        aiFeatures.IsExpanded = true;
        AddGroup(null, aiFeatures);
        Add(missing);
    }

    // The shared titles say "tray"; a Mac shows the icon in the menu bar. Order follows AppCloseBehavior.
    private static string CloseBehaviorTitle(AppPreferencesPageViewModel vm, string item) => vm.CloseBehaviorModes.IndexOf(item) switch
    {
        0 => Translator.MacOS_AppPreferences_CloseBehavior_MenuBar,
        1 => Translator.MacOS_AppPreferences_CloseBehavior_Background,
        2 => Translator.MacOS_AppPreferences_CloseBehavior_Quit,
        _ => item
    };

#if !WINO_APPSTORE
    /// <summary>Sparkle's automatic-update settings (DMG builds). Sparkle stores them in the app's defaults.</summary>
    private void AddUpdateCards()
    {
        if (!SparkleUpdater.IsStarted) return;

        var install = new NSSwitch { TranslatesAutoresizingMaskIntoConstraints = false };
        var check = new NSSwitch { TranslatesAutoresizingMaskIntoConstraints = false };
        void Refresh()
        {
            check.State = SparkleUpdater.AutomaticallyChecksForUpdates ? 1 : 0;
            install.State = SparkleUpdater.AutomaticallyDownloadsUpdates ? 1 : 0;
            // Installing without asking needs automatic checks and write access to the app's folder.
            install.Enabled = SparkleUpdater.AutomaticallyChecksForUpdates && SparkleUpdater.AllowsAutomaticUpdates;
        }
        check.Activated += (_, _) => { SparkleUpdater.AutomaticallyChecksForUpdates = check.State == 1; Refresh(); };
        install.Activated += (_, _) => { SparkleUpdater.AutomaticallyDownloadsUpdates = install.State == 1; Refresh(); };
        Refresh();

        var checkNow = new NSButton
        {
            Title = Translator.MacOS_SettingsUpdates_CheckNow,
            BezelStyle = NSBezelStyle.Push,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        checkNow.Activated += (_, _) => SparkleUpdater.CheckForUpdates();
        var checkRow = WinoLayout.HStack(WinoStyle.Space4, checkNow, check);
        checkRow.Alignment = NSLayoutAttribute.CenterY;

        AddGroup(null,
            Card(Translator.MacOS_SettingsUpdates_Title, Translator.MacOS_SettingsUpdates_Description, WinoIconGlyph.ArrowDownload, checkRow),
            Card(Translator.MacOS_SettingsUpdatesAutoInstall_Title, Translator.MacOS_SettingsUpdatesAutoInstall_Description, WinoIconGlyph.ArrowSyncCircle, install));
    }
#endif

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter!);
}

using Wino.Core.Domain;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Translations;
using Wino.Mail.ViewModels;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// General: the display language and the way to On-Device AI (Windows AppPreferencesPage). iOS has no launch-at-sign-in or close behaviour (the
/// system owns app lifetime), and the App Store updates the app, so the startup, close and update settings are
/// unavailable (SettingAvailability: LaunchAtSignIn, CloseBehavior, StoreUpdateNotifications).
/// </summary>
public sealed class AppPreferencesPageViewController(AppPreferencesPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AppPreferencesPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;
        var language = NavigationRow(Translator.Mobile_General_Language, OpenLanguages);
        Bind.Bind(vm, nameof(vm.SelectedLanguage), s => s.SelectedLanguage, selected => language.Value = selected?.DisplayName);
        AddSection(null, null, language);
        if (vm.IsOnDeviceAiAvailable)
            AddSection(null, Translator.OnDeviceAi_Description, NavigationRow(Translator.OnDeviceAi_Title, () => vm.OpenOnDeviceAiCommand.Execute(null)));
    }

    /// <summary>The language list: one option per language, the checkmark on the current one; choosing applies at once.</summary>
    private void OpenLanguages()
    {
        var vm = ViewModel;
        var languages = vm.AvailableLanguages.ToArray();
        var options = languages.Select(language => new WinoSettingsOption(language.DisplayName)).ToArray();
        var selected = Array.FindIndex(languages, language => Equals(language, vm.SelectedLanguage));
        var list = new WinoSettingsSelectionListViewController(Translator.Mobile_General_Language, options, selected,
            index => vm.SelectedLanguage = languages[index]);
        NavigationController?.PushViewController(list, true);
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter);
}

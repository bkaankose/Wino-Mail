using Android.Views;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// The page of one app of an account (iOS and macOS AccountAppPageViewController): the main switch turns the app on or
/// off, "Syncs with" holds the source and the server, and the app's own groups follow from <see cref="BuildAppSettings"/>.
/// The page title is the app's name.
/// </summary>
public abstract class AccountAppPageFragment<TViewModel> : SettingsPageFragment<TViewModel>, ISettingsPageTitleSource
    where TViewModel : AccountAppPageViewModelBase
{
    public string? PageTitle => ViewModel?.AppItem.Title;

    protected override void BuildPage()
    {
        var vm = VM;
        Bind.Bind(vm, nameof(vm.Account), s => s.Account, _ => UpdateTitle());

        var signIn = new WinoSettingsBanner(Ctx, string.Format(Translator.AccountApps_SignInNeededMessage, vm.AppItem.Title), warning: true,
            Translator.AccountApps_SignIn, () => AccountSettingsParts.Execute(vm.SignInAgainCommand, null, ReportError));
        Bind.Visible(signIn, vm, nameof(vm.NeedsSignIn), s => s.NeedsSignIn);
        Add(signIn);

        var appItem = vm.AppItem;
        var toggle = Bind.Switch(appItem, nameof(appItem.IsOn), s => s.IsOn, (s, v) => s.IsOn = v, appItem.UseTitle);
        Bind.Enabled(toggle, appItem, nameof(appItem.CanToggle), s => s.CanToggle);
        MainSwitch(appItem.Title, toggle);

        var off = Text(null, WinoTextStyle.Description);
        Bind.Bind(vm, nameof(vm.OffNote), s => s.OffNote, text => off.Text = text ?? string.Empty);
        Bind.Visible(off, vm, nameof(vm.IsOff), s => s.IsOff);
        Add(off);

        var sourceChoice = new WinoSettingsChoice(
            () => vm.SourceOptions.Select(option => string.IsNullOrWhiteSpace(option.Description) ? option.Title : $"{option.Title}\n{option.Description}").ToList(),
            () => vm.SelectedSourceOption is { } selected ? vm.SourceOptions.IndexOf(selected) : -1,
            index =>
            {
                if (index >= 0 && index < vm.SourceOptions.Count) vm.SelectedSourceOption = vm.SourceOptions[index];
            });
        var sourceRadios = new WinoSettingsChoiceSection(Ctx, sourceChoice, new View(Ctx), Translator.AccountApps_SyncsWith);
        Bind.Bind(vm, nameof(vm.SelectedSourceOption), s => s.SelectedSourceOption, _ => sourceRadios.Refresh());
        Bind.Collection(vm.SourceOptions, sourceRadios.Refresh);
        Bind.Visible(sourceRadios, vm, nameof(vm.IsSourceChoiceVisible), s => s.IsSourceChoiceVisible);
        Add(sourceRadios);

        var sourceText = Card(vm.SourceText, vm.SourceDescription, WinoIconGlyph.Sync);
        Bind.Bind(vm, nameof(vm.SourceText), s => s.SourceText, text => sourceText.Header = text);
        Bind.Bind(vm, nameof(vm.SourceDescription), s => s.SourceDescription, text => sourceText.Description = text);
        Bind.Visible(sourceText, vm, nameof(vm.IsSourceTextVisible), s => s.IsSourceTextVisible);
        Add(sourceText);

        var server = NavigationCard(vm.ServerRowTitle, vm.ServerRowDescription, WinoIconGlyph.Globe,
            () => { if (vm.OpenServerSettingsCommand.CanExecute(null)) vm.OpenServerSettingsCommand.Execute(null); });
        Bind.Bind(vm, nameof(vm.ServerRowDescription), s => s.ServerRowDescription, text => server.Description = text);
        Bind.Visible(server, vm, nameof(vm.IsServerRowVisible), s => s.IsServerRowVisible);
        Add(server);

        BuildAppSettings();
    }

    /// <summary>The app's own groups, after the switch, the source and the server row.</summary>
    protected abstract void BuildAppSettings();
}

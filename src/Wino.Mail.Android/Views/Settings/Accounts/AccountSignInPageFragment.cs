using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// Sign-in and servers of an account (iOS and macOS AccountSignInPageViewController): the sign-in state with its sign-in
/// action, and for Exchange accounts the connection method fixed at setup and the password or the organization sign-in.
/// </summary>
public sealed class AccountSignInPageFragment : SettingsPageFragment<AccountSignInPageViewModel>, ISettingsPageTitleSource
{
    public string? PageTitle => Translator.AccountHub_SignInAndServersTitle;

    protected override void BuildPage()
    {
        var vm = VM;
        var attention = new WinoSettingsBanner(Ctx, Translator.AccountHub_SignInNeeded, warning: true, Translator.AccountApps_SignIn,
            () => AccountSettingsParts.Execute(vm.SignInAgainCommand, null, ReportError));
        Bind.Visible(attention, vm, nameof(vm.NeedsAttention), s => s.NeedsAttention);
        Add(attention);

        var signIn = Card(Translator.AccountHub_SignedIn, null, WinoIconGlyph.Key, null);
        Bind.Bind(vm, nameof(vm.SignedInTitle), s => s.SignedInTitle, title => signIn.Header = title);
        signIn.BottomContent = Row(Bind.Button(Translator.ImapSetup_OAuthSignInAgain, vm.SignInAgainCommand));
        Bind.Visible(signIn, vm, nameof(vm.IsSignInAgainVisible), s => s.IsSignInAgainVisible);
        AddGroup(Translator.AccountHub_SignInAndServersTitle, signIn);

        var userName = Bind.TextField(vm, nameof(vm.ExchangeUserName), s => s.ExchangeUserName, (s, v) => s.ExchangeUserName = v, Translator.ExchangeSetup_UserNameHeader);
        if (userName.EditText is { } userField)
            userField.InputType = global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextVariationEmailAddress;
        var password = Bind.TextField(vm, nameof(vm.ExchangePassword), s => s.ExchangePassword, (s, v) => s.ExchangePassword = v, Translator.ProviderSelection_PasswordHeader_Account);
        if (password.EditText is { } passwordField)
            passwordField.InputType = global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextVariationPassword;
        password.EndIconMode = Google.Android.Material.TextField.TextInputLayout.EndIconPasswordToggle;
        var passwordCard = StackedCard(Translator.ProviderSelection_PasswordHeader_Account, null, WinoIconGlyph.Key,
            Stack(Resource.Dimension.wino_space_s, userName, password, Row(Bind.Button(Translator.AccountDetailsPage_ExchangePasswordUpdate, vm.UpdateExchangePasswordCommand, primary: true))));
        Bind.Visible(passwordCard, vm, nameof(vm.IsExchangePasswordAuth), s => s.IsExchangePasswordAuth);
        AddGroup(null, passwordCard);

        var transport = Card(Translator.ExchangeSetup_TransportHeader, null, WinoIconGlyph.GlobeDesktop);
        Bind.Bind(vm, nameof(vm.ExchangeTransportName), s => s.ExchangeTransportName, name => transport.Description = name);
        var exchange = Card(Translator.AccountDetailsPage_ExchangeTitle, null, WinoIconGlyph.GlobeDesktop);
        Bind.Bind(vm, nameof(vm.ExchangeServerDescription), s => s.ExchangeServerDescription, text => exchange.Description = text);
        var serverGroup = Group(Translator.ImapSetup_ServerHeader, transport, exchange);
        Bind.Visible(serverGroup, vm, nameof(vm.IsExchangeAccount), s => s.IsExchangeAccount);
        Add(serverGroup);
    }
}

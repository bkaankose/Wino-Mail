using System.ComponentModel;
using System.Net.Http;
using CommunityToolkit.Mvvm.Input;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Mail.ViewModels;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Account;

/// <summary>
/// "Sign in with a work email" (Windows BusinessSignInDialog over the shared <see cref="BusinessSignInViewModel"/>):
/// the work email, the replace question when another Wino Account is signed in, the emailed code, then what the
/// organization offers (join or ask to join with its banner and logo, invitations, the full and nothing-to-join texts).
/// Every step is built once and shown or hidden as the ViewModel moves, so a typed address or code survives a redraw.
/// The bar's trailing button runs the step's main action; Cancel becomes Close once a Wino Account is signed in.
/// </summary>
internal sealed class BusinessSignInSheet : WinoAccountSheet<WinoAccount>
{
    // Branding comes from the Wino API, which a Debug build may run on a plain-HTTP loopback address, so it is fetched
    // with .NET's HTTP stack like every other API call instead of a URL loader.
    private static readonly HttpClient Images = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly BusinessSignInViewModel _vm;
    private readonly bool _openAtJoinStep;
    private readonly UILabel _description;
    private readonly UILabel _signedIn;
    private readonly UIView _emailStep;
    private readonly UITextField _email;
    private readonly UIView _replaceStep;
    private readonly UILabel _replaceMessage;
    private readonly UIView _codeStep;
    private readonly UILabel _codeDescription;
    private readonly UITextField _code;
    private readonly UIButton _resend;
    private readonly UIView _loadingStep;
    private readonly UIStackView _joinStep;
    private readonly UILabel _info;
    private bool _isRedrawQueued;
    private string _renderedJoinKey = string.Empty;

    public BusinessSignInSheet(BusinessSignInViewModel viewModel, bool openAtJoinStep) : base(Translator.BusinessSignIn_Title)
    {
        _vm = viewModel;
        _openAtJoinStep = openAtJoinStep;
        Controller.View!.AccessibilityIdentifier = "BusinessSignInSheet";

        AddRow(Header(Translator.BusinessSignIn_EmailDescription, out _description));
        _signedIn = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, WinoStyle.SecondaryText, 0);
        _signedIn.TextAlignment = UITextAlignment.Center;
        AddRow(_signedIn);

        _emailStep = Field(Translator.BusinessSignIn_EmailLabel, out _email, Translator.BusinessSignIn_EmailPlaceholder);
        EmailField(_email);
        _email.AccessibilityIdentifier = "BusinessSignInEmail";
        _email.EditingChanged += (_, _) => _vm.Email = _email.Text ?? string.Empty;
        AddRow(_emailStep);

        var replaceTitle = WinoStyle.Label(Translator.BusinessSignIn_ReplaceTitle, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
        _replaceMessage = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText, 0);
        _replaceStep = Stack(8, replaceTitle, _replaceMessage, Link(Translator.Buttons_Back, () => Run(_vm.BackToEmailCommand)));
        AddRow(_replaceStep);

        _codeDescription = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText, 0);
        var codeField = Field(Translator.BusinessSignIn_CodeLabel, out _code);
        _code.KeyboardType = UIKeyboardType.NumberPad;
        _code.TextContentType = UITextContentType.OneTimeCode;
        _code.AccessibilityIdentifier = "BusinessSignInCode";
        _code.EditingChanged += (_, _) => _vm.Code = _code.Text ?? string.Empty;
        _resend = Link(Translator.BusinessSignIn_Resend, () => Run(_vm.ResendCommand));
        _codeStep = Stack(12, _codeDescription, codeField, Stack(0, _resend, Link(Translator.BusinessSignIn_ChangeEmail, () => Run(_vm.BackToEmailCommand))));
        AddRow(_codeStep);

        var spinner = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium);
        spinner.StartAnimating();
        var loading = WinoLayout.HStack(10, spinner, WinoStyle.Label(Translator.BusinessSignIn_Loading, WinoStyle.Body, WinoStyle.PrimaryText, 0));
        loading.Alignment = UIStackViewAlignment.Center;
        _loadingStep = loading;
        AddRow(_loadingStep);

        _joinStep = Stack(16);
        AddRow(_joinStep);

        _info = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        AddRow(_info);

        _vm.PropertyChanged += ViewModelChanged;
        _vm.CloseRequested += CloseRequested;
        foreach (var command in Commands()) command.CanExecuteChanged += CommandStateChanged;
        Redraw();
    }

    /// <summary>The account the sheet signed in, also when it was closed afterwards with Close.</summary>
    public WinoAccount? SignedInAccount => _vm.SignedInAccount;

    protected override bool CanSubmit => PrimaryCommand() is { } command && command.CanExecute(null);

    protected override UIView? InitialResponder => _vm.IsEmailStep ? _email : null;

    protected override async void Opened()
    {
        try { await _vm.StartAsync(_openAtJoinStep); }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "The work email sign-in could not start.");
            ShowError(exception.Message);
        }
    }

    protected override void Closed()
    {
        _vm.PropertyChanged -= ViewModelChanged;
        _vm.CloseRequested -= CloseRequested;
        foreach (var command in Commands()) command.CanExecuteChanged -= CommandStateChanged;
        _code.Text = string.Empty;
        _vm.Dispose();
    }

    protected override Task PrimaryAsync()
        => PrimaryCommand() is { } command ? command.ExecuteAsync(null) : Task.CompletedTask;

    private IAsyncRelayCommand? PrimaryCommand() => _vm.Step switch
    {
        BusinessSignInStep.Email => _vm.SendCodeCommand,
        BusinessSignInStep.ConfirmReplace => _vm.ConfirmReplaceCommand,
        BusinessSignInStep.Code => _vm.VerifyCommand,
        _ => null,
    };

    private IEnumerable<System.Windows.Input.ICommand> Commands()
        => [_vm.SendCodeCommand, _vm.ConfirmReplaceCommand, _vm.VerifyCommand, _vm.ResendCommand, _vm.JoinCommand, _vm.CancelRequestCommand, _vm.AcceptInviteCommand, _vm.RetryLoadCommand];

    private void CloseRequested(object? sender, EventArgs e) => UIApplication.SharedApplication.BeginInvokeOnMainThread(() => Finish(_vm.SignedInAccount));

    private void CommandStateChanged(object? sender, EventArgs e) => QueueRedraw();

    private void ViewModelChanged(object? sender, PropertyChangedEventArgs e) => QueueRedraw();

    private void QueueRedraw()
    {
        if (_isRedrawQueued) return;
        _isRedrawQueued = true;
        UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            _isRedrawQueued = false;
            Redraw();
        });
    }

    private void Redraw()
    {
        var step = _vm.Step;
        _description.Hidden = step != BusinessSignInStep.Email;
        _signedIn.Text = _vm.SignedInText;
        _signedIn.Hidden = !_vm.IsJoinStep || string.IsNullOrEmpty(_vm.SignedInText);
        _emailStep.Hidden = !_vm.IsEmailStep;
        _replaceStep.Hidden = !_vm.IsReplaceStep;
        _replaceMessage.Text = _vm.ReplaceMessage;
        _codeStep.Hidden = !_vm.IsCodeStep;
        _codeDescription.Text = _vm.CodeDescription;
        SetLinkTitle(_resend, _vm.ResendText);
        _resend.Enabled = _vm.ResendCommand.CanExecute(null);
        _loadingStep.Hidden = !_vm.IsLoadingStep;
        _joinStep.Hidden = !_vm.IsJoinStep;
        if (_vm.IsJoinStep) RedrawJoinStep();
        if ((_email.Text ?? string.Empty) != _vm.Email && !_email.IsFirstResponder) _email.Text = _vm.Email;
        if ((_code.Text ?? string.Empty) != _vm.Code) _code.Text = _vm.Code;

        _info.Text = _vm.InfoText;
        _info.Hidden = !_vm.HasInfo;
        ShowError(_vm.HasError ? _vm.ErrorText : null);

        Primary.Title = step switch
        {
            BusinessSignInStep.ConfirmReplace => Translator.BusinessSignIn_ReplaceContinue,
            BusinessSignInStep.Code => Translator.BusinessSignIn_Verify,
            _ => Translator.BusinessSignIn_SendCode,
        };
        Primary.Hidden = PrimaryCommand() is null;
        Secondary.Title = _vm.CloseButtonText;
        if (IsBusy != _vm.IsBusy) SetBusy(_vm.IsBusy);
        else Refresh();
        if (_vm.IsCodeStep && !_code.IsFirstResponder && !_vm.IsBusy && Controller.View?.Window is not null) _code.BecomeFirstResponder();
    }

    /// <summary>Rebuilt only when what it shows changed, so an image that is loading is not thrown away.</summary>
    private void RedrawJoinStep()
    {
        var key = string.Join("|", _vm.IsLoadFailed, _vm.HasDisabledNotice, _vm.DisabledText, _vm.HasJoinOffer, _vm.JoinTitle, _vm.JoinDescription,
            _vm.BannerUrl, _vm.LogoUrl, _vm.IsJoinFull, _vm.CanJoin, _vm.JoinButtonText, _vm.IsJoinPending, _vm.PendingText, _vm.HasInvites,
            string.Join(",", _vm.Invites.Select(invite => $"{invite.Id}:{invite.CanJoin}")), _vm.HasNothingToJoin, _vm.IsBusy);
        if (key == _renderedJoinKey) return;
        _renderedJoinKey = key;

        foreach (var view in _joinStep.ArrangedSubviews)
        {
            _joinStep.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
        }

        if (_vm.IsLoadFailed)
            _joinStep.AddArrangedSubview(Stack(8, Text(Translator.BusinessSignIn_LoadFailed), Link(Translator.Buttons_TryAgain, () => Run(_vm.RetryLoadCommand))));

        if (_vm.HasDisabledNotice)
            _joinStep.AddArrangedSubview(Stack(6, Text(Translator.Business_AccessDisabled_Title, WinoStyle.BodyStrong), Text(_vm.DisabledText)));

        if (_vm.HasJoinOffer)
        {
            var offer = Stack(10);
            if (_vm.HasBanner)
            {
                var banner = Image(_vm.BannerUrl, null);
                banner.ContentMode = UIViewContentMode.ScaleAspectFill;
                banner.Layer.CornerRadius = 10;
                banner.HeightAnchor.ConstraintEqualTo(banner.WidthAnchor, (nfloat)(1.0 / 3.0)).Active = true;
                offer.AddArrangedSubview(banner);
            }
            var title = Text(_vm.JoinTitle, WinoStyle.BodyStrong);
            if (_vm.HasLogo)
            {
                var logo = Image(_vm.LogoUrl, _vm.LogoName);
                WinoLayout.Size(logo, 40, 40);
                var row = WinoLayout.HStack(12, logo, title);
                row.Alignment = UIStackViewAlignment.Center;
                offer.AddArrangedSubview(row);
            }
            else offer.AddArrangedSubview(title);
            offer.AddArrangedSubview(Text(_vm.JoinDescription));
            if (_vm.IsJoinFull) offer.AddArrangedSubview(Text(_vm.FullText));
            if (_vm.IsJoinPending) offer.AddArrangedSubview(Text(_vm.PendingText));
            if (_vm.CanJoin) offer.AddArrangedSubview(Button(_vm.JoinButtonText, () => Run(_vm.JoinCommand), _vm.JoinCommand.CanExecute(null)));
            if (_vm.IsJoinPending) offer.AddArrangedSubview(Link(Translator.BusinessSignIn_CancelRequest, () => Run(_vm.CancelRequestCommand)));
            _joinStep.AddArrangedSubview(offer);
        }

        if (_vm.HasInvites)
        {
            var invites = Stack(12, Text(Translator.BusinessSignIn_InvitedTo, WinoStyle.BodyStrong));
            foreach (var invite in _vm.Invites.ToList()) invites.AddArrangedSubview(InviteRow(invite));
            _joinStep.AddArrangedSubview(invites);
        }

        if (_vm.HasNothingToJoin)
        {
            var nothing = Stack(8, Text(_vm.NothingToJoinText));
            // "Start a team" opens the website's checkout, which App Store builds leave out.
            if (_vm.ShowsWebPurchaseLinks) nothing.AddArrangedSubview(Link(Translator.BusinessSignIn_StartTeam, () => Run(_vm.StartTeamCommand)));
            _joinStep.AddArrangedSubview(nothing);
        }
    }

    private UIView InviteRow(BusinessInviteItem invite)
    {
        var text = Stack(2, Text(invite.OrganizationName, WinoStyle.BodyStrong));
        if (invite.HasInvitedBy) text.AddArrangedSubview(Text(invite.InvitedByText, WinoStyle.Description, WinoStyle.SecondaryText));
        if (invite.IsFull) text.AddArrangedSubview(Text(invite.FullText, WinoStyle.Description, WinoStyle.SecondaryText));
        var parts = new List<UIView>();
        if (invite.HasLogo)
        {
            var logo = Image(invite.LogoUrl, invite.LogoName);
            WinoLayout.Size(logo, 36, 36);
            parts.Add(logo);
        }
        parts.Add(text);
        WinoLayout.Priorities(text, UILayoutConstraintAxis.Horizontal, 1, 250);
        if (invite.CanJoin)
        {
            var join = Button(Translator.BusinessSignIn_Join, () => Run(_vm.AcceptInviteCommand, invite), _vm.AcceptInviteCommand.CanExecute(invite));
            join.AccessibilityLabel = $"{Translator.BusinessSignIn_Join} {invite.OrganizationName}";
            join.SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);
            parts.Add(join);
        }
        var row = WinoLayout.HStack(12, parts.ToArray());
        row.Alignment = UIStackViewAlignment.Center;
        return row;
    }

    private static UIStackView Stack(double spacing, params UIView[] views)
    {
        var stack = WinoLayout.VStack(spacing, views);
        stack.Alignment = UIStackViewAlignment.Fill;
        stack.TranslatesAutoresizingMaskIntoConstraints = false;
        return stack;
    }

    private static UILabel Text(string text, UIFont? font = null, UIColor? color = null)
        => WinoStyle.Label(text, font ?? WinoStyle.Body, color ?? WinoStyle.PrimaryText, 0);

    private static UIButton Button(string title, Action action, bool enabled)
    {
        var configuration = UIButtonConfiguration.FilledButtonConfiguration;
        configuration.Title = title;
        configuration.BaseBackgroundColor = WinoStyle.Accent;
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Large;
        var button = new UIButton { Configuration = configuration, Enabled = enabled, TranslatesAutoresizingMaskIntoConstraints = false };
        button.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        button.PrimaryActionTriggered += (_, _) => action();
        return button;
    }

    /// <summary>An organization's banner or logo, fetched in the background; a failed fetch leaves the space empty.</summary>
    private static UIImageView Image(string url, string? accessibilityLabel)
    {
        var view = new UIImageView
        {
            ContentMode = UIViewContentMode.ScaleAspectFit,
            ClipsToBounds = true,
            BackgroundColor = WinoStyle.Separator.ColorWithAlpha(0.15f),
            TranslatesAutoresizingMaskIntoConstraints = false,
            IsAccessibilityElement = accessibilityLabel is not null,
            AccessibilityLabel = accessibilityLabel,
            AccessibilityTraits = UIAccessibilityTrait.Image,
        };
        view.Layer.CornerRadius = 6;
        _ = LoadAsync(view, url);
        return view;
    }

    private static async Task LoadAsync(UIImageView view, string url)
    {
        try
        {
            var bytes = await Images.GetByteArrayAsync(url);
            var image = UIImage.LoadFromData(NSData.FromArray(bytes));
            if (image is not null) view.BeginInvokeOnMainThread(() => { view.Image = image; view.BackgroundColor = null; });
        }
        catch (Exception exception) { Serilog.Log.Information(exception, "An organization image could not be loaded."); }
    }

    private void Run(System.Windows.Input.ICommand command, object? parameter = null)
    {
        try
        {
            if (command.CanExecute(parameter)) command.Execute(parameter);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "A work email sign-in action failed.");
            ShowError(exception.Message);
        }
    }
}

using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Account;

/// <summary>
/// "Sign in with a work email" (Windows BusinessSignInDialog) over <see cref="BusinessSignInViewModel"/>: the work
/// email, the agreement to replace a signed-in Wino Account, the emailed code (Resend after its countdown, Change
/// email), then what the organization offers (Join or Ask to join, the pending request with Cancel request, pending
/// invitations, the "access turned off" notice, or nothing to join with "Start a team"). Return runs the step's main
/// button. The organization's logo and banner are not shown on the Mac yet.
/// </summary>
internal sealed class BusinessSignInSheet : WinoAccountSheet<bool>
{
    private readonly BusinessSignInViewModel _viewModel;
    private readonly bool _openAtJoinStep;
    private readonly BindingScope _scope = new();
    private readonly SettingsBinder _bind;
    private readonly NSTextField _email;
    private readonly NSTextField _code;
    private readonly NSStackView _invites = WinoLayout.VStack(8);

    public BusinessSignInSheet(BusinessSignInViewModel viewModel, IDispatcher dispatcher, bool openAtJoinStep) : base(460)
    {
        _viewModel = viewModel;
        _openAtJoinStep = openAtJoinStep;
        _bind = new SettingsBinder(_scope, dispatcher, error => Serilog.Log.Error(error, "The work email sign-in sheet failed."));
        var vm = viewModel;

        AddRow(Header(Translator.BusinessSignIn_Title, string.Empty, out _, out var subtitle));
        _bind.Bind(vm, nameof(vm.SignedInText), static s => s.SignedInText, text => subtitle.StringValue = text ?? string.Empty);
        _bind.Bind(vm, nameof(vm.IsJoinStep), static s => s.IsJoinStep, isJoin => subtitle.Hidden = !isJoin);

        // Step 1: the work email.
        var emailRow = Field(Translator.BusinessSignIn_EmailLabel, out _email, Translator.BusinessSignIn_EmailPlaceholder);
        _email.ContentType = NSTextContentType.EmailAddress;
        TwoWay(_email, nameof(vm.Email), static s => s.Email, static (s, value) => s.Email = value);
        AddStep(nameof(vm.IsEmailStep), static s => s.IsEmailStep, Text(Translator.BusinessSignIn_EmailDescription), emailRow);

        // Another Wino Account is signed in: it is replaced only after the user agrees.
        var replaceTitle = WinoStyle.Label(Translator.BusinessSignIn_ReplaceTitle, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
        AddStep(nameof(vm.IsReplaceStep), static s => s.IsReplaceStep, replaceTitle,
            _bind.Label(vm, nameof(vm.ReplaceMessage), static s => s.ReplaceMessage, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText, 0),
            Link(Translator.Buttons_Back, () => Run(vm.BackToEmailCommand)));

        // Step 2: the code from the email.
        var codeRow = Field(Translator.BusinessSignIn_CodeLabel, out _code);
        _code.ContentType = NSTextContentType.OneTimeCode;
        TwoWay(_code, nameof(vm.Code), static s => s.Code, static (s, value) => s.Code = value);
        var resend = Link(Translator.BusinessSignIn_Resend, () => Run(vm.ResendCommand));
        _bind.Bind(vm, nameof(vm.ResendText), static s => s.ResendText, text => SetLinkTitle(resend, text ?? Translator.BusinessSignIn_Resend));
        _scope.Own(new CommandBinding(vm.ResendCommand, static () => null, enabled => resend.Enabled = enabled, dispatcher, _ => { }));
        var links = WinoLayout.HStack(16, resend, Link(Translator.BusinessSignIn_ChangeEmail, () => Run(vm.BackToEmailCommand)));
        AddStep(nameof(vm.IsCodeStep), static s => s.IsCodeStep,
            _bind.Label(vm, nameof(vm.CodeDescription), static s => s.CodeDescription, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText, 0), codeRow, links);

        AddStep(nameof(vm.IsLoadingStep), static s => s.IsLoadingStep, Text(Translator.BusinessSignIn_Loading));

        // Step 3: what the organization state offers.
        AddStep(nameof(vm.IsJoinStep), static s => s.IsJoinStep, BuildJoin());

        var info = _bind.Visible(_bind.Label(vm, nameof(vm.InfoText), static s => s.InfoText, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText, 0), vm, nameof(vm.HasInfo), static s => s.HasInfo);
        var error = _bind.Visible(_bind.Label(vm, nameof(vm.ErrorText), static s => s.ErrorText, NSFont.SystemFontOfSize(12), WinoStyle.Critical, 0), vm, nameof(vm.HasError), static s => s.HasError);
        AddRow(info);
        AddRow(error);

        _bind.Bind(vm, nameof(vm.CloseButtonText), static s => s.CloseButtonText, text => Secondary.Title = text);
        _bind.Bind(vm, nameof(vm.Step), static s => s.Step, _ => ApplyStep());
        _bind.Bind(vm, nameof(vm.IsBusy), static s => s.IsBusy, _ => ApplyStep());
        _bind.Bind(vm, nameof(vm.ErrorText), static s => s.ErrorText, _ => Resize());
        _bind.Bind(vm, nameof(vm.InfoText), static s => s.InfoText, _ => Resize());
        vm.CloseRequested += CloseRequested;
#if DEBUG
        Current = this;
#endif
    }

#if DEBUG
    /// <summary>The sheet on screen, for the Debug bridge.</summary>
    internal static BusinessSignInSheet? Current { get; private set; }

    internal BusinessSignInViewModel ViewModel => _viewModel;
#endif

    protected override NSView? InitialResponder => _email;

    protected override IEnumerable<NSTextField> Fields => [_email, _code];

    protected override void Opened() => _ = StartAsync();

    private async Task StartAsync()
    {
        try { await _viewModel.StartAsync(_openAtJoinStep); }
        catch (Exception exception) { Serilog.Log.Error(exception, "The work email sign-in could not start."); }
        if (_viewModel.IsEmailStep) Sheet.MakeFirstResponder(_email);
    }

    protected override void Closed()
    {
        _viewModel.CloseRequested -= CloseRequested;
        _scope.Dispose();
        _viewModel.Dispose();
#if DEBUG
        if (ReferenceEquals(Current, this)) Current = null;
#endif
    }

    private void CloseRequested(object? sender, EventArgs args) => Sheet.BeginInvokeOnMainThread(() => Finish(_viewModel.SignedInAccount is not null));

    /// <summary>Return runs the step's main button: Send code, Continue, or Verify.</summary>
    protected override Task PrimaryAsync()
    {
        var vm = _viewModel;
        if (vm.IsEmailStep) Run(vm.SendCodeCommand);
        else if (vm.IsReplaceStep) Run(vm.ConfirmReplaceCommand);
        else if (vm.IsCodeStep) Run(vm.VerifyCommand);
        return Task.CompletedTask;
    }

    private void ApplyStep()
    {
        var vm = _viewModel;
        Primary.Hidden = vm.IsJoinStep || vm.IsLoadingStep;
        Primary.Title = vm.IsReplaceStep ? Translator.BusinessSignIn_ReplaceContinue
            : vm.IsCodeStep ? Translator.BusinessSignIn_Verify
            : Translator.BusinessSignIn_SendCode;
        Primary.Enabled = !vm.IsBusy;
        SpinnerRow.Hidden = !(vm.IsBusy || vm.IsLoadingStep);
        if (SpinnerRow.Hidden) Spinner.StopAnimation(null); else Spinner.StartAnimation(null);
        _email.Enabled = !vm.IsBusy;
        _code.Enabled = !vm.IsBusy;
        if (vm.IsCodeStep && Sheet.FirstResponder is not NSTextView) Sheet.MakeFirstResponder(_code);
        Resize();
    }

    private NSView BuildJoin()
    {
        var vm = _viewModel;
        var failed = _bind.Visible(Row(Text(Translator.BusinessSignIn_LoadFailed), _bind.Button(Translator.Buttons_TryAgain, vm.RetryLoadCommand)),
            vm, nameof(vm.IsLoadFailed), static s => s.IsLoadFailed);
        var disabledTitle = WinoStyle.Label(Translator.Business_AccessDisabled_Title, WinoStyle.BodyStrong, WinoStyle.Caution, 0);
        var disabled = _bind.Visible(Column(disabledTitle, _bind.Label(vm, nameof(vm.DisabledText), static s => s.DisabledText, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText, 0)),
            vm, nameof(vm.HasDisabledNotice), static s => s.HasDisabledNotice);

        var join = _bind.Visible(_bind.Button(Translator.BusinessSignIn_Join, vm.JoinCommand, primary: true), vm, nameof(vm.CanJoin), static s => s.CanJoin);
        _bind.Bind(vm, nameof(vm.JoinButtonText), static s => s.JoinButtonText, text => join.Title = text);
        var cancelRequest = _bind.Visible(_bind.Button(Translator.BusinessSignIn_CancelRequest, vm.CancelRequestCommand), vm, nameof(vm.IsJoinPending), static s => s.IsJoinPending);
        var offer = _bind.Visible(Column(
                _bind.Label(vm, nameof(vm.JoinTitle), static s => s.JoinTitle, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0),
                _bind.Label(vm, nameof(vm.JoinDescription), static s => s.JoinDescription, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText, 0),
                _bind.Visible(Text(vm.FullText), vm, nameof(vm.IsJoinFull), static s => s.IsJoinFull),
                _bind.Visible(_bind.Label(vm, nameof(vm.PendingText), static s => s.PendingText, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText, 0), vm, nameof(vm.IsJoinPending), static s => s.IsJoinPending),
                Row(join, cancelRequest)),
            vm, nameof(vm.HasJoinOffer), static s => s.HasJoinOffer);

        _invites.Alignment = NSLayoutAttribute.Leading;
        var invites = _bind.Visible(Column(WinoStyle.Label(Translator.BusinessSignIn_InvitedTo, WinoStyle.BodyStrong, WinoStyle.PrimaryText), _invites),
            vm, nameof(vm.HasInvites), static s => s.HasInvites);
        _bind.Bind(vm, nameof(vm.Invites), static s => s.Invites, RebuildInvites);

        // "Start a team" opens the website's checkout, so an App Store build leaves it out.
        var startTeam = _bind.Button(Translator.BusinessSignIn_StartTeam, vm.StartTeamCommand);
        startTeam.Hidden = !vm.ShowsWebPurchaseLinks;
        var nothing = _bind.Visible(Column(Text(vm.NothingToJoinText), startTeam), vm, nameof(vm.HasNothingToJoin), static s => s.HasNothingToJoin);

        return Column(failed, disabled, offer, invites, nothing);
    }

    private void RebuildInvites(List<BusinessInviteItem>? items)
    {
        foreach (var view in _invites.ArrangedSubviews)
        {
            _invites.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
        }
        foreach (var invite in items ?? [])
        {
            var name = WinoStyle.Label(invite.OrganizationName, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
            var by = WinoStyle.Label(invite.InvitedByText, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText, 0);
            by.Hidden = !invite.HasInvitedBy;
            var full = WinoStyle.Label(invite.FullText, NSFont.SystemFontOfSize(12), WinoStyle.Caution, 0);
            full.Hidden = !invite.IsFull;
            var text = Column(name, by, full);
            var item = invite;
            var join = _bind.Button(Translator.BusinessSignIn_Join, () =>
            {
                if (_viewModel.AcceptInviteCommand.CanExecute(item)) _viewModel.AcceptInviteCommand.Execute(item);
            });
            join.Hidden = !invite.CanJoin;
            WinoAccessibility.Label(join, $"{Translator.BusinessSignIn_Join} {invite.OrganizationName}");
            var row = WinoLayout.HStack(12, text, WinoLayout.Spacer(), join);
            row.Alignment = NSLayoutAttribute.CenterY;
            var card = new WinoSurfaceView { Fill = WinoSettingsStyle.CardFill, Stroke = WinoSettingsStyle.CardStroke, StrokeWidth = 1, CornerRadius = 6 };
            WinoLayout.Fill(row, card, 10, 12, 10, 12);
            _invites.AddArrangedSubview(card);
            card.WidthAnchor.ConstraintEqualTo(_invites.WidthAnchor).Active = true;
        }
        Resize();
    }

    /// <summary>A step's views, shown while the ViewModel is on that step.</summary>
    private void AddStep(string property, Func<BusinessSignInViewModel, bool> read, params NSView[] views)
    {
        var column = Column(views);
        _bind.Visible(column, _viewModel, property, read);
        AddRow(column);
    }

    private static NSStackView Column(params NSView[] views)
    {
        var column = WinoLayout.VStack(10, views);
        column.Alignment = NSLayoutAttribute.Leading;
        foreach (var view in views)
        {
            // Labelled fields and nested columns take the full width; text and button rows stay at their own width.
            if (view is NSStackView { Orientation: NSUserInterfaceLayoutOrientation.Vertical }) view.WidthAnchor.ConstraintEqualTo(column.WidthAnchor).Active = true;
            else if (view is NSTextField or NSStackView or WinoSurfaceView) view.WidthAnchor.ConstraintLessThanOrEqualTo(column.WidthAnchor).Active = true;
        }
        return column;
    }

    private static NSStackView Row(params NSView[] views) => WinoLayout.HStack(8, views);

    private static NSTextField Text(string text) => WinoStyle.Label(text, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText, 0);

    private void TwoWay(NSTextField field, string property, Func<BusinessSignInViewModel, string> read, Action<BusinessSignInViewModel, string> write)
    {
        var applying = false;
        _bind.Bind(_viewModel, property, read, value =>
        {
            var text = value ?? string.Empty;
            if (field.StringValue == text) return;
            applying = true;
            try { field.StringValue = text; }
            finally { applying = false; }
        });
        field.Changed += (_, _) =>
        {
            if (!applying) write(_viewModel, field.StringValue ?? string.Empty);
        };
    }

    private static void Run(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }
}

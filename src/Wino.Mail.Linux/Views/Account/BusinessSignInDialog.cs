using System.Windows.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;

namespace Wino.Mail.Linux.Views.Account;

/// <summary>
/// Sign in with a work email (Windows BusinessSignInDialog over the shared BusinessSignInViewModel): the address, the
/// confirmation before another Wino Account is replaced, the emailed code with its resend countdown, then what the
/// organization offers (join, ask to join, invitations, or nothing yet). A member closes the dialog and Settings opens
/// Team and Business. The ViewModel is disposed when the dialog closes, which stops the countdown and open requests.
/// </summary>
internal sealed class BusinessSignInDialog
{
    private const int LogoSize = 48;
    private static readonly HttpClient BrandingClient = new(new SocketsHttpHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(15) };
    private const int MaxBrandingBytes = 4 * 1024 * 1024;

    private readonly BusinessSignInViewModel _viewModel;
    private readonly IDispatcher _dispatcher;
    private readonly bool _openAtJoinStep;
    private readonly FormDialog _form = new(Translator.BusinessSignIn_Title, null, string.Empty);
    private readonly BindingScope _scope = new();
    private readonly GtkBinder<BusinessSignInViewModel> _bind;
    private readonly Adw.EntryRow _email = WinoSettingsRows.Entry(Translator.BusinessSignIn_EmailLabel);
    private readonly Adw.EntryRow _code = WinoSettingsRows.Entry(Translator.BusinessSignIn_CodeLabel);
    private readonly Gtk.Picture _banner = Gtk.Picture.New();
    private readonly Gtk.Picture _logo = Gtk.Picture.New();
    private readonly Gtk.ListBox _invites = Gtk.ListBox.New();
    private readonly List<IDisposable> _inviteRows = [];
    private readonly CancellationTokenSource _closed = new();

    public BusinessSignInDialog(BusinessSignInViewModel viewModel, IDispatcher dispatcher, bool openAtJoinStep)
    {
        _viewModel = viewModel;
        _dispatcher = dispatcher;
        _openAtJoinStep = openAtJoinStep;
        viewModel.Dispatcher = dispatcher;
        _bind = new GtkBinder<BusinessSignInViewModel>(viewModel, _scope, dispatcher, exception => Serilog.Log.Error(exception, "Work email sign-in binding failed."));

        _form.ContentWidth = 460;
        _form.PrimaryVisible = false;

        _form.Add(BuildEmailStep());
        _form.Add(BuildReplaceStep());
        _form.Add(BuildCodeStep());
        _form.Add(BuildLoadingStep());
        _form.Add(BuildJoinStep());
        _form.Add(BuildStatus());

        _bind.Bind(nameof(viewModel.CloseButtonText), static s => s.CloseButtonText, text => _form.CancelText = text);
        _bind.Bind(nameof(viewModel.ErrorText), static s => s.ErrorText, text => _form.ShowError(string.IsNullOrEmpty(text) ? null : text));

        viewModel.CloseRequested += CloseRequested;
        _form.Own(new ActionDisposable(() =>
        {
            viewModel.CloseRequested -= CloseRequested;
            _closed.Cancel();
            ClearInvites();
            _scope.Dispose();
            viewModel.Dispose();
        }));
        _form.SetInitialFocus(_email);
        WinoLiveObjects.Track(this);
    }

    /// <summary>Main thread; the Wino Account this dialog signed in, or null.</summary>
    public async Task<WinoAccount?> PresentAsync(Gtk.Widget owner)
    {
#if DEBUG
        Current = this;
#endif
        try
        {
            var presented = _form.PresentAsync(owner);
            await _viewModel.StartAsync(_openAtJoinStep);
            if (_viewModel.IsCodeStep) _code.GrabFocus();
            await presented;
            return _viewModel.SignedInAccount;
        }
        finally
        {
#if DEBUG
            if (ReferenceEquals(Current, this)) Current = null;
#endif
            _closed.Dispose();
        }
    }

    private void CloseRequested(object? sender, EventArgs args) => _ = _dispatcher.ExecuteOnUIThread(() => _form.Close(true));

    private Gtk.Widget BuildEmailStep()
    {
        var vm = _viewModel;
        var step = Step(nameof(vm.IsEmailStep), static s => s.IsEmailStep);
        step.Append(Text(Translator.BusinessSignIn_EmailDescription, dim: true));

        _email.SetInputPurpose(Gtk.InputPurpose.Email);
        _email.SetActivatesDefault(false);
        _bind.BindText(_email, nameof(vm.Email), static s => s.Email, static (s, value) => s.Email = value);
        _bind.Bind(nameof(vm.IsBusy), static s => !s.IsBusy, _email.SetSensitive);
        _form.Own(GtkSignals.Connect<Adw.EntryRow>(h => _email.OnEntryActivated += h, h => _email.OnEntryActivated -= h, (_, _) => Run(vm.SendCodeCommand)));
        var group = Adw.PreferencesGroup.New();
        group.Add(_email);
        step.Append(group);

        step.Append(Buttons(Button(Translator.BusinessSignIn_SendCode, vm.SendCodeCommand, suggested: true)));
        return step;
    }

    private Gtk.Widget BuildReplaceStep()
    {
        var vm = _viewModel;
        var step = Step(nameof(vm.IsReplaceStep), static s => s.IsReplaceStep);
        var title = Text(Translator.BusinessSignIn_ReplaceTitle);
        title.AddCssClass("heading");
        title.AccessibleRole = Gtk.AccessibleRole.Heading;
        step.Append(title);
        var message = Text(string.Empty);
        _bind.BindText(message, nameof(vm.ReplaceMessage), static s => s.ReplaceMessage);
        step.Append(message);
        step.Append(Buttons(
            Button(Translator.BusinessSignIn_ReplaceContinue, vm.ConfirmReplaceCommand, suggested: true),
            Button(Translator.Buttons_Back, vm.BackToEmailCommand)));
        return step;
    }

    private Gtk.Widget BuildCodeStep()
    {
        var vm = _viewModel;
        var step = Step(nameof(vm.IsCodeStep), static s => s.IsCodeStep);
        var description = Text(string.Empty, dim: true);
        _bind.BindText(description, nameof(vm.CodeDescription), static s => s.CodeDescription);
        step.Append(description);

        _code.SetInputPurpose(Gtk.InputPurpose.Digits);
        _code.SetActivatesDefault(false);
        _bind.BindText(_code, nameof(vm.Code), static s => s.Code, static (s, value) => s.Code = value);
        _bind.Bind(nameof(vm.IsBusy), static s => !s.IsBusy, _code.SetSensitive);
        _form.Own(GtkSignals.Connect<Adw.EntryRow>(h => _code.OnEntryActivated += h, h => _code.OnEntryActivated -= h, (_, _) => Run(vm.VerifyCommand)));
        var group = Adw.PreferencesGroup.New();
        group.Add(_code);
        step.Append(group);

        var resend = Button(Translator.BusinessSignIn_Resend, vm.ResendCommand);
        _bind.Bind(nameof(vm.ResendText), static s => s.ResendText, text =>
        {
            resend.SetLabel(text);
            WinoA11y.Rename(resend, text);
        });
        var changeEmail = Button(Translator.BusinessSignIn_ChangeEmail, vm.BackToEmailCommand);
        changeEmail.AddCssClass("flat");
        step.Append(Buttons(Button(Translator.BusinessSignIn_Verify, vm.VerifyCommand, suggested: true), resend, changeEmail));
        return step;
    }

    private Gtk.Widget BuildLoadingStep()
    {
        var vm = _viewModel;
        var step = Step(nameof(vm.IsLoadingStep), static s => s.IsLoadingStep);
        step.SetOrientation(Gtk.Orientation.Horizontal);
        var spinner = Adw.Spinner.New();
        spinner.SetSizeRequest(20, 20);
        step.Append(spinner);
        step.Append(Text(Translator.BusinessSignIn_Loading));
        return step;
    }

    private Gtk.Widget BuildJoinStep()
    {
        var vm = _viewModel;
        var step = Step(nameof(vm.IsJoinStep), static s => s.IsJoinStep);
        step.SetSpacing(16);

        var signedIn = Text(string.Empty, dim: true);
        _bind.BindText(signedIn, nameof(vm.SignedInText), static s => s.SignedInText);
        step.Append(signedIn);

        var failed = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        failed.Append(Text(Translator.BusinessSignIn_LoadFailed));
        failed.Append(Buttons(Button(Translator.Buttons_TryAgain, vm.RetryLoadCommand)));
        _bind.BindVisible(failed, nameof(vm.IsLoadFailed), static s => s.IsLoadFailed);
        step.Append(failed);

        var disabled = new WinoInfoBar(WinoInfoBarSeverity.Warning, Translator.Business_AccessDisabled_Title, null) { IsClosable = false };
        _form.Own(disabled);
        _bind.Bind(nameof(vm.DisabledText), static s => s.DisabledText, text => disabled.Message = text);
        _bind.Bind(nameof(vm.HasDisabledNotice), static s => s.HasDisabledNotice, open => disabled.IsOpen = open);
        step.Append(disabled.Root);

        step.Append(BuildJoinOffer());
        step.Append(BuildInvites());

        var nothing = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        nothing.Append(Text(Translator.BusinessSignIn_None));
        nothing.Append(Buttons(Button(Translator.BusinessSignIn_StartTeam, vm.StartTeamCommand)));
        _bind.BindVisible(nothing, nameof(vm.HasNothingToJoin), static s => s.HasNothingToJoin);
        step.Append(nothing);
        return step;
    }

    private Gtk.Widget BuildJoinOffer()
    {
        var vm = _viewModel;
        var offer = Gtk.Box.New(Gtk.Orientation.Vertical, 12);

        _banner.SetContentFit(Gtk.ContentFit.Cover);
        _banner.SetCanShrink(true);
        _banner.SetSizeRequest(-1, 110);
        _banner.SetOverflow(Gtk.Overflow.Hidden);
        _banner.AddCssClass("card");
        WinoA11y.Label(_banner, null);
        _bind.Bind(nameof(vm.BannerUrl), static s => s.BannerUrl, url => LoadImage(_banner, url));
        offer.Append(_banner);

        var header = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        _logo.SetContentFit(Gtk.ContentFit.Contain);
        _logo.SetSizeRequest(LogoSize, LogoSize);
        _logo.SetValign(Gtk.Align.Start);
        _bind.Bind(nameof(vm.LogoUrl), static s => s.LogoUrl, url => LoadImage(_logo, url));
        _bind.Bind(nameof(vm.LogoName), static s => s.LogoName, name => WinoA11y.Label(_logo, name));
        header.Append(_logo);
        var texts = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        texts.SetHexpand(true);
        var title = Text(string.Empty);
        title.AddCssClass("heading");
        title.AccessibleRole = Gtk.AccessibleRole.Heading;
        _bind.BindText(title, nameof(vm.JoinTitle), static s => s.JoinTitle);
        var description = Text(string.Empty, dim: true);
        _bind.BindText(description, nameof(vm.JoinDescription), static s => s.JoinDescription);
        _bind.BindVisible(description, nameof(vm.JoinDescription), static s => s.JoinDescription.Length > 0);
        texts.Append(title);
        texts.Append(description);
        header.Append(texts);
        offer.Append(header);

        var full = Text(Translator.BusinessSignIn_Full);
        full.AddCssClass("warning");
        _bind.BindVisible(full, nameof(vm.IsJoinFull), static s => s.IsJoinFull);
        offer.Append(full);
        var pending = Text(string.Empty);
        _bind.BindText(pending, nameof(vm.PendingText), static s => s.PendingText);
        _bind.BindVisible(pending, nameof(vm.IsJoinPending), static s => s.IsJoinPending);
        offer.Append(pending);

        var join = Button(Translator.BusinessSignIn_Join, vm.JoinCommand, suggested: true);
        _bind.Bind(nameof(vm.JoinButtonText), static s => s.JoinButtonText, text =>
        {
            join.SetLabel(text);
            WinoA11y.Rename(join, text);
        });
        _bind.BindVisible(join, nameof(vm.CanJoin), static s => s.CanJoin);
        var cancelRequest = Button(Translator.BusinessSignIn_CancelRequest, vm.CancelRequestCommand);
        _bind.BindVisible(cancelRequest, nameof(vm.IsJoinPending), static s => s.IsJoinPending);
        offer.Append(Buttons(join, cancelRequest));

        _bind.BindVisible(offer, nameof(vm.HasJoinOffer), static s => s.HasJoinOffer);
        return offer;
    }

    private Gtk.Widget BuildInvites()
    {
        var vm = _viewModel;
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        var title = Text(Translator.BusinessSignIn_InvitedTo);
        title.AddCssClass("heading");
        title.AccessibleRole = Gtk.AccessibleRole.Heading;
        box.Append(title);
        _invites.SetSelectionMode(Gtk.SelectionMode.None);
        _invites.AddCssClass("boxed-list");
        WinoA11y.Label(_invites, Translator.BusinessSignIn_InvitedTo);
        box.Append(_invites);
        _bind.Bind(nameof(vm.Invites), static s => s.Invites, ShowInvites);
        _bind.Bind(nameof(vm.IsBusy), static s => s.IsBusy, _ => _invites.SetSensitive(!_viewModel.IsBusy));
        _bind.BindVisible(box, nameof(vm.HasInvites), static s => s.HasInvites);
        return box;
    }

    private void ShowInvites(List<BusinessInviteItem> invites)
    {
        ClearInvites();
        foreach (var invite in invites)
        {
            var row = Adw.ActionRow.New();
            row.SetTitle(GLib.Functions.MarkupEscapeText(invite.OrganizationName, -1));
            if (invite.HasInvitedBy) row.SetSubtitle(GLib.Functions.MarkupEscapeText(invite.InvitedByText, -1));
            if (invite.HasLogo)
            {
                var logo = Gtk.Picture.New();
                logo.SetContentFit(Gtk.ContentFit.Contain);
                logo.SetSizeRequest(32, 32);
                logo.SetValign(Gtk.Align.Center);
                WinoA11y.Label(logo, invite.LogoName);
                LoadImage(logo, invite.LogoUrl);
                row.AddPrefix(logo);
            }
            if (invite.CanJoin)
            {
                var join = Gtk.Button.NewWithLabel(Translator.BusinessSignIn_Join);
                join.SetValign(Gtk.Align.Center);
                join.AddCssClass("suggested-action");
                WinoA11y.Rename(join, $"{Translator.BusinessSignIn_Join} {invite.OrganizationName}");
                _inviteRows.Add(GtkSignals.OnClicked(join, () =>
                {
                    if (_viewModel.AcceptInviteCommand.CanExecute(invite)) _viewModel.AcceptInviteCommand.Execute(invite);
                }));
                row.AddSuffix(join);
            }
            else
            {
                var full = Gtk.Label.New(invite.FullText);
                full.SetWrap(true);
                full.SetMaxWidthChars(24);
                full.AddCssClass("warning");
                row.AddSuffix(full);
            }
            WinoA11y.Label(row, invite.OrganizationName);
            _invites.Append(row);
        }
    }

    private void ClearInvites()
    {
        foreach (var subscription in _inviteRows) subscription.Dispose();
        _inviteRows.Clear();
        _invites.RemoveAll();
    }

    private Gtk.Widget BuildStatus()
    {
        var vm = _viewModel;
        var status = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        var spinner = Adw.Spinner.New();
        spinner.SetHalign(Gtk.Align.Start);
        spinner.SetSizeRequest(16, 16);
        _bind.Bind(nameof(vm.IsBusy), static s => s.IsBusy && !s.IsLoadingStep, spinner.SetVisible);
        status.Append(spinner);
        var info = Text(string.Empty, dim: true);
        _bind.BindText(info, nameof(vm.InfoText), static s => s.InfoText);
        _bind.BindVisible(info, nameof(vm.HasInfo), static s => s.HasInfo);
        status.Append(info);
        return status;
    }

    /// <summary>The anonymous branding image; nothing is shown while it loads or when it fails.</summary>
    private void LoadImage(Gtk.Picture picture, string? url)
    {
        picture.SetPaintable(null);
        picture.SetVisible(false);
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return;
        var token = _closed.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                using var response = await BrandingClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBrandingBytes) return;
                var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
                if (bytes.Length is 0 or > MaxBrandingBytes) return;
                await _dispatcher.ExecuteOnUIThread(() =>
                {
                    if (token.IsCancellationRequested || Textures.FromBytes(bytes) is not { } texture) return;
                    picture.SetPaintable(texture);
                    picture.SetVisible(true);
                });
            }
            catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or ObjectDisposedException)
            {
                Serilog.Log.Debug("A branding image was not loaded: {Message}", exception.Message);
            }
        });
    }

    private Gtk.Box Step(string property, Func<BusinessSignInViewModel, bool> visible)
    {
        var step = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        _bind.BindVisible(step, property, visible);
        return step;
    }

    private Gtk.Button Button(string text, ICommand command, bool suggested = false)
    {
        var button = Gtk.Button.NewWithLabel(text);
        if (suggested) button.AddCssClass("suggested-action");
        WinoA11y.Rename(button, text);
        _bind.BindCommand(button, command);
        return button;
    }

    private static Gtk.Label Text(string text, bool dim = false)
    {
        var label = Gtk.Label.New(text);
        label.SetWrap(true);
        label.SetXalign(0);
        if (dim) label.AddCssClass("dim-label");
        return label;
    }

    private static Adw.WrapBox Buttons(params Gtk.Widget[] buttons)
    {
        var box = Adw.WrapBox.New();
        box.SetChildSpacing(8);
        box.SetLineSpacing(8);
        foreach (var button in buttons) box.Append(button);
        return box;
    }

    private static void Run(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }

#if DEBUG
    internal static BusinessSignInDialog? Current { get; private set; }

    internal string Describe()
    {
        var vm = _viewModel;
        return $"step={vm.Step} busy={vm.IsBusy} error='{vm.ErrorText}' info='{vm.InfoText}' resend='{vm.ResendText}' signedIn='{vm.SignedInText}' "
            + $"joinOffer={vm.HasJoinOffer} joinTitle='{vm.JoinTitle}' canJoin={vm.CanJoin} pending={vm.IsJoinPending} full={vm.IsJoinFull} "
            + $"invites={vm.Invites.Count} nothing={vm.HasNothingToJoin} failed={vm.IsLoadFailed} disabled={vm.HasDisabledNotice} "
            + $"banner={_banner.GetVisible()} logo={_logo.GetVisible()} close='{vm.CloseButtonText}'";
    }

    internal void DebugSet(string field, string value)
    {
        if (field == "email") _email.SetText(value);
        else if (field == "code") _code.SetText(value);
    }

    internal void DebugRun(string command)
    {
        var vm = _viewModel;
        Run(command switch
        {
            "send" => vm.SendCodeCommand,
            "replace" => vm.ConfirmReplaceCommand,
            "back" => vm.BackToEmailCommand,
            "resend" => vm.ResendCommand,
            "verify" => vm.VerifyCommand,
            "join" => vm.JoinCommand,
            "cancel-request" => vm.CancelRequestCommand,
            "retry" => vm.RetryLoadCommand,
            _ => throw new ArgumentException("Unknown command " + command)
        });
    }

    internal void DebugAcceptInvite(int index)
    {
        if (index >= 0 && index < _viewModel.Invites.Count && _viewModel.AcceptInviteCommand.CanExecute(_viewModel.Invites[index]))
            _viewModel.AcceptInviteCommand.Execute(_viewModel.Invites[index]);
    }

    internal void DebugClose() => _form.Dialog.Close();
#endif
}

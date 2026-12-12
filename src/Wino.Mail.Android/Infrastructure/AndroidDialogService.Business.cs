using System.ComponentModel;
using System.Windows.Input;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Google.Android.Material.Button;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Infrastructure;

/// <summary>
/// "Sign in with a work email" (Windows BusinessSignInDialog) over the shared <see cref="BusinessSignInViewModel"/>: the
/// work email, the replace step when another Wino Account is signed in, the emailed code, then what the organization
/// state offers (join, ask to join, invitations, or "Start a team"). One form dialog whose primary button follows the
/// step; the dialog's own Cancel or Close is the ViewModel's close text.
/// </summary>
public sealed partial class AndroidDialogService
{
    private static readonly HttpClient BrandingClient = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<WinoAccount?> ShowBusinessSignInDialogAsync(bool openAtJoinStep = false)
    {
        var vm = services.GetRequiredService<BusinessSignInViewModel>();
        vm.Dispatcher = dispatcher;
        try
        {
            await FormAsync<bool>(activity => BuildBusinessSignInForm(activity, vm, openAtJoinStep), false);
        }
        finally
        {
            vm.Dispose();
        }
        return vm.SignedInAccount;
    }

    private static AndroidFormDialog<bool> BuildBusinessSignInForm(AndroidX.AppCompat.App.AppCompatActivity activity, BusinessSignInViewModel vm, bool openAtJoinStep)
    {
        var form = new AndroidFormDialog<bool>(activity, Translator.BusinessSignIn_Title, null, Translator.BusinessSignIn_SendCode);
        var updates = new List<Action>();
        void Watch(Action update) { updates.Add(update); update(); }
        TextView Label(string text, WinoTextStyle style = WinoTextStyle.BodySecondary)
            => WinoTokens.Style(new TextView(activity) { Text = text }, style);
        MaterialButton Button(string title, ICommand command, Func<object?>? parameter = null, bool primary = false, bool watch = true)
        {
            var button = SettingsBinder.CreateButton(activity, title, outlined: !primary);
            button.Click += (_, _) =>
            {
                var argument = parameter?.Invoke();
                if (command.CanExecute(argument)) command.Execute(argument);
            };
            if (watch) Watch(() => button.Enabled = command.CanExecute(parameter?.Invoke()));
            else button.Enabled = command.CanExecute(parameter?.Invoke());
            command.CanExecuteChanged += (_, _) => button.Post(() => button.Enabled = command.CanExecute(parameter?.Invoke()));
            return button;
        }
        LinearLayout Section(params View[] views)
        {
            var stack = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            foreach (var view in views)
            {
                var layout = view.LayoutParameters is LinearLayout.LayoutParams sized
                    ? new LinearLayout.LayoutParams(sized.Width, sized.Height)
                    : new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                if (stack.ChildCount > 0) layout.TopMargin = WinoTokens.Px(activity, Resource.Dimension.wino_space_s);
                stack.AddView(view, layout);
            }
            return stack;
        }
        View Buttons(params View[] buttons)
            => Views.Settings.WinoAccountSettings.IntelligenceViews.Flow(activity, buttons, Resource.Dimension.wino_space_s);
        void Show(View view, bool visible) => view.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;

        // Header: who is signed in once the code is accepted.
        var signedIn = form.Add(Label(string.Empty));
        Watch(() => { signedIn.Text = vm.SignedInText; Show(signedIn, vm.IsJoinStep && vm.SignedInText.Length > 0); });

        // Step 1: the work email.
        var emailLayout = SettingsBinder.CreateTextField(activity, Translator.BusinessSignIn_EmailLabel);
        emailLayout.HelperText = Translator.BusinessSignIn_EmailPlaceholder;
        var email = emailLayout.EditText!;
        email.InputType = global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextVariationEmailAddress;
        email.Text = vm.Email;
        email.TextChanged += (_, _) => { if (vm.Email != (email.Text ?? string.Empty)) vm.Email = email.Text ?? string.Empty; };
        var emailStep = form.Add(Section(Label(Translator.BusinessSignIn_EmailDescription), emailLayout));

        // Another Wino Account is signed in: it is replaced only after the person agrees.
        var replaceMessage = Label(string.Empty);
        var replaceStep = form.Add(Section(Label(Translator.BusinessSignIn_ReplaceTitle, WinoTextStyle.BodyStrong), replaceMessage,
            Buttons(Button(Translator.Buttons_Back, vm.BackToEmailCommand))));
        Watch(() => replaceMessage.Text = vm.ReplaceMessage);

        // Step 2: the code from the email.
        var codeDescription = Label(string.Empty);
        var codeLayout = SettingsBinder.CreateTextField(activity, Translator.BusinessSignIn_CodeLabel);
        var code = codeLayout.EditText!;
        code.InputType = global::Android.Text.InputTypes.ClassNumber;
        code.TextChanged += (_, _) => { if (vm.Code != (code.Text ?? string.Empty)) vm.Code = code.Text ?? string.Empty; };
        var resend = Button(Translator.BusinessSignIn_Resend, vm.ResendCommand);
        var codeStep = form.Add(Section(codeDescription, codeLayout,
            Buttons(resend, Button(Translator.BusinessSignIn_ChangeEmail, vm.BackToEmailCommand))));
        Watch(() => codeDescription.Text = vm.CodeDescription);
        Watch(() => resend.Text = vm.ResendText);

        // Reading the organization state after the code.
        var loadingStep = form.Add(Label(Translator.BusinessSignIn_Loading));

        // Step 3: what the state offers.
        var loadFailed = Section(Label(Translator.BusinessSignIn_LoadFailed), Buttons(Button(Translator.Buttons_TryAgain, vm.RetryLoadCommand)));
        var disabled = Label(string.Empty);
        var disabledSection = Section(Label(Translator.Business_AccessDisabled_Title, WinoTextStyle.BodyStrong), disabled);
        var banner = new ImageView(activity) { ImportantForAccessibility = ImportantForAccessibility.No };
        banner.SetScaleType(ImageView.ScaleType.CenterCrop);
        banner.SetAdjustViewBounds(true);
        var logo = new ImageView(activity);
        logo.SetScaleType(ImageView.ScaleType.FitCenter);
        int logoSize = WinoTokens.Px(activity, Resource.Dimension.wino_winoaccount_logo);
        logo.LayoutParameters = new LinearLayout.LayoutParams(logoSize, logoSize);
        var joinTitle = Label(string.Empty, WinoTextStyle.BodyStrong);
        var joinDescription = Label(string.Empty);
        var full = Label(vm.FullText);
        var pending = Label(string.Empty);
        var join = Button(Translator.BusinessSignIn_Join, vm.JoinCommand, primary: true);
        var cancelRequest = Button(Translator.BusinessSignIn_CancelRequest, vm.CancelRequestCommand);
        var joinOffer = Section(banner, logo, joinTitle, joinDescription, full, pending, Buttons(join, cancelRequest));
        var invites = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var invitesSection = Section(Label(Translator.BusinessSignIn_InvitedTo, WinoTextStyle.BodyStrong), invites);
        var startTeam = Button(Translator.BusinessSignIn_StartTeam, vm.StartTeamCommand);
        var nothing = Section(Label(vm.NothingToJoinText), Buttons(startTeam));
        var joinStep = form.Add(Section(loadFailed, disabledSection, joinOffer, invitesSection, nothing));

        // Request status.
        var info = form.Add(Label(string.Empty), Resource.Dimension.wino_space_s);
        var error = form.Add(Label(string.Empty), Resource.Dimension.wino_space_s);
        error.SetTextColor(WinoColors.Critical(activity));
        error.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        info.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;

        string? bannerShown = null, logoShown = null;
        Watch(() =>
        {
            Show(emailStep, vm.IsEmailStep);
            Show(replaceStep, vm.IsReplaceStep);
            Show(codeStep, vm.IsCodeStep);
            Show(loadingStep, vm.IsLoadingStep);
            Show(joinStep, vm.IsJoinStep);
            Show(loadFailed, vm.IsLoadFailed);
            Show(disabledSection, vm.HasDisabledNotice);
            disabled.Text = vm.DisabledText;
            Show(joinOffer, vm.HasJoinOffer);
            joinTitle.Text = vm.JoinTitle;
            joinDescription.Text = vm.JoinDescription;
            Show(full, vm.IsJoinFull);
            pending.Text = vm.PendingText;
            Show(pending, vm.IsJoinPending);
            join.Text = vm.JoinButtonText;
            Show(join, vm.CanJoin);
            Show(cancelRequest, vm.IsJoinPending);
            Show(invitesSection, vm.HasInvites);
            Show(nothing, vm.HasNothingToJoin);
            Show(startTeam, vm.ShowsWebPurchaseLinks);
            info.Text = vm.InfoText;
            Show(info, vm.HasInfo);
            error.Text = vm.ErrorText;
            Show(error, vm.HasError);
            if (vm.IsCodeStep && (code.Text ?? string.Empty) != vm.Code) code.Text = vm.Code;
            if (vm.IsEmailStep && (email.Text ?? string.Empty) != vm.Email) email.Text = vm.Email;

            if (bannerShown != vm.BannerUrl) { bannerShown = vm.BannerUrl; LoadBranding(banner, vm.BannerUrl); }
            if (logoShown != vm.LogoUrl) { logoShown = vm.LogoUrl; LoadBranding(logo, vm.LogoUrl); }
            logo.ContentDescription = vm.LogoName;

            form.PrimaryVisible = vm.IsEmailStep || vm.IsReplaceStep || vm.IsCodeStep;
            form.PrimaryText = vm.IsReplaceStep ? Translator.BusinessSignIn_ReplaceContinue
                : vm.IsCodeStep ? Translator.BusinessSignIn_Verify
                : Translator.BusinessSignIn_SendCode;
            form.SecondaryText = vm.CloseButtonText;
            form.SetBusy(vm.IsBusy);
        });

        List<BusinessInviteItem>? invitesShown = null;
        Watch(() =>
        {
            if (ReferenceEquals(invitesShown, vm.Invites)) return;
            invitesShown = vm.Invites;
            invites.RemoveAllViews();
            foreach (var invite in vm.Invites)
            {
                var inviteLogo = new ImageView(activity) { ContentDescription = invite.LogoName };
                inviteLogo.SetScaleType(ImageView.ScaleType.FitCenter);
                LoadBranding(inviteLogo, invite.LogoUrl);
                var name = Label(invite.OrganizationName, WinoTextStyle.Body);
                var by = Label(invite.InvitedByText);
                Show(by, invite.HasInvitedBy);
                var inviteFull = Label(invite.FullText);
                Show(inviteFull, invite.IsFull);
                var accept = Button(Translator.BusinessSignIn_Join, vm.AcceptInviteCommand, () => invite, watch: false);
                Show(accept, invite.CanJoin);
                var texts = Section(name, by, inviteFull, Buttons(accept));
                var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
                int size = WinoTokens.Px(activity, Resource.Dimension.wino_m3_settings_leading_slot);
                row.AddView(inviteLogo, new LinearLayout.LayoutParams(size, size));
                row.AddView(texts, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1) { MarginStart = WinoTokens.Px(activity, Resource.Dimension.wino_space_m) });
                var layout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = WinoTokens.Px(activity, Resource.Dimension.wino_space_s) };
                invites.AddView(row, layout);
            }
        });

        PropertyChangedEventHandler changed = (_, _) => activity.RunOnUiThread(() =>
        {
            try
            {
                foreach (var update in updates.ToArray()) update();
                form.Refresh();
            }
            catch (Exception exception) { Serilog.Log.Warning(exception, "The work email sign-in could not show its state."); }
        });
        vm.PropertyChanged += changed;
        EventHandler close = (_, _) => activity.RunOnUiThread(() => form.Finish(vm.SignedInAccount is not null));
        vm.CloseRequested += close;
        form.Closed = () =>
        {
            vm.PropertyChanged -= changed;
            vm.CloseRequested -= close;
            code.Text = string.Empty;
        };

        form.CanConfirm = () => vm.IsReplaceStep ? vm.ConfirmReplaceCommand.CanExecute(null)
            : vm.IsCodeStep ? vm.VerifyCommand.CanExecute(null)
            : vm.SendCodeCommand.CanExecute(null);
        form.Primary = () =>
        {
            ICommand command = vm.IsReplaceStep ? vm.ConfirmReplaceCommand : vm.IsCodeStep ? vm.VerifyCommand : vm.SendCodeCommand;
            if (command.CanExecute(null)) command.Execute(null);
            return Task.CompletedTask;
        };
        email.EditorAction += (_, args) =>
        {
            args.Handled = vm.SendCodeCommand.CanExecute(null);
            if (args.Handled) vm.SendCodeCommand.Execute(null);
        };
        code.EditorAction += (_, args) =>
        {
            args.Handled = vm.VerifyCommand.CanExecute(null);
            if (args.Handled) vm.VerifyCommand.Execute(null);
        };
        foreach (var command in new ICommand[] { vm.SendCodeCommand, vm.ConfirmReplaceCommand, vm.VerifyCommand })
            command.CanExecuteChanged += (_, _) => activity.RunOnUiThread(form.Refresh);

        _ = StartAsync();
        return form;

        async Task StartAsync()
        {
            try { await vm.StartAsync(openAtJoinStep); }
            catch (Exception exception) { Serilog.Log.Warning(exception, "The work email sign-in could not start."); }
        }
    }

    /// <summary>The organization's banner or logo (anonymous API address, no revision means none).</summary>
    private static void LoadBranding(ImageView view, string url)
    {
        view.SetImageDrawable(null);
        view.Visibility = ViewStates.Gone;
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        _ = LoadAsync();

        async Task LoadAsync()
        {
            try
            {
                var bytes = await BrandingClient.GetByteArrayAsync(uri).ConfigureAwait(false);
                var bitmap = await BitmapFactory.DecodeByteArrayAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                if (bitmap is null) return;
                view.Post(() =>
                {
                    view.SetImageBitmap(bitmap);
                    view.Visibility = ViewStates.Visible;
                });
            }
            catch (Exception exception) { Serilog.Log.Debug(exception, "The organization's branding image could not be loaded."); }
        }
    }
}

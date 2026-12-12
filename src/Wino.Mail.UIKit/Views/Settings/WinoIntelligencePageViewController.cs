using System.Windows.Input;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Ai;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.Core.Illustrations;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Wino Intelligence home (Windows WinoIntelligencePage, shared WinoAccountManagementPageViewModel), in the Windows
/// section order. Without access: the hero with the one call to action, "What's included" and the locked features.
/// With access: the status group (subscription and this month's usage), Wino Assistant where the platform has it, Smart
/// Labels and Daily Briefing, the languages and the Privacy section with the AI provider access switch.
/// </summary>
public sealed class WinoIntelligencePageViewController(WinoAccountManagementPageViewModel viewModel,
    IMailDialogService dialogs, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<WinoAccountManagementPageViewModel>(viewModel, dispatcher, logger)
{
    internal const string LearnMoreUrl = "https://www.winomail.app/intelligence";
    private readonly UIStackView _usageRows = WinoLayout.VStack(14);
    private readonly UIStackView _content = WinoLayout.VStack(WinoSettingsStyle.GroupSpacing);
    private WinoTextSwitch? _consent;
    private UIView? _loading;
    private UIActivityIndicatorView? _loadingSpinner;
    private bool _applyingConsent;
    private bool _revealed;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        // First load: the page starts with default ViewModel state (signed out, no access). Showing it would flash the
        // offer before the cached account state lands, so the content stays hidden behind one spinner until then.
        _loading = Add(IntelligenceViews.LoadingState(out var loadingSpinner));
        _loadingSpinner = loadingSpinner;
        _content.Alignment = UIStackViewAlignment.Fill;
        _content.Hidden = true;
        Add(_content);

        // The network refresh row appears only when the refresh is slow, so a quick refresh does not push the rows down.
        var spinner = IntelligenceViews.Spinner();
        var updating = Row(spinner, WinoStyle.Label(Translator.WinoIntelligence_Updating, WinoStyle.Body, WinoStyle.PrimaryText));
        var showUpdating = IntelligenceViews.DelayedProgressRow(updating, spinner, () => !Bindings.IsDisposed);
        Bind.Bind(vm, nameof(vm.IsIntelligenceRefreshing), s => s.IsIntelligenceRefreshing, on =>
        {
            // The refresh starts after the account state and the cached snapshot are applied.
            if (on) Reveal();
            showUpdating(on);
        });
        AddContent(updating);
        AddContent(CommandBar(WinoInfoBarSeverity.Informational, nameof(vm.PurchaseStatusMessage), s => s.PurchaseStatusMessage,
            vm.RefreshPurchasesText, vm.RefreshPurchasesCommand));
        var refreshError = CommandBar(WinoInfoBarSeverity.Warning, nameof(vm.IntelligenceRefreshError), s => s.IntelligenceRefreshError,
            Translator.Buttons_Retry, vm.RetryIntelligenceRefreshCommand);
        refreshError.IsClosable = true;
        AddContent(refreshError);
        AddContent(Bar(WinoInfoBarSeverity.Warning, nameof(vm.SubscriptionEndedText), s => s.IsAiPackEnded ? s.SubscriptionEndedText : null, nameof(vm.IsAiPackEnded)));
        AddContent(Bar(WinoInfoBarSeverity.Error, nameof(vm.ConsentErrorMessage), s => s.HasConsentError ? s.ConsentErrorMessage : null));
        AddContent(Bar(WinoInfoBarSeverity.Warning, nameof(vm.ConsentDataDeletionStatus), s => s.IsConsentDeletionPending ? Translator.WinoAccount_IntelligenceConsentDeletionPending : null));
        AddContent(Bar(WinoInfoBarSeverity.Error, nameof(vm.ConsentDataDeletionStatus), s => s.IsConsentDeletionFailed ? Translator.WinoAccount_IntelligenceConsentDeletionFailed : null));

        AddContent(Bind.Visible(OfferPanel(), vm, nameof(vm.HasIntelligenceAccess), s => s.HasNoIntelligenceAccess));
        AddContent(Bind.Visible(SubscribedPanel(), vm, nameof(vm.HasIntelligenceAccess), s => s.HasIntelligenceAccess));

        // Windows keeps Refresh in the subscription card; on iOS a page's Refresh is a bar button (18 Oct 2026).
        var refresh = BarButton(WinoIconGlyph.ArrowClockwise, Translator.Buttons_Refresh, vm.RefreshPurchasesCommand);
        Bind.Bind(vm, nameof(vm.HasIntelligenceAccess), s => s.HasIntelligenceAccess, on => SetBarItemVisible(refresh, on));

        // A snapshot apply clears and refills the collections.
        Bind.Collection(vm.IntelligenceUsageItems, RebuildUsage);
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        try { await ViewModel.InitializeAsync(mode, parameter); }
        finally { await Dispatcher.ExecuteOnUIThread(Reveal); }
    }

    private void Reveal()
    {
        if (_revealed || Bindings.IsDisposed) return;
        _revealed = true;
        _loadingSpinner?.StopAnimating();
        if (_loading is not null) _loading.Hidden = true;
        _content.Hidden = false;
    }

    private T AddContent<T>(T view) where T : UIView
    {
        view.TranslatesAutoresizingMaskIntoConstraints = false;
        _content.AddArrangedSubview(view);
        return view;
    }

    private static UIStackView Panel(params UIView[] views)
    {
        var panel = WinoLayout.VStack(WinoSettingsStyle.GroupSpacing, views);
        panel.Alignment = UIStackViewAlignment.Fill;
        return panel;
    }

    /// <summary>An info bar whose message is re-read when <paramref name="property"/> or any of <paramref name="alsoWatch"/> changes.</summary>
    private WinoInfoBar Bar(WinoInfoBarSeverity severity, string property, Func<WinoAccountManagementPageViewModel, string?> message, params string[] alsoWatch)
    {
        var bar = InfoBar(severity, null, null);
        foreach (var watched in alsoWatch.Prepend(property))
            Bind.Bind(ViewModel, watched, message, text => { bar.Message = text; bar.Hidden = string.IsNullOrWhiteSpace(text); });
        return bar;
    }

    private WinoInfoBar CommandBar(WinoInfoBarSeverity severity, string property, Func<WinoAccountManagementPageViewModel, string?> message, string action, ICommand command)
    {
        var bar = Bar(severity, property, message);
        bar.ActionTitle = action;
        EventHandler handler = (_, _) => { if (command.CanExecute(null)) command.Execute(null); };
        bar.ActionInvoked += handler;
        Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= handler));
        return bar;
    }

    #region Offer

    /// <summary>
    /// Without access: the page intro with the promotion art and one primary action (Get Wino Intelligence, or Subscribe
    /// once signed in), then the four included features and the purchase terms the platform requires.
    /// </summary>
    private UIView OfferPanel()
    {
        var vm = ViewModel;
        var intro = new WinoSettingsPageIntro(Translator.WinoIntelligence_SettingsTitle, Translator.Mobile_Intelligence_OfferText,
            artwork: new WinoIllustrationView(WinoIllustrations.IntelligencePromotion, 96))
        {
            AccessibilityIdentifier = "WinoIntelligenceHero",
        };
        Bind.Bind(vm, nameof(vm.IsSignedIn), s => s.IsSignedIn, _ => ApplyOfferActions(intro));
        Bind.Bind(vm, nameof(vm.HeroSubscribeButtonText), s => s.HeroSubscribeButtonText, _ => ApplyOfferActions(intro));

        var included = new WinoSettingsGroup(Translator.Mobile_Intelligence_Included);
        included.AddRange(
            InfoRow(Translator.SemanticIndex_Title, null),
            InfoRow(Translator.Mobile_Intelligence_DailyBriefing, null),
            InfoRow(Translator.Mobile_Intelligence_SummariesRewrites, null),
            InfoRow(Translator.Mobile_Intelligence_Translation, null));

        var addOn = vm.AiPackAddOn;
        var error = Bind.Label(addOn, nameof(addOn.ErrorText), a => a.ErrorText, WinoStyle.Caption, WinoStyle.Caution, 0);
        Bind.Visible(error, addOn, nameof(addOn.ShowErrorState), a => a.ShowErrorState);
        var notes = WinoLayout.VStack(8, error);
        notes.Alignment = UIStackViewAlignment.Fill;
        if (vm.UsesAppStorePurchases)
        {
            // Guideline 3.1.2: the price, length, renewal and the Terms of Use and Privacy Policy links sit next to the purchase.
            notes.AddArrangedSubview(Bind.Label(vm, nameof(vm.AppStoreAiPackPriceText), s => s.AppStoreAiPackPriceText, WinoStyle.Caption, WinoStyle.SecondaryText, 0));
            notes.AddArrangedSubview(AppStoreSubscriptionTerms.Create());
        }
        notes.AddArrangedSubview(Bind.Label(vm, nameof(vm.IntelligenceHeroTermsText), s => s.IntelligenceHeroTermsText, WinoStyle.Caption, WinoStyle.SecondaryText, 0));

        return Panel(intro, included, notes);
    }

    /// <summary>Get Wino Intelligence and Create account signed out; Subscribe and Learn more signed in.</summary>
    private void ApplyOfferActions(WinoSettingsPageIntro intro)
    {
        var vm = ViewModel;
        if (vm.IsSignedIn)
        {
            intro.SetActions(vm.HeroSubscribeButtonText, () => Run(vm.PurchaseAddOnCommand, vm.AiPackAddOn),
                Translator.Buttons_LearnMore, () => IntelligenceViews.OpenUrl(LearnMoreUrl));
            return;
        }
        intro.SetActions(Translator.WinoIntelligence_GetButton, () => Run(vm.GetWinoIntelligenceCommand),
            Translator.Mobile_Account_CreateAccount, () => Run(vm.RegisterCommand));
    }

    private void Run(ICommand? command, object? parameter = null)
    {
        try
        {
            if (command?.CanExecute(parameter) == true) command.Execute(parameter);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    #endregion

    #region Subscribed

    private UIView SubscribedPanel() => Panel(StatusGroup(), FeaturesGroup(), LanguagesGroup(), PrivacyGroup());

    /// <summary>Status: Active or Limit reached with the renewal line, the plan, then this month's usage per bucket.</summary>
    private UIView StatusGroup()
    {
        var vm = ViewModel;
        var plan = InfoRow(Translator.Mobile_Intelligence_Plan, null);
        Bind.Bind(vm, nameof(vm.IsLimitReached), s => s.IsLimitReached,
            limited => plan.Value = limited ? Translator.WinoIntelligence_Status_LimitReached : Translator.WinoAccount_Management_ActiveShort);
        var renews = InfoRow(Translator.Mobile_Intelligence_Renews, null);
        Bind.Bind(vm, nameof(vm.SubscriptionRenewalLine), s => s.SubscriptionRenewalLine, text => renews.Value = string.IsNullOrWhiteSpace(text) ? null : text);
        _usageRows.Alignment = UIStackViewAlignment.Fill;
        var usage = new WinoSettingsRow(Translator.Mobile_Intelligence_ThisMonth) { Detail = _usageRows };
        Bind.Visible(usage, vm, nameof(vm.IsIntelligenceUsageAvailable), s => s.IsIntelligenceUsageAvailable);
        var manage = CommandRow(Translator.WinoIntelligence_ManageSubscription, vm.ManageSubscriptionCommand);
        manage.AccessibilityIdentifier = "WinoIntelligenceManageSubscriptionButton";
        Bind.Visible(manage, vm, nameof(vm.CanManageSubscription), s => s.CanManageSubscription);

        var group = new WinoSettingsGroup();
        group.Add(Bar(WinoInfoBarSeverity.Informational, nameof(vm.ExhaustedBucketsText), s => s.HasExhaustedBuckets ? s.ExhaustedBucketsText : null, nameof(vm.HasExhaustedBuckets)));
        group.AddRange(plan, renews, usage, manage);
        return group;
    }

    /// <summary>Windows IntelligenceUsageBucketTemplate: name and value, then the bar (red once the bucket is used up).</summary>
    private void RebuildUsage()
    {
        IntelligenceViews.Clear(_usageRows);
        foreach (var item in ViewModel.IntelligenceUsageItems.ToList())
        {
            var name = WinoStyle.Label(item.DisplayName, WinoStyle.Body, WinoStyle.PrimaryText);
            name.LineBreakMode = UILineBreakMode.TailTruncation;
            WinoLayout.Priorities(name, UILayoutConstraintAxis.Horizontal, 1, 250);
            var value = WinoStyle.Label(item.Value, WinoStyle.Description, WinoStyle.SecondaryText);
            WinoLayout.Priorities(value, UILayoutConstraintAxis.Horizontal, 750, 750);
            var top = WinoLayout.HStack(8, name, value);
            var bar = new WinoBarView { Value = item.Percentage, ShowError = item.IsExhausted };
            WinoAccessibility.Label(bar, item.DisplayName);
            bar.AccessibilityIdentifier = item.Bucket;
            var row = WinoLayout.VStack(6, top, bar);
            row.Alignment = UIStackViewAlignment.Fill;
            _usageRows.AddArrangedSubview(row);
        }
    }

    /// <summary>Wino Assistant (only where the platform has Voice Control), then Smart Labels and Daily Briefing.</summary>
    private UIView FeaturesGroup()
    {
        var vm = ViewModel;
        var assistant = NavigationRow(Translator.WinoIntelligence_Voice_Title, () => vm.OpenVoiceControlCommand.Execute(null));
        Bind.Visible(assistant, vm, nameof(vm.HasIntelligenceAccess), s => s.ShowVoiceCommandsCard);
        var classification = NavigationRow(Translator.Mobile_Intelligence_SmartLabels, () => vm.OpenMailClassificationCommand.Execute(null));
        return Group(null, assistant, classification);
    }

    /// <summary>Languages: the default translation and summary languages, each a value row that pushes its list.</summary>
    private UIView LanguagesGroup()
    {
        var vm = ViewModel;
        var translate = Bind.ChoiceRow<WinoAccountManagementPageViewModel, AiTranslateLanguageOption>(vm, Translator.Mobile_Intelligence_Translate,
            s => s.AvailableAiLanguages, option => option.Label,
            nameof(vm.SelectedDefaultTranslationLanguage), s => s.SelectedDefaultTranslationLanguage, (s, v) => s.SelectedDefaultTranslationLanguage = v,
            itemsProperty: nameof(vm.AvailableAiLanguages));
        var summarize = Bind.ChoiceRow<WinoAccountManagementPageViewModel, AiTranslateLanguageOption>(vm, Translator.Mobile_Intelligence_Summarize,
            s => s.AvailableAiLanguages, option => option.Label,
            nameof(vm.SelectedSummarizeLanguage), s => s.SelectedSummarizeLanguage, (s, v) => s.SelectedSummarizeLanguage = v,
            itemsProperty: nameof(vm.AvailableAiLanguages));
        var group = Group(Translator.Mobile_Intelligence_Languages, translate, summarize);
        group.AccessibilityIdentifier = "WinoIntelligenceLanguagesExpander";
        return group;
    }

    /// <summary>Privacy: the account-wide AI provider access switch with the accepted date, and the policy link.</summary>
    private UIView PrivacyGroup()
    {
        var vm = ViewModel;
        var busy = IntelligenceViews.Spinner();
        var consent = new WinoTextSwitch(Translator.WinoAccount_Allowed, Translator.WinoAccount_NotAllowed, Translator.Mobile_Intelligence_AIAccess);
        _consent = consent;
        var access = new WinoSettingsRow(Translator.Mobile_Intelligence_AIAccess) { Trailing = WinoLayout.HStack(8, busy, consent) };
        access.AccessibilityIdentifier = "WinoIntelligenceProviderAccessCard";
        Bind.Bind(vm, nameof(vm.ConsentAcceptedText), s => s.ConsentAcceptedText, text => access.Subtitle = string.IsNullOrWhiteSpace(text) ? null : text);
        Bind.Bind(vm, nameof(vm.IsConsentBusy), s => s.IsConsentBusy, on => { IntelligenceViews.SetSpinning(busy, on); consent.IsEnabled = !on; });
        Bind.Bind(vm, nameof(vm.IsConsentGranted), s => s.IsConsentGranted, granted => { if (!_applyingConsent) consent.IsOn = granted; });
        EventHandler toggled = async (_, _) => await ConsentToggledAsync();
        consent.Toggled += toggled;
        Bindings.Own(new ActionDisposable(() => consent.Toggled -= toggled));

        var policy = CommandRow(Translator.Mobile_Intelligence_PrivacyPolicy, vm.OpenConsentPolicyCommand);
        policy.AccessibilityIdentifier = "WinoIntelligencePolicyReviewButton";
        var group = Group(Translator.Mobile_Intelligence_Privacy, access, policy);
        group.Footer = Translator.Mobile_Intelligence_PrivacyFooter;
        return group;
    }

    private async Task ConsentToggledAsync()
    {
        var vm = ViewModel;
        if (_consent is not { } consent || _applyingConsent || vm.IsConsentBusy || consent.IsOn == vm.IsConsentGranted) return;
        _applyingConsent = true;
        try
        {
            if (consent.IsOn)
            {
                await IntelligenceConsentPolicySheet.PresentAsync(this, vm.ConsentPolicyUri, () => vm.SetIntelligenceConsentAsync(true));
            }
            else if (await dialogs.ShowConfirmationDialogAsync(Translator.WinoAccount_IntelligenceConsentDisableMessage,
                         Translator.WinoAccount_IntelligenceConsentDisableTitle, Translator.WinoAccount_DisableConsent))
            {
                await vm.SetIntelligenceConsentAsync(false);
            }
        }
        catch (Exception exception) { ReportError(exception); }
        finally
        {
            _applyingConsent = false;
            consent.IsOn = vm.IsConsentGranted;
        }
    }

    #endregion
}

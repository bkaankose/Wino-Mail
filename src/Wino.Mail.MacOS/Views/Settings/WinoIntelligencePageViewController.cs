using System.Windows.Input;
using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Ai;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Wino Intelligence home (Windows WinoIntelligencePage, shared WinoAccountManagementPageViewModel).
/// Not subscribed: one header card with the one primary action, then "Included" with the features the allowance covers.
/// Subscribed: the header card with the subscription and its one monthly allowance, "Features" and "Privacy".
/// </summary>
public sealed class WinoIntelligencePageViewController(WinoAccountManagementPageViewModel viewModel,
    IMailDialogService dialogs, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<WinoAccountManagementPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly NSStackView _content = WinoLayout.VStack(12);
    private readonly NSStackView _includedRows = WinoLayout.VStack(4);
    private NSView? _loading;
    private NSProgressIndicator? _loadingSpinner;
    private bool _revealed;
    private WinoTextSwitch? _consent;
    private bool _applyingConsent;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        Page.Spacing = 12;

        // First load: the page starts with default ViewModel state (signed out, no access). Showing it
        // would flash the offer before the cached account state lands, so a spinner covers it until then.
        _loading = Add(IntelligenceViews.LoadingState(out var loadingSpinner));
        _loadingSpinner = loadingSpinner;
        _content.Alignment = NSLayoutAttribute.Leading;
        _content.Hidden = true;
        Add(_content);

        var spinner = IntelligenceViews.Spinner();
        var updating = Row(spinner, WinoStyle.Label(Translator.WinoIntelligence_Updating, WinoStyle.Body, WinoStyle.PrimaryText));
        var showUpdating = IntelligenceViews.DelayedProgressRow(updating, spinner, () => !Bindings.IsDisposed);
        Bind.Bind(vm, nameof(vm.IsIntelligenceRefreshing), s => s.IsIntelligenceRefreshing, on =>
        {
            if (on) Reveal();
            showUpdating(on);
        });
        AddTo(_content, updating);
        AddTo(_content, CommandBar(WinoInfoBarSeverity.Informational, nameof(vm.PurchaseStatusMessage), s => s.PurchaseStatusMessage,
            vm.RefreshPurchasesText, vm.RefreshPurchasesCommand));
        var refreshError = CommandBar(WinoInfoBarSeverity.Warning, nameof(vm.IntelligenceRefreshError), s => s.IntelligenceRefreshError,
            Translator.Buttons_Retry, vm.RetryIntelligenceRefreshCommand);
        refreshError.IsClosable = true;
        AddTo(_content, refreshError);
        AddTo(_content, Bar(WinoInfoBarSeverity.Warning, nameof(vm.SubscriptionEndedText), s => s.SubscriptionEndedText));
        AddTo(_content, Bar(WinoInfoBarSeverity.Error, nameof(vm.ConsentErrorMessage), s => s.HasConsentError ? s.ConsentErrorMessage : null));
        AddTo(_content, Bar(WinoInfoBarSeverity.Warning, nameof(vm.ConsentDataDeletionStatus), s => s.IsConsentDeletionPending ? Translator.WinoAccount_IntelligenceConsentDeletionPending : null));
        AddTo(_content, Bar(WinoInfoBarSeverity.Error, nameof(vm.ConsentDataDeletionStatus), s => s.IsConsentDeletionFailed ? Translator.WinoAccount_IntelligenceConsentDeletionFailed : null));

        AddTo(_content, Bind.Visible(OfferPanel(), vm, nameof(vm.IsSubscribed), s => !s.IsSubscribed));
        AddTo(_content, Bind.Visible(SubscribedPanel(), vm, nameof(vm.IsSubscribed), s => s.IsSubscribed));

        Bind.Collection(vm.IncludedFeatures, RebuildIncluded);
        RebuildIncluded();
#if DEBUG
        WinoIntelligenceDebug.Current = vm;
#endif
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        try { await ViewModel.InitializeAsync(mode, parameter!); }
        finally { await Dispatcher.ExecuteOnUIThread(Reveal); }
    }

    private void Reveal()
    {
        if (_revealed || Bindings.IsDisposed) return;
        _revealed = true;
        _loadingSpinner?.StopAnimation(null);
        if (_loading is not null) _loading.Hidden = true;
        _content.Hidden = false;
    }

    private static T AddTo<T>(NSStackView stack, T view) where T : NSView
    {
        view.TranslatesAutoresizingMaskIntoConstraints = false;
        view.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        if (view is NSStackView inner) inner.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);
        stack.AddArrangedSubview(view);
        view.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor).Active = true;
        return view;
    }

    private static NSStackView Column(double spacing = 4)
    {
        var stack = WinoLayout.VStack(spacing);
        stack.Alignment = NSLayoutAttribute.Leading;
        return stack;
    }

    private WinoInfoBar Bar(WinoInfoBarSeverity severity, string property, Func<WinoAccountManagementPageViewModel, string?> message)
    {
        var bar = InfoBar(severity, null, null);
        Bind.Bind(ViewModel, property, message, text => { bar.Message = text; bar.Hidden = string.IsNullOrWhiteSpace(text); });
        return bar;
    }

    private WinoInfoBar CommandBar(WinoInfoBarSeverity severity, string property, Func<WinoAccountManagementPageViewModel, string?> message, string action, ICommand command)
    {
        var bar = Bar(severity, property, message);
        bar.ActionTitle = action;
        bar.ActionInvoked += (_, _) => { if (command.CanExecute(null)) command.Execute(null); };
        return bar;
    }

    /// <summary>Adds a section header 20 pt below the previous view.</summary>
    private static void AddSection(NSStackView panel, string title)
    {
        var previous = panel.ArrangedSubviews.LastOrDefault();
        AddTo(panel, WinoStyle.Label(title, WinoSettingsStyle.SectionTitle, WinoStyle.PrimaryText));
        if (previous is not null) panel.SetCustomSpacing(20, previous);
        panel.SetCustomSpacing(8, panel.ArrangedSubviews[^1]);
    }

    /// <summary>
    /// The header card both states share: brand tile, "Wino Intelligence" and one line beside it, the actions at the
    /// trailing edge, and the views below across the full width.
    /// </summary>
    private static NSView HeaderCard(NSTextField subtitle, NSView actions, params NSView[] below)
    {
        var tile = new WinoSurfaceView { Fill = WinoSettingsStyle.SubtleFill, Stroke = WinoSettingsStyle.CardStroke, CornerRadius = 10, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(tile, 44, 44);
        var brand = new BrandIconView(WinoIconGlyph.WinoIntelligence, 22);
        tile.AddSubview(brand);
        brand.CenterXAnchor.ConstraintEqualTo(tile.CenterXAnchor).Active = true;
        brand.CenterYAnchor.ConstraintEqualTo(tile.CenterYAnchor).Active = true;

        var title = WinoStyle.Label(Translator.WinoIntelligence_SettingsTitle, NSFont.SystemFontOfSize(15, NSFontWeight.Semibold), WinoStyle.PrimaryText);
        var titles = Column(2);
        titles.AddArrangedSubview(title);
        titles.AddArrangedSubview(subtitle);
        subtitle.WidthAnchor.ConstraintEqualTo(titles.WidthAnchor).Active = true;
        titles.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);
        titles.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        actions.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
        actions.SetContentCompressionResistancePriority(750, NSLayoutConstraintOrientation.Horizontal);

        var top = WinoLayout.HStack(16, tile, titles, actions);
        top.Alignment = NSLayoutAttribute.CenterY;

        var body = Column(12);
        AddTo(body, top);
        foreach (var view in below)
        {
            // Buttons keep their own width at the leading edge; text and rows span the card.
            if (view is NSButton) body.AddArrangedSubview(view);
            else AddTo(body, view);
        }

        var surface = new WinoSurfaceView { Fill = WinoSettingsStyle.CardFill, Stroke = WinoSettingsStyle.CardStroke, CornerRadius = 8 };
        WinoLayout.Fill(body, surface, 16, 20, 16, 20);
        return surface;
    }

    #region Offer

    private NSView OfferPanel()
    {
        var vm = ViewModel;
        var panel = Column(4);

        var signedOut = Row(
            Bind.Button(Translator.WinoIntelligence_GetButton, vm.GetWinoIntelligenceCommand, primary: true),
            Bind.Button(Translator.Buttons_CreateAccount, vm.RegisterCommand));
        Bind.Visible(signedOut, vm, nameof(vm.IsSignedIn), s => s.IsSignedOut);

        var subscribe = Bind.Button(vm.HeroSubscribeButtonText, vm.PurchaseAddOnCommand, () => vm.AiPackAddOn, primary: true);
        Bind.Bind(vm, nameof(vm.HeroSubscribeButtonText), s => s.HeroSubscribeButtonText, text => subscribe.Title = text);
        var signedInViews = new List<NSView>();
        if (vm.UsesAppStorePurchases)
            signedInViews.Add(Bind.Label(vm, nameof(vm.AppStoreAiPackPriceText), s => s.AppStoreAiPackPriceText, NSFont.SystemFontOfSize(11), WinoStyle.SecondaryText));
        signedInViews.Add(subscribe);
        var signedIn = Row(signedInViews.ToArray());
        signedIn.Alignment = NSLayoutAttribute.CenterY;
        Bind.Visible(signedIn, vm, nameof(vm.IsSignedIn), s => s.IsSignedIn);

        var error = WinoStyle.Label(null, WinoStyle.Caption, WinoStyle.Caution, 0);
        Bind.Bind(vm.AiPackAddOn, nameof(WinoAddOnItemViewModel.ErrorText), a => a.ShowErrorState ? a.ErrorText : null, text =>
        {
            error.StringValue = text ?? string.Empty;
            error.Hidden = string.IsNullOrWhiteSpace(text);
        });
        var terms = Bind.Label(vm, nameof(vm.IntelligenceHeroTermsText), s => s.IntelligenceHeroTermsText, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        // The shared terms describe Stripe checkout ("Price is shown at checkout"); App Store builds show the StoreKit
        // price beside the button and the subscription terms below instead.
        terms.Hidden = vm.UsesAppStorePurchases;
        var learnMore = IntelligenceSettingsViews.UrlLink(Translator.Buttons_LearnMore, IntelligenceSettingsViews.LearnMoreUrl);

        var below = new List<NSView> { error, terms, learnMore };
        if (vm.UsesAppStorePurchases)
        {
            // Guideline 3.1.2: the length, renewal and the Terms of Use and Privacy Policy links sit next to the purchase.
            below.Add(AppStoreSubscriptionTerms.Create());
        }

        var subtitle = WinoStyle.Label(Translator.WinoIntelligence_Offer_Description, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        AddTo(panel, HeaderCard(subtitle, Row(signedOut, signedIn), below.ToArray()));

        AddSection(panel, Translator.WinoIntelligence_Included_Header);
        _includedRows.Alignment = NSLayoutAttribute.Leading;
        AddTo(panel, _includedRows);
        return panel;
    }

    /// <summary>The features the allowance covers, as plain rows: nothing to open before subscribing.</summary>
    private void RebuildIncluded()
    {
        IntelligenceSettingsViews.Clear(_includedRows);
        foreach (var perk in ViewModel.IncludedFeatures.ToList())
            AddTo(_includedRows, Card(perk.Title, perk.Description, perk.Icon));
    }

    #endregion

    #region Subscribed

    private NSView SubscribedPanel()
    {
        var vm = ViewModel;
        var panel = Column(4);
        AddTo(panel, SubscriptionHeader());

        AddSection(panel, Translator.WinoIntelligence_Features_Header);
        var assistant = CommandCard(Translator.WinoIntelligence_Voice_Title, vm.AssistantHomeDescription, WinoIconGlyph.Microphone, vm.OpenVoiceControlCommand);
        Bind.Bind(vm, nameof(vm.AssistantHomeDescription), s => s.AssistantHomeDescription, text => assistant.Description = text);
        AddTo(panel, Bind.Visible(assistant, vm, nameof(vm.ShowVoiceCommandsCard), s => s.ShowVoiceCommandsCard));
        AddTo(panel, CommandCard(Translator.WinoIntelligence_Feature_Labels_Title, Translator.WinoIntelligence_Feature_Labels_Description, WinoIconGlyph.Tag, vm.OpenMailClassificationCommand));
        var memory = CommandCard(Translator.VoiceBrain_Title, vm.MemoryDescription, WinoIconGlyph.Lightbulb, vm.OpenVoiceBrainCommand);
        Bind.Bind(vm, nameof(vm.MemoryDescription), s => s.MemoryDescription, text => memory.Description = text);
        AddTo(panel, Bind.Visible(memory, vm, nameof(vm.ShowVoiceCommandsCard), s => s.ShowVoiceCommandsCard));
        AddTo(panel, LanguagesExpander());

        AddSection(panel, Translator.WinoIntelligence_Privacy_Header);
        AddTo(panel, ProviderAccessCard());
        return panel;
    }

    /// <summary>"Wino Intelligence", the subscription line, Manage subscription and Refresh; below, the one monthly allowance.</summary>
    private NSView SubscriptionHeader()
    {
        var vm = ViewModel;
        var subtitle = Bind.Label(vm, nameof(vm.SubscriptionRenewalLine), s => s.SubscriptionRenewalLine, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);

        var manage = Bind.Button(Translator.WinoIntelligence_ManageSubscription, vm.ManageSubscriptionCommand);
        Bind.Visible(manage, vm, nameof(vm.CanManageSubscription), s => s.CanManageSubscription);
        var refresh = Bind.Button(string.Empty, vm.RefreshPurchasesCommand, icon: WinoIconGlyph.Sync);
        refresh.ToolTip = Translator.Buttons_Refresh;
        WinoAccessibility.Label(refresh, Translator.Buttons_Refresh);
        var actions = Row(manage, refresh);
        actions.Alignment = NSLayoutAttribute.CenterY;

        return HeaderCard(subtitle, actions, Allowance());
    }

    /// <summary>"Monthly allowance" and "38% used", one bar over the full width, and the reset or paused line.</summary>
    private NSView Allowance()
    {
        var vm = ViewModel;
        var title = WinoStyle.Label(Translator.WinoIntelligence_Allowance_Title, WinoStyle.Body, WinoStyle.PrimaryText);
        var used = Bind.Label(vm, nameof(vm.AllowanceRightText), s => s.AllowanceRightText, WinoStyle.Body, WinoStyle.SecondaryText);
        used.Alignment = NSTextAlignment.Right;
        used.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
        title.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        var line = WinoLayout.HStack(12, title, used);

        var bar = new WinoBarView(-1, 6);
        WinoAccessibility.Label(bar, Translator.WinoIntelligence_Allowance_Title);
        Bind.Bind(vm, nameof(vm.IntelligenceUsagePercentage), s => s.IntelligenceUsagePercentage, value => bar.Value = value);
        Bind.Bind(vm, nameof(vm.AllowanceState), s => s.AllowanceState, state =>
        {
            bar.ShowError = state == IntelligenceAllowanceState.UsedUp;
            bar.Tint = state == IntelligenceAllowanceState.AlmostUsed ? WinoStyle.Caution : null;
        });
        Bind.Bind(vm, nameof(vm.AllowanceRightText), s => s.AllowanceRightText, text => WinoAccessibility.Help(bar, text));

        var detail = Bind.Label(vm, nameof(vm.AllowanceDetailText), s => s.AllowanceDetailText, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        Bind.Bind(vm, nameof(vm.AllowanceDetailText), s => s.AllowanceDetailText, text => detail.Hidden = string.IsNullOrWhiteSpace(text));

        var allowance = Column(6);
        AddTo(allowance, line);
        AddTo(allowance, bar);
        AddTo(allowance, detail);
        allowance.SetCustomSpacing(8, bar);
        return Bind.Visible(allowance, vm, nameof(vm.HasAllowance), s => s.HasAllowance);
    }

    /// <summary>AI provider access: the account-wide consent switch; the policy link only while consent is missing or outdated.</summary>
    private NSView ProviderAccessCard()
    {
        var vm = ViewModel;
        var busy = IntelligenceViews.Spinner();
        _consent = new WinoTextSwitch(Translator.WinoAccount_Allowed, Translator.WinoAccount_NotAllowed, Translator.WinoIntelligence_Privacy_Title);
        Bind.Bind(vm, nameof(vm.IsConsentBusy), s => s.IsConsentBusy, on => { IntelligenceViews.SetSpinning(busy, on); _consent.IsEnabled = !on; });
        Bind.Bind(vm, nameof(vm.IsConsentGranted), s => s.IsConsentGranted, granted => { if (!_applyingConsent) _consent.IsOn = granted; });
        _consent.Toggled += async (_, _) => await ConsentToggledAsync();

        var policy = IntelligenceSettingsViews.Link(Bind.Button(Translator.WinoIntelligence_Policy_ReviewLink, vm.OpenConsentPolicyCommand),
            Translator.WinoIntelligence_Policy_ReviewLink);
        Bind.Visible(policy, vm, nameof(vm.IsConsentReviewNeeded), s => s.IsConsentReviewNeeded);
        return Card(Translator.WinoIntelligence_Privacy_Title, Translator.WinoIntelligence_ProviderAccess_Summary, WinoIconGlyph.Shield, Row(policy, busy, _consent));
    }

    private async Task ConsentToggledAsync()
    {
        var vm = ViewModel;
        if (_consent is null || _applyingConsent || vm.IsConsentBusy || _consent.IsOn == vm.IsConsentGranted) return;
        _applyingConsent = true;
        try
        {
            if (_consent.IsOn)
            {
                if (View.Window is { } window)
                    await IntelligenceConsentPolicySheet.PresentAsync(window, vm.ConsentPolicyUri, () => vm.SetIntelligenceConsentAsync(true));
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
            _consent.IsOn = vm.IsConsentGranted;
        }
    }

    private NSView LanguagesExpander()
    {
        var vm = ViewModel;
        var translate = Bind.PopUp<WinoAccountManagementPageViewModel, AiTranslateLanguageOption>(vm, s => s.AvailableAiLanguages, o => o.Label,
            nameof(vm.SelectedDefaultTranslationLanguage), s => s.SelectedDefaultTranslationLanguage, (s, v) => s.SelectedDefaultTranslationLanguage = v);
        var summarize = Bind.PopUp<WinoAccountManagementPageViewModel, AiTranslateLanguageOption>(vm, s => s.AvailableAiLanguages, o => o.Label,
            nameof(vm.SelectedSummarizeLanguage), s => s.SelectedSummarizeLanguage, (s, v) => s.SelectedSummarizeLanguage = v);
        return Expander(Translator.WinoIntelligence_Languages_Title, Translator.WinoIntelligence_Feature_Writing_Description, WinoIconGlyph.Translate, null,
            Card(Translator.SettingsAppPreferences_AiDefaultTranslationLanguage_Title, Translator.SettingsAppPreferences_AiDefaultTranslationLanguage_Description, WinoIconGlyph.None, translate),
            Card(Translator.SettingsAppPreferences_AiSummarizeLanguage_Title, Translator.SettingsAppPreferences_AiSummarizeLanguage_Description, WinoIconGlyph.None, summarize));
    }

    #endregion
}

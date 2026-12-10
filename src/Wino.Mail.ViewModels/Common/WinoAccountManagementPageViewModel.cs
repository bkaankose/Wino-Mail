#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Ai;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Organizations;
using Wino.Core.Domain.Models.Settings;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Api.Contracts.Billing;
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Contracts.Intelligence;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.ViewModels.Common;

public partial class WinoAccountManagementPageViewModel : CoreBaseViewModel,
    IRecipient<WinoAccountProfileUpdatedMessage>,
    IRecipient<WinoAccountProfileDeletedMessage>,
    IRecipient<WinoIntelligenceAccessChanged>,
    IRecipient<WinoIntelligenceEntitlementChanged>,
    IRecipient<OrganizationStateChangedMessage>,
    IRecipient<ProEntitlementChanged>
{
    private readonly IWinoAccountProfileService _profileService;
    private readonly IOrganizationPolicyProvider? _organizationPolicy;
    private readonly IWinoOrganizationService? _organizationService;

    /// <summary>A Wino Business organization turned Wino Intelligence off for this user; purchase actions are hidden.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPurchaseAiPack), nameof(ShowAiPackPurchase), nameof(ShowAiPackRenew))]
    public partial bool IsAiDisabledByOrganization { get; set; }

    /// <summary>Buying Wino Intelligence makes no sense while the organization keeps it turned off.</summary>
    public bool CanPurchaseAiPack => !IsAiDisabledByOrganization && !IsBusinessIdentity;

    public bool ShowAiPackPurchase => IsAiPackNotActive && !IsAiDisabledByOrganization && !IsBusinessIdentity;

    public bool ShowAiPackRenew => IsAiPackEnded && !IsAiDisabledByOrganization && !IsBusinessIdentity;

    /// <summary>
    /// The Wino Account is a work email identity. The API refuses it every personal purchase and redeem, so the page offers
    /// none; its plan comes from the organization.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPurchaseAiPack), nameof(ShowAiPackPurchase), nameof(ShowAiPackRenew), nameof(ShowsPurchaseOffers), nameof(ShowsStoreRedeemOffer), nameof(ShowsChangePassword), nameof(ShowsWorkEmailSwitch))]
    [NotifyCanExecuteChangedFor(nameof(PurchaseAddOnCommand), nameof(RedeemStorePurchaseCommand))]
    public partial bool IsBusinessIdentity { get; set; }

    partial void OnIsBusinessIdentityChanged(bool value) => ApplyPlanTexts();

    public bool ShowsPurchaseOffers => !IsBusinessIdentity;

    /// <summary>A work email identity signs in with a code and has no password.</summary>
    public bool ShowsChangePassword => !IsBusinessIdentity;

    /// <summary>A personal Wino Account can switch to a work email; the dialog asks before it replaces the signed-in account.</summary>
    public bool ShowsWorkEmailSwitch => IsSignedIn && !IsBusinessIdentity;

    public bool ShowsStoreRedeemOffer => ShowStoreRedeemCard && !IsBusinessIdentity;

    [ObservableProperty]
    public partial string OrganizationAiNoticeText { get; set; } = string.Empty;

    private void SyncOrganizationAiNotice()
    {
        var organization = _organizationPolicy?.Current;
        IsBusinessIdentity = organization?.IsBusinessIdentity == true;
        IsAiDisabledByOrganization = organization?.IsAiDisabled == true;
        OrganizationAiNoticeText = !IsAiDisabledByOrganization
            ? string.Empty
            : string.Format(organization?.IsAiDisabledByGroup == true ? Translator.Business_AiDisabledForGroupInfo
                    : Translator.Business_AiDisabledInfo,
                organization?.OrganizationName);
    }
    private readonly IMailDialogService _dialogService;
    private readonly IWinoBillingService _billingService;
    private readonly IPlatformCapabilities _platformCapabilities;
    private readonly IExternalLauncher _externalLauncher;
    private readonly IWinoAccountApiClient _apiClient;
    private readonly IAccountService _accountService;
    private readonly IMailIntelligenceCoordinator _semanticIndexCoordinator;
    private readonly IPreferencesService _preferencesService;
    private bool _isAiLanguageInitialized;
    private readonly IWinoAccountIntelligenceSnapshotService? _snapshotService;
    private readonly WinoAddOnItemViewModel _aiPackAddOn;
    private readonly WinoAddOnItemViewModel _plusAddOn;
    private readonly WinoAddOnItemViewModel _proAddOn;
    private readonly WinoAddOnItemViewModel _proUpgradeAddOn;
    private WinoPlanSnapshot _plan = WinoPlanSnapshot.Free;
    private int _mailAccountCount;
    private readonly System.Threading.SemaphoreSlim _loadLock = new(1, 1);
    private readonly IWinoPurchaseReconciliationService? _purchaseReconciliation;
    private readonly IWinoAccountSessionService? _sessions;
    private readonly IWinoLogger? _logger;
    private readonly IMicrosoftStoreService? _storeService;
    private readonly IWinoStorePurchaseRedeemService? _storeRedeemService;
    private readonly IWinoAppStorePurchaseService? _appStorePurchases;
    private WinoStoreRedeemCandidate? _storeRedeemCandidate;
    private string _intelligencePolicyVersion = string.Empty;
    private WinoIntelligenceEntitlementState _entitlementState = WinoIntelligenceEntitlementState.SignedOut;
    private WinoIntelligenceSource _entitlementSource;
    private AiUsageStatusDto? _usage;
    private AiPackBillingStatusDto? _aiPackBilling;
    private DateTimeOffset? _usageResetsAtUtc;
    public string IntelligencePolicyVersion => _intelligencePolicyVersion;
    public string IntelligencePolicyVersionText => string.Format(Translator.MacOSMail_ConsentPolicyVersion, _intelligencePolicyVersion);

    public ObservableCollection<WinoAddOnItemViewModel> AddOns { get; } = [];
    public ObservableCollection<WinoIntelligenceMailboxItemViewModel> IntelligenceMailboxes { get; } = [];

    /// <summary>
    /// Every quota bucket the server reports, in a fixed order. Counts, because a
    /// percentage of a budget the user was never shown is not something they can act on.
    /// </summary>
    public ObservableCollection<IntelligenceUsageItem> IntelligenceUsageItems { get; } = [];

    /// <summary>
    /// The signed-out offer grid. Fixed content, seeded once in the constructor.
    /// </summary>
    public ObservableCollection<WinoAccountBenefitItemViewModel> Benefits { get; } = [];

    /// <summary>The features of the subscription, with live usage in place of the allowance once the API reports it.</summary>
    public ObservableCollection<IntelligencePerk> OfferPerks { get; } = [];

    /// <summary>The Wino Intelligence row on the Wino Account page: active or not and the renewal date, never usage.</summary>
    [ObservableProperty]
    public partial string AiPackStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAiPackRenew))]
    public partial bool IsAiPackEnded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAiPackPurchase))]
    public partial bool IsAiPackNotActive { get; set; }

    [ObservableProperty]
    public partial string SubscriptionEndedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubscriptionRenewalLine { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWithinLimits))]
    public partial bool IsLimitReached { get; set; }

    public bool IsWithinLimits => !IsLimitReached;

    [ObservableProperty]
    public partial bool HasExhaustedBuckets { get; set; }

    [ObservableProperty]
    public partial string ExhaustedBucketsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MailClassificationSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VoiceUsageText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AssistantHomeDescription { get; set; } = Translator.WinoIntelligence_Home_AssistantDescription;

    [ObservableProperty]
    public partial string ConsentAcceptedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IntelligenceHeroTermsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HeroSubscribeButtonText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IntelligenceCtaTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IntelligenceCtaButtonText { get; set; } = string.Empty;

    /// <summary>The subscription is billed through Stripe, so the Customer Portal can manage it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ManageSubscriptionCommand))]
    public partial bool CanManageSubscription { get; set; }

    /// <summary>The organization's seat replaces a personal AI Pack the user still pays for; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnusedPersonalPack))]
    public partial string UnusedPersonalPackText { get; set; } = string.Empty;

    public bool HasUnusedPersonalPack => !string.IsNullOrEmpty(UnusedPersonalPackText);

    /// <summary>Where that personal pack is managed: the App Store or the Wino Account billing page.</summary>
    [ObservableProperty]
    public partial string UnusedPersonalPackHint { get; set; } = string.Empty;

    /// <summary>
    /// The billing status reports the organization seat, so the pack's store comes from the organization state.
    /// The Stripe portal can't manage an App Store pack, and App Store platforms keep their rule of managing subscriptions there.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ManagePersonalSubscriptionCommand))]
    public partial bool CanManagePersonalSubscription { get; set; }

    public bool IsVoiceControlAvailable => _platformCapabilities.VoiceControl;

    public bool HasNoIntelligenceAccess => !HasIntelligenceAccess;

    public bool ShowVoiceCommandsCard => HasIntelligenceAccess && IsVoiceControlAvailable;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshPurchasesCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteIntelligenceCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut), nameof(ShowsWorkEmailSwitch))]
    public partial bool IsSignedIn { get; set; }

    [ObservableProperty]
    public partial string AccountEmail { get; set; } = string.Empty;

    partial void OnAccountEmailChanged(string value) => ApplyCtaTexts();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PurchaseAddOnCommand))]
    public partial bool IsCheckoutInProgress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IntelligenceStatusShortText))]
    [NotifyPropertyChangedFor(nameof(HasNoIntelligenceAccess))]
    [NotifyPropertyChangedFor(nameof(ShowVoiceCommandsCard))]
    public partial bool HasIntelligenceAccess { get; set; }

    [ObservableProperty]
    public partial bool IsIntelligenceUsageAvailable { get; set; }

    [ObservableProperty]
    public partial double IntelligenceUsagePercentage { get; set; }

    [ObservableProperty]
    public partial string IntelligenceUsageSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IntelligenceResetText { get; set; } = string.Empty;

    /// <summary>
    /// How many of the mail accounts on this device take part in the briefing. Intelligence
    /// results are device-local, so this is the only mailbox fact the account page reports.
    /// </summary>
    [ObservableProperty]
    public partial string IntelligenceMailboxesSummary { get; set; } = string.Empty;

    /// <summary>
    /// The monthly allowance of the headline bucket, as "1,500 messages". Empty without usage data.
    /// </summary>
    [ObservableProperty]
    public partial string IntelligenceIncludedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IntelligenceConsentStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsConsentBusy { get; set; }

    [ObservableProperty]
    public partial bool IsConsentGranted { get; set; }

    [ObservableProperty]
    public partial Uri? ConsentPolicyUri { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConsentDeletionPending))]
    [NotifyPropertyChangedFor(nameof(IsConsentDeletionFailed))]
    public partial string ConsentDataDeletionStatus { get; set; } = IntelligenceDeletionStatuses.NotRequired;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConsentError))]
    public partial string ConsentErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIntelligenceDataError))]
    public partial string IntelligenceDataError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsIntelligenceRefreshing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIntelligenceRefreshError))]
    public partial string IntelligenceRefreshError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPurchaseStatus))]
    public partial string PurchaseStatusMessage { get; set; } = string.Empty;

    public bool HasPurchaseStatus => !string.IsNullOrWhiteSpace(PurchaseStatusMessage);

    [ObservableProperty]
    public partial string IntelligenceLastUpdatedText { get; set; } = string.Empty;

    /// <summary>
    /// Billing window for the AI pack, from the subscription's current period.
    /// </summary>
    [ObservableProperty]
    public partial string AiPackBillingPeriodText { get; set; } = string.Empty;

    /// <summary>
    /// Reads "Renews {date}" normally, but "Cancels {date}" once the subscription is
    /// set to lapse at the end of the period.
    /// </summary>
    [ObservableProperty]
    public partial string AiPackRenewalOrCancellationText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AiPackSubtitleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UnlimitedAccountsSubtitleText { get; set; } = string.Empty;

    /// <summary>The App Store price line for Wino Intelligence; empty outside App Store builds or until StoreKit answers.</summary>
    [ObservableProperty]
    public partial string AppStoreAiPackPriceText { get; set; } = string.Empty;

    /// <summary>The App Store price line for Wino Plus; empty outside App Store builds or until StoreKit answers.</summary>
    [ObservableProperty]
    public partial string AppStoreUnlimitedAccountsPriceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AppStoreProPriceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AppStoreProUpgradePriceText { get; set; } = string.Empty;

    /// <summary>The plan line at the top of "Plan and add-ons": "Free · 2 of 3 mail accounts", "Wino Plus", "Wino Pro", or the seat that includes it.</summary>
    [ObservableProperty]
    public partial string PlanText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial WinoPlan CurrentPlan { get; set; }

    [ObservableProperty]
    public partial string PlusSubtitleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProSubtitleText { get; set; } = string.Empty;

    /// <summary>A Team or Business seat provides the plan; the page offers no purchases for it.</summary>
    [ObservableProperty]
    public partial bool IsPlanFromOrganization { get; set; }

    /// <summary>The user owns Plus without Pro: the Pro card sells the upgrade instead of Pro.</summary>
    [ObservableProperty]
    public partial bool CanUpgradeToPro { get; set; }

    [ObservableProperty]
    public partial bool ShowPlusPurchase { get; set; }

    [ObservableProperty]
    public partial bool ShowProPurchase { get; set; }

    [ObservableProperty]
    public partial bool ShowProUpgrade { get; set; }

    [ObservableProperty]
    public partial bool ShowPlusOwned { get; set; }

    [ObservableProperty]
    public partial bool ShowProOwned { get; set; }

    /// <summary>What the redeem card found: "You bought Wino Pro from the Microsoft Store on this device…".</summary>
    [ObservableProperty]
    public partial string StoreRedeemDescriptionText { get; set; } = Translator.WinoAccount_StoreRedeem_Description;

    /// <summary>
    /// Shown when this device has a Microsoft Store Unlimited Accounts purchase that the signed-in
    /// Wino Account can redeem. Redeeming is always the user's choice.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RedeemStorePurchaseCommand))]
    [NotifyPropertyChangedFor(nameof(ShowsStoreRedeemOffer))]
    public partial bool ShowStoreRedeemCard { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RedeemStorePurchaseCommand))]
    public partial bool IsStoreRedeemInProgress { get; set; }

    [ObservableProperty]
    public partial string AccountUsageText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double AccountUsagePercentage { get; set; }

    public WinoAddOnItemViewModel AiPackAddOn => _aiPackAddOn;

    /// <summary>The Wino Plus card; heads that still show an Unlimited Accounts card sell Plus through it.</summary>
    public WinoAddOnItemViewModel UnlimitedAccountsAddOn => _plusAddOn;

    public WinoAddOnItemViewModel PlusAddOn => _plusAddOn;

    public WinoAddOnItemViewModel ProAddOn => _proAddOn;

    public WinoAddOnItemViewModel ProUpgradeAddOn => _proUpgradeAddOn;

    /// <summary>
    /// The offer whose detail panel is shown under the grid. Never null once the
    /// constructor has run.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeviceTransferBenefitSelected))]
    [NotifyPropertyChangedFor(nameof(IsEntitlementsBenefitSelected))]
    [NotifyPropertyChangedFor(nameof(IsIntelligenceBenefitSelected))]
    [NotifyPropertyChangedFor(nameof(IsUnlimitedAccountsBenefitSelected))]
    public partial WinoAccountBenefitItemViewModel? SelectedBenefit { get; set; }

    /// <summary>
    /// The detail panel binds straight through this property, so it must never
    /// stay null: a null offer leaves the detail panel showing a previously
    /// selected offer and pushes an unset value into the compiled binding
    /// update. Fall back to the first offer instead.
    /// </summary>
    partial void OnSelectedBenefitChanged(WinoAccountBenefitItemViewModel? value)
    {
        if (value is null && Benefits.Count > 0)
        {
            SelectedBenefit = Benefits[0];
        }
    }

    /// <summary>
    /// Each illustration in the detail panel is its own piece of XAML, so the panel loads
    /// exactly one of these four at a time rather than switching a template.
    /// </summary>
    public bool IsDeviceTransferBenefitSelected => SelectedBenefit?.Type == WinoAccountBenefitType.DeviceTransfer;

    public bool IsEntitlementsBenefitSelected => SelectedBenefit?.Type == WinoAccountBenefitType.Entitlements;

    public bool IsIntelligenceBenefitSelected => SelectedBenefit?.Type == WinoAccountBenefitType.Intelligence;

    public bool IsUnlimitedAccountsBenefitSelected => SelectedBenefit?.Type == WinoAccountBenefitType.UnlimitedAccounts;

    /// <summary>
    /// Compact intelligence state for the account header, next to the mail account count.
    /// </summary>
    public string IntelligenceStatusShortText => HasIntelligenceAccess
        ? Translator.WinoAccount_Management_ActiveShort
        : Translator.WinoAccount_Management_NotActiveShort;

    public bool HasIntelligenceDataError => !string.IsNullOrWhiteSpace(IntelligenceDataError);
    public bool HasIntelligenceRefreshError => !string.IsNullOrWhiteSpace(IntelligenceRefreshError);

    public bool HasConsentError => !string.IsNullOrWhiteSpace(ConsentErrorMessage);

    public bool IsConsentDeletionPending => ConsentDataDeletionStatus == IntelligenceDeletionStatuses.Pending;

    public bool IsConsentDeletionFailed => ConsentDataDeletionStatus == IntelligenceDeletionStatuses.Failed;

    public bool IsSignedOut => !IsSignedIn;

    public WinoAccountManagementPageViewModel(IMessenger messenger, IWinoAccountProfileService profileService,
                                               IMailDialogService dialogService,
                                               IWinoBillingService billingService,
                                               IWinoAccountApiClient apiClient,
                                               IAccountService accountService,
                                               IMailIntelligenceCoordinator semanticIndexCoordinator,
                                               IPreferencesService preferencesService,
                                               IPlatformCapabilities platformCapabilities,
                                               IExternalLauncher externalLauncher,
                                               IWinoAccountIntelligenceSnapshotService? snapshotService = null,
                                               IWinoPurchaseReconciliationService? purchaseReconciliation = null,
                                               IWinoAccountSessionService? sessions = null,
                                               IWinoLogger? logger = null,
                                               IMicrosoftStoreService? storeService = null,
                                               IWinoStorePurchaseRedeemService? storeRedeemService = null,
                                               IWinoAppStorePurchaseService? appStorePurchases = null,
                                               IOrganizationPolicyProvider? organizationPolicy = null,
                                               IWinoOrganizationService? organizationService = null) : base(messenger)
    {
        _organizationPolicy = organizationPolicy;
        _organizationService = organizationService;
        _profileService = profileService;
        _dialogService = dialogService;
        _billingService = billingService;
        _apiClient = apiClient;
        _accountService = accountService;
        _semanticIndexCoordinator = semanticIndexCoordinator;
        _preferencesService = preferencesService;
        _platformCapabilities = platformCapabilities;
        _externalLauncher = externalLauncher;
        _snapshotService = snapshotService;
        _purchaseReconciliation = purchaseReconciliation;
        _sessions = sessions;
        _logger = logger;
        _storeService = storeService;
        _storeRedeemService = storeRedeemService;
        _appStorePurchases = appStorePurchases;

        _aiPackAddOn = CreateAddOnItem(WinoAddOnProductType.AI_PACK);
        _plusAddOn = CreateAddOnItem(WinoAddOnProductType.PLUS);
        _proAddOn = CreateAddOnItem(WinoAddOnProductType.PRO);
        _proUpgradeAddOn = CreateAddOnItem(WinoAddOnProductType.PLUS_UPGRADE);
        AddOns.Add(_aiPackAddOn);
        AddOns.Add(_plusAddOn);
        AddOns.Add(_proAddOn);

        SeedBenefits();

        ApplySubtitleTexts();
        ApplyAccountUsage(mailAccountCount: 0, hasUnlimitedAccounts: false);
        InitializeAiLanguageOptions();
    }

    /// <summary>
    /// Builds the four signed-out offers. Every call to action starts with sign-in, except Unlimited Accounts on
    /// App Store builds: the App Store sells it without a Wino Account, and it can be redeemed onto one later.
    /// </summary>
    private void SeedBenefits()
    {
        Benefits.Add(new WinoAccountBenefitItemViewModel(
            WinoAccountBenefitType.DeviceTransfer,
            Translator.WinoAccount_Management_Benefit_Transfer_Title_Device,
            Translator.WinoAccount_Management_Benefit_Transfer_Caption,
            Translator.WinoAccount_Management_FreeBadge,
            isFreeBadge: true,
            Translator.WinoAccount_Management_Benefit_Transfer_Lede_Device,
            (string[])
            [
                Translator.WinoAccount_Management_Benefit_Transfer_Point1,
                Translator.WinoAccount_Management_Benefit_Transfer_Point2,
                Translator.WinoAccount_Management_Benefit_Transfer_Point3,
                Translator.WinoAccount_Management_Benefit_Transfer_Point4
            ],
            Translator.WinoAccount_Management_Benefit_Transfer_Cta,
            WinoIconGlyph.BenefitDeviceTransfer)
        { CtaCommand = SignInCommand });

        Benefits.Add(new WinoAccountBenefitItemViewModel(
            WinoAccountBenefitType.Entitlements,
            Translator.WinoAccount_Management_Benefit_Entitlements_Title,
            Translator.WinoAccount_Management_Benefit_Entitlements_Caption_Device,
            Translator.WinoAccount_Management_FreeBadge,
            isFreeBadge: true,
            Translator.WinoAccount_Management_Benefit_Entitlements_Lede_Device,
            (string[])
            [
                Translator.WinoAccount_Management_Benefit_Entitlements_Point1_Device,
                Translator.WinoAccount_Management_Benefit_Entitlements_ReinstallPoint,
                Translator.WinoAccount_Management_Benefit_Entitlements_Point3,
                Translator.WinoAccount_Management_Benefit_Entitlements_Point4
            ],
            Translator.WinoAccount_Management_Benefit_Entitlements_Cta,
            WinoIconGlyph.BenefitEntitlements)
        { CtaCommand = SignInCommand });

        Benefits.Add(new WinoAccountBenefitItemViewModel(
            WinoAccountBenefitType.Intelligence,
            Translator.WinoAccount_Management_Benefit_Intelligence_Title,
            Translator.WinoAccount_Management_Benefit_Intelligence_Caption,
            Translator.WinoAccount_Management_AddOnBadge,
            isFreeBadge: false,
            Translator.WinoAccount_Management_Benefit_Intelligence_Lede,
            // The briefing leads because it is the feature; the on-demand actions follow it.
            (string[])
            [
                Translator.WinoAccount_Management_Benefit_Intelligence_PointBriefing,
                Translator.WinoAccount_Management_Benefit_Intelligence_Point3,
                Translator.WinoAccount_Management_Benefit_Intelligence_Point1,
                Translator.WinoAccount_Management_Benefit_Intelligence_Point2,
                Translator.WinoAccount_Management_Benefit_Intelligence_Point4,
                Translator.WinoAccount_Management_Benefit_Intelligence_Point5
            ],
            Translator.WinoAccount_Management_Benefit_Intelligence_Cta,
            WinoIconGlyph.WinoIntelligence)
        { CtaCommand = SignInCommand });

        Benefits.Add(new WinoAccountBenefitItemViewModel(
            WinoAccountBenefitType.UnlimitedAccounts,
            Translator.WinoAccount_Management_Benefit_Unlimited_Title,
            Translator.WinoAccount_Management_Benefit_Unlimited_Caption,
            Translator.WinoAccount_Management_AddOnBadge,
            isFreeBadge: false,
            string.Format(Translator.WinoAccount_Management_Benefit_Unlimited_Lede_Device, Constants.FreeAccountLimit),
            (string[])
            [
                Translator.WinoAccount_Management_Benefit_Unlimited_Point1,
                Translator.WinoAccount_Management_Benefit_Unlimited_Point2,
                Translator.WinoAccount_Management_Benefit_Unlimited_Point3,
                Translator.WinoAccount_Management_Benefit_Unlimited_Point4,
            Translator.WinoAccount_Management_Benefit_Unlimited_Point5
            ],
            Translator.WinoAccount_Management_Benefit_Unlimited_Cta,
            WinoIconGlyph.BenefitUnlimitedAccounts)
        { CtaCommand = IsAppStoreAvailable ? PurchasePlusFromOfferCommand : SignInCommand });

        SelectedBenefit = Benefits[0];
    }

    /// <summary>
    /// Target languages for the AI actions Wino Intelligence performs on a message.
    /// </summary>
    public List<AiTranslateLanguageOption> AvailableAiLanguages { get; } = [];

    [ObservableProperty]
    public partial AiTranslateLanguageOption? SelectedDefaultTranslationLanguage { get; set; }

    [ObservableProperty]
    public partial AiTranslateLanguageOption? SelectedSummarizeLanguage { get; set; }

    private void InitializeAiLanguageOptions()
    {
        var translateLanguageOptions = AiActionCatalog.GetTranslateLanguageOptions();

        if (translateLanguageOptions is not null)
        {
            AvailableAiLanguages.AddRange(translateLanguageOptions);
        }

        SelectedDefaultTranslationLanguage = FindAiLanguageOption(_preferencesService.AiDefaultTranslationLanguageCode);
        SelectedSummarizeLanguage = FindAiLanguageOption(_preferencesService.AiSummarizeLanguageCode);

        _isAiLanguageInitialized = true;
    }

    private AiTranslateLanguageOption? FindAiLanguageOption(string languageCode)
    {
        var option = string.IsNullOrWhiteSpace(languageCode)
            ? null
            : AvailableAiLanguages.Find(candidate => candidate.Code == languageCode);

        return option
               ?? AvailableAiLanguages.Find(candidate => candidate.Code == "en-US")
               ?? AvailableAiLanguages.FirstOrDefault();
    }

    partial void OnSelectedDefaultTranslationLanguageChanged(AiTranslateLanguageOption? value)
    {
        if (!_isAiLanguageInitialized || value is null)
            return;

        _preferencesService.AiDefaultTranslationLanguageCode = value.Code;
    }

    partial void OnSelectedSummarizeLanguageChanged(AiTranslateLanguageOption? value)
    {
        if (!_isAiLanguageInitialized || value is null)
            return;

        _preferencesService.AiSummarizeLanguageCode = value.Code;
    }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeAsync(mode, parameters);

    public async Task InitializeAsync(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        SyncOrganizationAiNotice();
        var forceProfileRefresh = parameters is WinoAccountManagementActivationReason.CheckoutCompleted;
        await LoadAsync(forceProfileRefresh: true, checkoutCompleted: forceProfileRefresh);
    }

    [RelayCommand]
    private async Task RegisterAsync()
    {
        var account = await _dialogService.ShowWinoAccountRegistrationDialogAsync();
        if (account == null)
        {
            return;
        }

        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info,
                                      string.Format(Translator.WinoAccount_RegisterSuccessMessage, account.Email),
                                      InfoBarMessageType.Success);
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        var account = await _dialogService.ShowWinoAccountLoginDialogAsync();
        if (account == null)
        {
            return;
        }

        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info,
                                      string.Format(Translator.WinoAccount_LoginSuccessMessage, account.Email),
                                      InfoBarMessageType.Success);
    }

    [RelayCommand]
    private async Task SignInWithWorkEmailAsync()
    {
        var account = await _dialogService.ShowBusinessSignInDialogAsync();
        if (account == null)
        {
            return;
        }

        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info,
                                      string.Format(Translator.WinoAccount_LoginSuccessMessage, account.Email),
                                      InfoBarMessageType.Success);
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        var account = await _profileService.GetActiveAccountAsync().ConfigureAwait(false);
        if (account == null)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Warning,
                                          Translator.WinoAccount_SignOut_NoAccountMessage,
                                          InfoBarMessageType.Warning);
            return;
        }

        await _profileService.SignOutAsync().ConfigureAwait(false);

        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info,
                                      string.Format(Translator.WinoAccount_SignOut_SuccessMessage, account.Email),
                                      InfoBarMessageType.Success);
    }

    [RelayCommand]
    private async Task ChangePasswordAsync()
    {
        var account = await _profileService.GetActiveAccountAsync();
        if (account == null)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Warning,
                                          Translator.WinoAccount_SignOut_NoAccountMessage,
                                          InfoBarMessageType.Warning);
            return;
        }

        // Backups have their own password, so a new account password leaves them readable.
        var shouldContinue = await _dialogService.ShowConfirmationDialogAsync(
            string.Format(Translator.WinoAccount_ChangePassword_ConfirmationMessage, account.Email),
            Translator.WinoAccount_ChangePassword_Title,
            Translator.WinoAccount_ChangePassword_Action);

        if (!shouldContinue)
        {
            return;
        }

        var response = await _profileService.ForgotPasswordAsync(account.Email);
        if (!response.IsSuccess)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error,
                                          TranslateForgotPasswordError(response.ErrorCode),
                                          InfoBarMessageType.Error);
            return;
        }

        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info,
                                      string.Format(Translator.WinoAccount_ForgotPasswordDialog_SuccessMessage, account.Email),
                                      InfoBarMessageType.Success);
    }

    private static string TranslateForgotPasswordError(string? errorCode)
        => errorCode switch
        {
            ApiErrorCodes.EmailNotRegistered => Translator.WinoAccount_Error_EmailNotRegistered,
            ApiErrorCodes.ValidationFailed => Translator.WinoAccount_Error_ValidationFailed,
            _ when string.IsNullOrWhiteSpace(errorCode) => Translator.GeneralTitle_Error,
            _ => errorCode!
        };

    [RelayCommand(CanExecute = nameof(CanPurchaseAddOn))]
    private async Task PurchaseAddOnAsync(WinoAddOnItemViewModel? addOn)
    {
        if (addOn == null || !CanPurchaseAddOn(addOn))
        {
            return;
        }

        // Plus, Pro and the upgrade are also sold in the Microsoft Store and the App Store; the shared flow picks the channel.
        if (addOn.ProductType != WinoAddOnProductType.AI_PACK)
        {
            await PurchasePlanAsync(addOn).ConfigureAwait(false);
            return;
        }

        WinoAccount? authenticatedAccount;
        if (addOn.ProductType == WinoAddOnProductType.AI_PACK)
        {
            // Still on the UI thread here: Wino Intelligence has no channel picker, so the sign-in dialog can open.
            authenticatedAccount = await WinoIntelligenceCheckout.EnsureSignedInAsync(_profileService, _dialogService);
            if (authenticatedAccount == null)
                return;

            if (_snapshotService != null &&
                (await _snapshotService.RefreshEntitlementAsync().ConfigureAwait(false)).CanAccessSurfaces)
                return;
        }
        else
        {
            try
            {
                authenticatedAccount = await _profileService.GetAuthenticatedAccountAsync().ConfigureAwait(false);
            }
            catch (WinoAccountApiException ex)
            {
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Error,
                                              WinoAccountApiErrorTranslator.Translate(ex.ErrorCode),
                                              InfoBarMessageType.Error);
                return;
            }
        }

        if (authenticatedAccount == null)
        {
            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Warning,
                Translator.WinoAccount_Management_CheckoutSignInRequired,
                InfoBarMessageType.Warning);
            return;
        }

        // App Store builds sell Wino Intelligence through the App Store, linked to the signed-in account.
        if (addOn.ProductType == WinoAddOnProductType.AI_PACK && IsAppStoreAvailable)
        {
            await PurchaseFromAppStoreAsync(addOn).ConfigureAwait(false);
            return;
        }

        await ExecuteUIThread(() =>
        {
            IsCheckoutInProgress = true;
            addOn.IsPurchaseInProgress = true;
        });

        try
        {
            if (!await _billingService.OpenCheckoutAsync(addOn.ProductType).ConfigureAwait(false))
            {
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Error,
                                              Translator.WinoAccount_Management_PurchaseStartFailed,
                                              InfoBarMessageType.Error);
                return;
            }

            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Info,
                Translator.WinoAccount_Management_CheckoutOpened,
                InfoBarMessageType.Information);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error,
                                          Translator.WinoAccount_Management_PurchaseStartFailed,
                                          InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() =>
            {
                IsCheckoutInProgress = false;
                addOn.IsPurchaseInProgress = false;
            });
        }
    }

    [RelayCommand]
    private async Task GetWinoIntelligenceAsync()
    {
        if (IsAppStoreAvailable || _snapshotService == null)
        {
            await PurchaseAddOnAsync(_aiPackAddOn);
            return;
        }

        var outcome = await WinoIntelligenceCheckout.StartAsync(_profileService, _dialogService, _billingService, _snapshotService);
        if (outcome == WinoIntelligenceCheckoutOutcome.CheckoutOpened)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Info,
                                          Translator.WinoAccount_Management_CheckoutOpened,
                                          InfoBarMessageType.Information);
        }
    }

    private async Task PurchasePlanAsync(WinoAddOnItemViewModel addOn)
    {
        await ExecuteUIThread(() =>
        {
            IsCheckoutInProgress = true;
            addOn.IsPurchaseInProgress = true;
        });

        var outcome = WinoPlanPurchaseOutcome.None;
        try
        {
            outcome = await WinoPlanPurchase.PurchaseAsync(addOn.ProductType, new WinoPlanPurchaseContext(
                Messenger, _platformCapabilities, _dialogService, _billingService, _profileService, _storeService, _appStorePurchases, _logger)).ConfigureAwait(false);
        }
        finally
        {
            await ExecuteUIThread(() =>
            {
                IsCheckoutInProgress = false;
                addOn.IsPurchaseInProgress = false;
            });
        }

        // A forced refresh also offers the redeem card for a Store purchase while a Wino Account is signed in.
        if (outcome == WinoPlanPurchaseOutcome.StorePurchased)
            await LoadAsync(forceProfileRefresh: true).ConfigureAwait(false);
    }

    private bool CanPurchaseAddOn(WinoAddOnItemViewModel? addOn)
        => IsPurchaseAvailable && addOn != null && !addOn.IsPurchased && !addOn.IsLoading && !IsCheckoutInProgress && !IsBusinessIdentity &&
           (addOn.ProductType == WinoAddOnProductType.AI_PACK || !IsPlanFromOrganization);

    /// <summary>The platform sells add-ons (<see cref="IPlatformCapabilities.Purchases"/>); the Buy buttons are hidden otherwise.</summary>
    public bool IsPurchaseAvailable => _platformCapabilities.Purchases;

    private bool IsAppStoreAvailable => _platformCapabilities.AppleAppStore && _appStorePurchases?.IsAvailable == true;

    /// <summary>The build sells add-ons through the App Store, which shows prices and subscription terms in the app.</summary>
    public bool UsesAppStorePurchases => _platformCapabilities.AppleAppStore;

    /// <summary>App Store builds call the refresh "Restore Purchases", the wording App Review looks for.</summary>
    public string RefreshPurchasesText => _platformCapabilities.AppleAppStore
        ? Translator.WinoAccount_Management_RestorePurchases
        : Translator.WinoAccount_Management_RefreshPurchases;

    /// <summary>The Plus offer tile in App Store builds: the shared flow, which also offers the Wino Account where Apple allows it.</summary>
    [RelayCommand]
    private Task PurchasePlusFromOfferAsync()
        => IsCheckoutInProgress ? Task.CompletedTask : PurchasePlanAsync(_plusAddOn);

    private async Task PurchaseFromAppStoreAsync(WinoAddOnItemViewModel addOn)
    {
        if (_appStorePurchases is null) return;

        await ExecuteUIThread(() =>
        {
            IsCheckoutInProgress = true;
            addOn.IsPurchaseInProgress = true;
        });

        try
        {
            if (await AppStoreAddOnPurchase.PurchaseAsync(_appStorePurchases, addOn.ProductType, _dialogService, _logger).ConfigureAwait(false))
                await LoadAsync(forceProfileRefresh: true).ConfigureAwait(false);
        }
        finally
        {
            await ExecuteUIThread(() =>
            {
                IsCheckoutInProgress = false;
                addOn.IsPurchaseInProgress = false;
            });
        }
    }

    /// <summary>Refresh purchases. App Store builds restore App Store purchases first (Restore Purchases).</summary>
    [RelayCommand(CanExecute = nameof(CanRefreshPurchases))]
    private async Task RefreshPurchasesAsync()
    {
        if (IsAppStoreAvailable && _appStorePurchases is not null)
            await _appStorePurchases.RestoreAsync().ConfigureAwait(false);

        await LoadAsync(forceProfileRefresh: true).ConfigureAwait(false);
    }

    private bool CanRefreshPurchases() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanManageIntelligenceMailbox))]
    private void ManageIntelligenceMailbox(WinoIntelligenceMailboxItemViewModel? mailbox)
    {
        if (!HasIntelligenceAccess || mailbox?.LocalAccountId is not Guid localAccountId)
        {
            return;
        }

        Messenger.Send(new BreadcrumbNavigationRequested(
            Translator.SettingsManageAccountSettings_Title,
            WinoPage.ManageAccountsPage));
        Messenger.Send(new BreadcrumbNavigationRequested(
            mailbox.Address,
            WinoPage.AccountDetailsPage,
            localAccountId));
        Messenger.Send(new BreadcrumbNavigationRequested(
            Translator.SemanticIndex_PageTitle,
            WinoPage.WinoIntelligenceManagementPage,
            localAccountId));
    }

    private static bool CanManageIntelligenceMailbox(WinoIntelligenceMailboxItemViewModel? mailbox)
        => mailbox?.CanManage == true;

    [RelayCommand]
    private void OpenIntelligenceManagement()
    {
        if (HasIntelligenceAccess)
            Messenger.Send(new SettingsRootNavigationRequested(WinoPage.WinoIntelligencePage));
    }

    /// <summary>The Wino Intelligence page explains the subscription, so it opens with or without access.</summary>
    [RelayCommand]
    private void OpenIntelligencePage()
        => Messenger.Send(new SettingsRootNavigationRequested(WinoPage.WinoIntelligencePage));

    [RelayCommand]
    private void OpenVoiceControl()
    {
        if (IsVoiceControlAvailable)
            Messenger.Send(new BreadcrumbNavigationRequested(SettingsCatalog.Title(WinoPage.VoiceControlSettingsPage), WinoPage.VoiceControlSettingsPage));
    }

    [RelayCommand]
    private void OpenMailClassification() => OpenIntelligenceSubPage(WinoPage.MailClassificationPage);

    [RelayCommand]
    private void OpenVoiceBrain()
    {
        if (IsVoiceControlAvailable)
            OpenIntelligenceSubPage(WinoPage.VoiceBrainPage);
    }

    private void OpenIntelligenceSubPage(WinoPage page)
        => Messenger.Send(new BreadcrumbNavigationRequested(SettingsCatalog.Title(page), page));

    [RelayCommand]
    private void OpenMailClassificationAccount(WinoIntelligenceMailboxItemViewModel? mailbox)
    {
        if (!HasIntelligenceAccess || mailbox?.LocalAccountId is not Guid localAccountId)
            return;

        Messenger.Send(new BreadcrumbNavigationRequested(mailbox.Address, WinoPage.WinoIntelligenceManagementPage, localAccountId));
    }

    [RelayCommand]
    private void OpenDailyBriefing() => Messenger.Send(new DailyBriefingOpenRequested());

    [RelayCommand]
    private Task SeeAssistantInActionAsync() => _dialogService.ShowWinoAssistantDemoAsync();

    [RelayCommand]
    private async Task OpenConsentPolicyAsync()
        => await LaunchUriAsync(ConsentPolicyUri ?? new Uri(AppUrls.PrivacyPolicy));

    private async Task LaunchUriAsync(Uri uri)
    {
        try
        {
            (await _externalLauncher.LaunchUriAsync(uri)).ThrowIfNotSucceeded();
        }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(LaunchUriAsync));
        }
    }

    /// <summary>
    /// A load applies the snapshot up to three times (cached, purchase check, refreshed). Rebuilding
    /// an unchanged list recreates every account card, which made the settings page flash.
    /// </summary>
    private void ApplyIntelligenceMailboxes(IEnumerable<WinoIntelligenceMailboxItemViewModel> items)
    {
        var ordered = items.OrderBy(item => item.Address, StringComparer.OrdinalIgnoreCase).ToList();
        if (ordered.Count == IntelligenceMailboxes.Count &&
            ordered.Zip(IntelligenceMailboxes).All(pair => pair.First.HasSameContent(pair.Second)))
        {
            return;
        }

        IntelligenceMailboxes.Clear();
        foreach (var item in ordered)
        {
            IntelligenceMailboxes.Add(item);
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageSubscription))]
    private Task ManageSubscriptionAsync() => OpenCustomerPortalAsync();

    [RelayCommand(CanExecute = nameof(CanManagePersonalSubscription))]
    private Task ManagePersonalSubscriptionAsync() => OpenCustomerPortalAsync();

    private async Task OpenCustomerPortalAsync()
    {
        try
        {
            if (await _billingService.OpenCustomerPortalAsync().ConfigureAwait(false))
                return;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(OpenCustomerPortalAsync));
        }

        _dialogService.InfoBarMessage(Translator.GeneralTitle_Error,
                                      Translator.WinoAccount_Management_ManageSubscriptionFailed,
                                      InfoBarMessageType.Error);
    }

    /// <summary>
    /// Wino Account backups live on the Backup and restore page, next to the backup file.
    /// </summary>
    [RelayCommand]
    private void OpenBackupRestore()
        => Messenger.Send(new SettingsRootNavigationRequested(WinoPage.BackupRestorePage));

    /// <summary>
    /// Account deletion happens on the website's deletion page, which asks the user to sign in first when needed.
    /// </summary>
    [RelayCommand]
    private async Task OpenAccountDeletionAsync()
        => (await _externalLauncher.LaunchUriAsync(new Uri(AppUrls.WinoAccountDeletion))).ThrowIfNotSucceeded();

    public async Task<bool> SetIntelligenceConsentAsync(bool granted, string? expectedPolicyVersion = null)
    {
        if (granted && !HasIntelligenceAccess)
            return false;

        await ExecuteUIThread(() =>
        {
            IsConsentBusy = true;
            ConsentErrorMessage = string.Empty;
        });

        try
        {
            var policyVersionToAccept = _intelligencePolicyVersion;
            if (granted)
            {
                var currentConsent = await _apiClient.GetIntelligenceConsentAsync().ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(currentConsent.CurrentPolicyVersion))
                    throw new InvalidOperationException(ApiErrorCodes.ValidationFailed);

                await ExecuteUIThread(() => ApplyIntelligenceConsent(currentConsent));
                if (expectedPolicyVersion is not null &&
                    !string.Equals(expectedPolicyVersion, currentConsent.CurrentPolicyVersion, StringComparison.Ordinal))
                {
                    await ExecuteUIThread(() => ConsentErrorMessage = Translator.MacOSMail_ConsentPolicyChanged);
                    return false;
                }
                policyVersionToAccept = currentConsent.CurrentPolicyVersion;
            }

            var consent = granted
                ? await _apiClient.AcceptIntelligenceConsentAsync(
                    policyVersionToAccept,
                    ConsentActionSources.ConsentPage).ConfigureAwait(false)
                : await _apiClient.RevokeIntelligenceConsentAsync(
                    ConsentActionSources.ConsentPage).ConfigureAwait(false);

            if (!granted)
                await DisableAndClearAllLocalIntelligenceAsync().ConfigureAwait(false);

            // The access-changed message below makes this page and the mailbox pages reapply the cached snapshot;
            // with the old consent still cached they would show the change undone.
            try
            {
                await CacheIntelligenceConsentAsync(consent).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _logger?.CaptureException(exception, nameof(CacheIntelligenceConsentAsync));
            }

            await ExecuteUIThread(() => ApplyIntelligenceConsent(consent));
            await LoadIntelligenceDataAsync().ConfigureAwait(false);
            Messenger.Send(new WinoIntelligenceAccessChanged());
            return IsCurrentIntelligenceConsent(consent);
        }
        catch (Exception exception)
        {
            await ExecuteUIThread(() =>
                ConsentErrorMessage = WinoAccountApiErrorTranslator.Translate(exception.Message));
            return IsConsentGranted;
        }
        finally
        {
            await ExecuteUIThread(() => IsConsentBusy = false);
        }
    }

    /// <summary>
    /// Mailbox pages read consent from the cached snapshot. Without this they keep the
    /// pre-change consent and refuse to enable a mailbox until the next server refresh.
    /// </summary>
    private async Task CacheIntelligenceConsentAsync(IntelligenceConsentDto consent)
    {
        if (_snapshotService is null)
            return;

        var account = await _profileService.GetActiveAccountAsync().ConfigureAwait(false);
        if (account is null)
            return;

        var cached = await _snapshotService.GetCachedAsync(account.Id).ConfigureAwait(false)
            ?? WinoAccountIntelligenceSnapshot.Empty(account.Id);
        await _snapshotService.SaveAsync(cached with
        {
            Consent = consent,
            ConsentUpdatedAtUtc = DateTimeOffset.UtcNow
        }).ConfigureAwait(false);
    }

    private async Task DisableAndClearAllLocalIntelligenceAsync()
    {
        foreach (var account in await _accountService.GetAccountsAsync().ConfigureAwait(false) ?? [])
        {
            await _semanticIndexCoordinator.DeleteLocalIntelligenceAsync(account.Id).ConfigureAwait(false);
            if (!account.Preferences.IsSemanticIndexingEnabled)
                continue;

            account.Preferences.IsSemanticIndexingEnabled = false;
            await _accountService.UpdateAccountAsync(account).ConfigureAwait(false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanDeleteIntelligence))]
    private async Task DeleteIntelligenceAsync(WinoIntelligenceMailboxItemViewModel? mailbox)
    {
        if (mailbox == null || !await _dialogService.ShowConfirmationDialogAsync(
                string.Format(Translator.WinoAccount_Management_IntelligenceDeleteConfirmation, mailbox.Address),
                Translator.WinoAccount_Management_IntelligenceDeleteTitle,
                Translator.Buttons_Delete))
        {
            return;
        }

        await ExecuteUIThread(() =>
        {
            mailbox.IsDeleting = true;
            DeleteIntelligenceCommand.NotifyCanExecuteChanged();
        });

        try
        {
            if (mailbox.LocalAccountId is Guid localAccountId)
            {
                // Results are device-local, so deleting them is a local operation. Any
                // outstanding server job is cancelled with it.
                await _semanticIndexCoordinator.CancelAsync(localAccountId).ConfigureAwait(false);
                await _semanticIndexCoordinator.DeleteLocalIntelligenceAsync(localAccountId).ConfigureAwait(false);
                var account = await _accountService.GetAccountAsync(localAccountId).ConfigureAwait(false);
                if (account != null)
                {
                    account.Preferences.IsSemanticIndexingEnabled = false;
                    await _accountService.UpdateAccountAsync(account).ConfigureAwait(false);
                }
            }

            await LoadIntelligenceDataAsync().ConfigureAwait(false);
            Messenger.Send(new WinoIntelligenceAccessChanged());
        }
        catch (Exception exception)
        {
            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Error,
                WinoAccountApiErrorTranslator.Translate(exception.Message),
                InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() =>
            {
                mailbox.IsDeleting = false;
                DeleteIntelligenceCommand.NotifyCanExecuteChanged();
            });
        }
    }

    private bool CanDeleteIntelligence(WinoIntelligenceMailboxItemViewModel? mailbox)
        => mailbox?.HasServerIntelligence == true && !mailbox.IsDeleting && !IsBusy;

    [RelayCommand]
    private async Task ToggleIntelligenceMailboxAsync(WinoIntelligenceMailboxItemViewModel? mailbox)
    {
        if (mailbox?.LocalAccountId is not Guid localAccountId || mailbox.IsChangingEnabled)
            return;

        var requested = !mailbox.IsEnabled;
        if (requested && !HasIntelligenceAccess)
            return;
        await ExecuteUIThread(() => mailbox.IsChangingEnabled = true);
        try
        {
            var account = await _accountService.GetAccountAsync(localAccountId).ConfigureAwait(false);
            if (account == null)
                return;

            if (!requested)
            {
                await _semanticIndexCoordinator.CancelAsync(localAccountId).ConfigureAwait(false);
                await _semanticIndexCoordinator.DeleteLocalIntelligenceAsync(localAccountId).ConfigureAwait(false);
            }

            account.Preferences.IsSemanticIndexingEnabled = requested;
            await _accountService.UpdateAccountAsync(account).ConfigureAwait(false);
            await ExecuteUIThread(() => mailbox.IsEnabled = requested);
            Messenger.Send(new WinoIntelligenceAccessChanged());
        }
        catch (Exception exception)
        {
            await ExecuteUIThread(() =>
            {
                // The CheckBox is intentionally one-way bound. Pulse the value so a failed
                // server enable immediately restores the authoritative preference on screen.
                mailbox.IsEnabled = requested;
                mailbox.IsEnabled = !requested;
            });
            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Error,
                WinoAccountApiErrorTranslator.Translate(exception.Message),
                InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() => mailbox.IsChangingEnabled = false);
        }
    }

    protected override void RegisterRecipients()
    {
        lock (_acceptedWorkGate) _acceptMessageWork = true;
        base.RegisterRecipients();

        Messenger.Register<WinoAccountProfileUpdatedMessage>(this);
        Messenger.Register<WinoAccountProfileDeletedMessage>(this);
        Messenger.Register<WinoIntelligenceAccessChanged>(this);
        Messenger.Register<WinoIntelligenceEntitlementChanged>(this);
        Messenger.Register<OrganizationStateChangedMessage>(this);
        Messenger.Register<ProEntitlementChanged>(this);
    }

    public void Receive(OrganizationStateChangedMessage message)
        => _ = ExecuteUIThread(() =>
        {
            SyncOrganizationAiNotice();
            if (_usage is not null) ApplyIntelligenceUsage(_usage);
            ApplySubtitleTexts();
        });

    public void Receive(ProEntitlementChanged message)
        => TrackAcceptedWork(() => RefreshPlanAsync());

    protected override void UnregisterRecipients()
    {
        lock (_acceptedWorkGate) _acceptMessageWork = false;
        base.UnregisterRecipients();

        Messenger.Unregister<WinoAccountProfileUpdatedMessage>(this);
        Messenger.Unregister<WinoAccountProfileDeletedMessage>(this);
        Messenger.Unregister<WinoIntelligenceAccessChanged>(this);
        Messenger.Unregister<WinoIntelligenceEntitlementChanged>(this);
        Messenger.Unregister<OrganizationStateChangedMessage>(this);
        Messenger.Unregister<ProEntitlementChanged>(this);
    }

    public void Receive(WinoAccountProfileUpdatedMessage message)
        => TrackAcceptedWork(() => LoadAsync(forceProfileRefresh: false, waitForLoad: true));

    public void Receive(WinoAccountProfileDeletedMessage message)
        => TrackAcceptedWork(() => LoadAsync(forceProfileRefresh: false, waitForLoad: true));

    public void Receive(WinoIntelligenceAccessChanged message)
        => TrackAcceptedWork(ApplyCachedAccessChangeAsync);

    public void Receive(WinoIntelligenceEntitlementChanged message)
        => TrackAcceptedWork(() => ExecuteUIThread(() =>
        {
            SyncOrganizationAiNotice();
            ApplyEntitlement(message.Entitlement);
        }));

    private async Task ApplyCachedAccessChangeAsync()
    {
        if (_snapshotService is null || _loadLock.CurrentCount == 0) return;

        try
        {
            var session = _sessions is null ? null : await _sessions.CaptureAsync().ConfigureAwait(false);
            var account = await _profileService.GetActiveAccountAsync().ConfigureAwait(false);
            if (account is null) return;

            var snapshot = await _snapshotService.GetCachedAsync(account.Id).ConfigureAwait(false);
            if (snapshot is not null)
                await ApplyAccountIntelligenceSnapshotAsync(snapshot, null, session).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { /* Explicit refresh owns the recoverable error UI. */ }
    }

    private async Task LoadAsync(bool forceProfileRefresh = true, bool checkoutCompleted = false, bool waitForLoad = false)
    {
        if (forceProfileRefresh || waitForLoad)
            await _loadLock.WaitAsync().ConfigureAwait(false);
        else if (!await _loadLock.WaitAsync(0).ConfigureAwait(false))
            return;
        WinoAccount? cachedAccount = null;
        WinoAccountSession? session = null;

        try
        {
            session = _sessions is null ? null : await _sessions.CaptureAsync().ConfigureAwait(false);
            cachedAccount = await _profileService.GetActiveAccountAsync().ConfigureAwait(false);

            if (cachedAccount != null)
            {
                await ApplyAccountStateAsync(cachedAccount, session).ConfigureAwait(false);
            }

            if (cachedAccount is null)
            {
                await ResetStateAsync().ConfigureAwait(false);
                return;
            }

            if (_snapshotService is null)
            {
                await ExecuteUIThread(() => IsBusy = true);
                await ResetAddOnStatesAsync().ConfigureAwait(false);
                await ResetIntelligenceDataAsync().ConfigureAwait(false);
                var resolvedAccount = cachedAccount;
                try
                {
                    var authenticatedAccount = await _profileService.GetAuthenticatedAccountAsync().ConfigureAwait(false);
                    if (authenticatedAccount is not null)
                    {
                        resolvedAccount = authenticatedAccount;
                        if (forceProfileRefresh || IsAccessTokenExpired(cachedAccount))
                        {
                            var refreshed = await _profileService.RefreshProfileAsync().ConfigureAwait(false);
                            if (refreshed.IsSuccess && refreshed.Account is not null) resolvedAccount = refreshed.Account;
                        }
                    }
                }
                catch { }
                await ApplyAccountStateAsync(resolvedAccount, session).ConfigureAwait(false);
                await LoadAddOnsAsync(resolvedAccount).ConfigureAwait(false);
                await RefreshStoreRedeemCandidateAsync(session).ConfigureAwait(false);
                if (forceProfileRefresh) await RefreshOrganizationStateAsync(session).ConfigureAwait(false);
                return;
            }

            var cachedSnapshot = await _snapshotService.GetCachedAsync(cachedAccount.Id).ConfigureAwait(false);
            if (cachedSnapshot?.HasData == true)
                await ApplyAccountIntelligenceSnapshotAsync(cachedSnapshot, null, session).ConfigureAwait(false);
            else
                await ExecuteUIThread(() => IsBusy = true);

            await RefreshAccountIntelligenceSnapshotAsync(forceProfileRefresh, checkoutCompleted, session).ConfigureAwait(false);
            await RefreshStoreRedeemCandidateAsync(session).ConfigureAwait(false);
            if (forceProfileRefresh) await RefreshOrganizationStateAsync(session).ConfigureAwait(false);
        }
        catch (Exception)
        {
            if (cachedAccount == null)
            {
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Error,
                                              Translator.WinoAccount_Management_LoadFailed,
                                              InfoBarMessageType.Error);
                await ResetStateAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await ExecuteUIThread(() => IsBusy = false);
            _loadLock.Release();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRefreshPurchases))]
    private Task RetryIntelligenceRefreshAsync() => LoadAsync(forceProfileRefresh: true);

    /// <summary>
    /// The organization state says whether a personal AI Pack sits unused next to an organization seat. Otherwise only
    /// the Business page and the periodic refresh read it, so a purchase made here would not show until then.
    /// The new state reaches this page through <see cref="OrganizationStateChangedMessage"/>.
    /// </summary>
    private async Task RefreshOrganizationStateAsync(WinoAccountSession? session)
    {
        if (_organizationService is null) return;

        try
        {
            await _organizationService.RefreshAsync(force: true, session?.CancellationToken ?? default).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(RefreshOrganizationStateAsync));
        }
    }

    private async Task RefreshAccountIntelligenceSnapshotAsync(bool forceProfileRefresh, bool checkoutCompleted = false, WinoAccountSession? session = null)
    {
        if (_snapshotService is null) return;
        await ApplySessionUIAsync(session, () =>
        {
            IsIntelligenceRefreshing = true;
            IsBusy = true;
            IntelligenceRefreshError = string.Empty;
            PurchaseStatusMessage = string.Empty;
        });
        try
        {
            if (forceProfileRefresh && _purchaseReconciliation is not null)
            {
                var purchase = await _purchaseReconciliation.RefreshAsync(checkoutCompleted, session?.CancellationToken ?? default).ConfigureAwait(false);
                if (purchase.Outcome == WinoPurchaseRefreshOutcome.SignInRequired)
                {
                    await ResetStateAsync().ConfigureAwait(false);
                    return;
                }

                if (purchase.Account is not null)
                    await ApplyAccountStateAsync(purchase.Account, session).ConfigureAwait(false);
                if (purchase.Snapshot is not null)
                    await ApplyAccountIntelligenceSnapshotAsync(purchase.Snapshot, null, session).ConfigureAwait(false);

                await ApplySessionUIAsync(session, () =>
                {
                    PurchaseStatusMessage = purchase.Outcome == WinoPurchaseRefreshOutcome.Pending ? Translator.WinoAccount_PurchasePending : string.Empty;
                    IntelligenceRefreshError = purchase.Outcome == WinoPurchaseRefreshOutcome.Failed ? Translator.WinoAccount_PurchaseRefreshFailed : string.Empty;
                });
                if (purchase.Outcome != WinoPurchaseRefreshOutcome.Refreshed) return;
            }
            else if (forceProfileRefresh)
            {
                var profile = await _profileService.RefreshProfileAsync().ConfigureAwait(false);
                if (!profile.IsSuccess)
                {
                    await ApplySessionUIAsync(session, () => IntelligenceRefreshError = Translator.WinoAccount_PurchaseRefreshFailed);
                    return;
                }
            }
            var result = await _snapshotService.RefreshAsync(session?.CancellationToken ?? default).ConfigureAwait(false);
            if (result is not null)
                await ApplyAccountIntelligenceSnapshotAsync(result.Snapshot, result.Error, session).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (session?.CancellationToken.IsCancellationRequested == true) { }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(RefreshAccountIntelligenceSnapshotAsync));
            await ApplySessionUIAsync(session, () => IntelligenceRefreshError = Translator.WinoAccount_PurchaseRefreshFailed);
        }
        finally
        {
            await ExecuteUIThread(() =>
            {
                IsBusy = false;
                IsIntelligenceRefreshing = false;
            });
        }
    }

    /// <summary>
    /// Looks for a Store purchase to redeem after the profile is known. The service returns nothing
    /// when signed out, when the account already has the add-on, or when the user hid the card.
    /// </summary>
    private async Task RefreshStoreRedeemCandidateAsync(WinoAccountSession? session)
    {
        if (IsAppStoreAvailable && _appStorePurchases is not null)
        {
            await RefreshAppStorePricesAsync(_appStorePurchases, session).ConfigureAwait(false);
            await RefreshAppStoreRedeemCandidateAsync(_appStorePurchases, session).ConfigureAwait(false);
            return;
        }

        if (!_platformCapabilities.MicrosoftStore || _storeRedeemService is null)
            return;

        WinoStoreRedeemCandidate? candidate = null;
        try
        {
            candidate = await _storeRedeemService.GetRedeemCandidateAsync(session?.CancellationToken ?? default).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(RefreshStoreRedeemCandidateAsync));
        }

        await ApplySessionUIAsync(session, () =>
        {
            _storeRedeemCandidate = candidate;
            ShowStoreRedeemCard = IsSignedIn && candidate is not null;
            StoreRedeemDescriptionText = candidate is { Products.Count: > 0 }
                ? string.Format(Translator.WinoPlan_StoreRedeemProducts, string.Join(", ", candidate.Products.Select(GetProductName)))
                : Translator.WinoAccount_StoreRedeem_Description;
        });
    }

    /// <summary>
    /// Links the purchases made for this account, then looks for an App Store purchase bought signed out.
    /// The service returns no candidate when signed out, when the account already has the add-on, or when
    /// the user already tried that purchase.
    /// </summary>
    private async Task RefreshAppStorePricesAsync(IWinoAppStorePurchaseService appStorePurchases, WinoAccountSession? session)
    {
        var cancellationToken = session?.CancellationToken ?? default;
        string? aiPackPrice, unlimitedPrice, proPrice, upgradePrice;
        try
        {
            aiPackPrice = await appStorePurchases.GetDisplayPriceAsync(WinoAddOnProductType.AI_PACK, cancellationToken).ConfigureAwait(false);
            unlimitedPrice = await appStorePurchases.GetDisplayPriceAsync(WinoAddOnProductType.PLUS, cancellationToken).ConfigureAwait(false);
            proPrice = await appStorePurchases.GetDisplayPriceAsync(WinoAddOnProductType.PRO, cancellationToken).ConfigureAwait(false);
            upgradePrice = await appStorePurchases.GetDisplayPriceAsync(WinoAddOnProductType.PLUS_UPGRADE, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return; }

        await ApplySessionUIAsync(session, () =>
        {
            AppStoreAiPackPriceText = aiPackPrice is null ? string.Empty : string.Format(Translator.WinoAccount_Management_AiPackAppStorePrice, aiPackPrice);
            AppStoreUnlimitedAccountsPriceText = unlimitedPrice is null ? string.Empty : string.Format(Translator.WinoAccount_Management_UnlimitedAppStorePrice, unlimitedPrice);
            AppStoreProPriceText = proPrice is null ? string.Empty : string.Format(Translator.WinoAccount_Management_UnlimitedAppStorePrice, proPrice);
            AppStoreProUpgradePriceText = upgradePrice is null ? string.Empty : string.Format(Translator.WinoAccount_Management_UnlimitedAppStorePrice, upgradePrice);
        });
    }

    private async Task RefreshAppStoreRedeemCandidateAsync(IWinoAppStorePurchaseService appStorePurchases, WinoAccountSession? session)
    {
        WinoAddOnProductType? candidate = null;
        try
        {
            var cancellationToken = session?.CancellationToken ?? default;
            await appStorePurchases.SyncOwnedPurchasesAsync(cancellationToken).ConfigureAwait(false);
            candidate = await appStorePurchases.GetRedeemCandidateProductAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(RefreshAppStoreRedeemCandidateAsync));
        }

        await ApplySessionUIAsync(session, () =>
        {
            ShowStoreRedeemCard = IsSignedIn && candidate is not null;
            StoreRedeemDescriptionText = candidate is { } product
                ? string.Format(Translator.WinoPlan_AppStoreRedeemProducts, GetProductName(product))
                : Translator.WinoAccount_AppStoreRedeem_Description;
        });
    }

    private bool CanRedeemStorePurchase()
        => (_platformCapabilities.MicrosoftStore || IsAppStoreAvailable) && ShowStoreRedeemCard && !IsStoreRedeemInProgress && !IsBusinessIdentity;

    [RelayCommand(CanExecute = nameof(CanRedeemStorePurchase))]
    private async Task RedeemStorePurchaseAsync()
    {
        if (IsAppStoreAvailable && _appStorePurchases is not null)
        {
            await RedeemAppStorePurchaseAsync(_appStorePurchases).ConfigureAwait(false);
            return;
        }

        var candidate = _storeRedeemCandidate;
        if (!_platformCapabilities.MicrosoftStore || _storeRedeemService is null || candidate is null)
            return;

        await ExecuteUIThread(() => IsStoreRedeemInProgress = true);

        var outcome = WinoStorePurchaseRedeemOutcome.Failed;
        try
        {
            outcome = await _storeRedeemService.RedeemAsync(candidate).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(RedeemStorePurchaseAsync));
        }
        finally
        {
            await ExecuteUIThread(() => IsStoreRedeemInProgress = false);
        }

        // Only a failure keeps the card, so the user can try again.
        if (outcome != WinoStorePurchaseRedeemOutcome.Failed)
        {
            await ExecuteUIThread(() =>
            {
                _storeRedeemCandidate = null;
                ShowStoreRedeemCard = false;
            });
        }

        ReportStorePurchaseRedeem(outcome);

        if (outcome == WinoStorePurchaseRedeemOutcome.Redeemed)
            await LoadAsync(forceProfileRefresh: true).ConfigureAwait(false);
    }

    private async Task RedeemAppStorePurchaseAsync(IWinoAppStorePurchaseService appStorePurchases)
    {
        await ExecuteUIThread(() => IsStoreRedeemInProgress = true);

        var outcome = WinoStorePurchaseRedeemOutcome.Failed;
        try
        {
            outcome = await appStorePurchases.RedeemAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(RedeemAppStorePurchaseAsync));
        }
        finally
        {
            await ExecuteUIThread(() => IsStoreRedeemInProgress = false);
        }

        // Only a failure keeps the card, so the user can try again.
        if (outcome != WinoStorePurchaseRedeemOutcome.Failed)
            await ExecuteUIThread(() => ShowStoreRedeemCard = false);

        if (outcome == WinoStorePurchaseRedeemOutcome.Redeemed)
        {
            _dialogService.InfoBarMessage(Translator.Info_PurchaseThankYouTitle, Translator.WinoAccount_AppStorePurchaseLinked, InfoBarMessageType.Success);
            await LoadAsync(forceProfileRefresh: true).ConfigureAwait(false);
        }
        else if (outcome == WinoStorePurchaseRedeemOutcome.AlreadyLinked)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Warning, Translator.WinoAccount_AppStorePurchaseAlreadyLinked, InfoBarMessageType.Warning);
        }
        else if (outcome == WinoStorePurchaseRedeemOutcome.Failed)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, Translator.WinoAccount_AppStorePurchaseRedeemFailed, InfoBarMessageType.Error);
        }
    }

    private void ReportStorePurchaseRedeem(WinoStorePurchaseRedeemOutcome outcome)
    {
        if (outcome == WinoStorePurchaseRedeemOutcome.Redeemed)
        {
            _dialogService.InfoBarMessage(Translator.Info_PurchaseThankYouTitle,
                                          Translator.WinoAccount_StorePurchaseLinked,
                                          InfoBarMessageType.Success);
        }
        else if (outcome == WinoStorePurchaseRedeemOutcome.AlreadyLinked)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Warning,
                                          Translator.WinoAccount_StorePurchaseAlreadyLinked,
                                          InfoBarMessageType.Warning);
        }
        else if (outcome == WinoStorePurchaseRedeemOutcome.Failed)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error,
                                          Translator.WinoAccount_StorePurchaseRedeemFailed,
                                          InfoBarMessageType.Error);
        }
    }

    private async Task ApplyAccountIntelligenceSnapshotAsync(WinoAccountIntelligenceSnapshot snapshot, string? refreshError, WinoAccountSession? session = null)
    {
        var localAccounts = await _accountService.GetAccountsAsync().ConfigureAwait(false) ?? [];
        var aiPack = snapshot.Billing?.AiPack;
        var usage = snapshot.Usage;
        var plan = WithBilling(await LoadPlanAsync().ConfigureAwait(false), snapshot.Billing);
        var processedCounts = await LoadProcessedMessageCountsAsync(localAccounts).ConfigureAwait(false);
        await ApplySessionUIAsync(session, () =>
        {
            ApplyPlan(plan, localAccounts.Count);
            var entitlement = ResolveEntitlement(snapshot);
            _entitlementState = entitlement.State;
            _entitlementSource = entitlement.Source;
            _aiPackBilling = aiPack;
            _aiPackAddOn.IsPurchased = entitlement.CanAccessSurfaces;
            _aiPackAddOn.IsLoading = false;
            _aiPackAddOn.ErrorText = string.Empty;
            _aiPackAddOn.RenewalText = aiPack?.RenewsAtUtc is DateTimeOffset renewal ? string.Format(Translator.WinoAccount_Management_AiPackRenews, renewal.LocalDateTime) : string.Empty;
            HasIntelligenceAccess = entitlement.CanAccessSurfaces;
            ApplyAiPackBillingTexts(aiPack);
            if (snapshot.Consent is not null) ApplyIntelligenceConsent(snapshot.Consent);
            var mailboxItems = localAccounts.Select(account => CreateLocalIntelligenceMailboxItem(account, processedCounts)).ToArray();
            ApplyIntelligenceMailboxes(mailboxItems);
            ApplyIntelligenceUsage(usage);
            IntelligenceResetText = usage?.ResetsAtUtc is DateTimeOffset reset ? string.Format(Translator.WinoAccount_Management_IntelligenceResets, reset.LocalDateTime) : string.Empty;
            IntelligenceMailboxesSummary = DescribeBriefingMailboxes(mailboxItems);
            MailClassificationSummary = DescribeMailClassification(mailboxItems);
            IntelligenceLastUpdatedText = snapshot.LastSuccessfulRefreshUtc is DateTimeOffset updated ? updated.LocalDateTime.ToString("g") : string.Empty;
            IntelligenceRefreshError = string.IsNullOrWhiteSpace(refreshError) ? string.Empty : string.Format(
                Translator.WinoIntelligence_CachedRefreshFailed,
                string.IsNullOrWhiteSpace(IntelligenceLastUpdatedText) ? Translator.GeneralTitle_Info : IntelligenceLastUpdatedText);
            ApplySubtitleTexts();
            PurchaseAddOnCommand.NotifyCanExecuteChanged();
        });
    }

    private async Task ApplyAccountStateAsync(Wino.Core.Domain.Entities.Shared.WinoAccount? account, WinoAccountSession? session = null)
    {
        await ApplySessionUIAsync(session, () =>
        {
            IsSignedIn = account != null;
            AccountEmail = account?.Email ?? string.Empty;
            ApplyProfileEditor(account, session);
        });
        if (account is not null)
        {
            var avatarPath = await _profileService.GetAvatarPathAsync(account.Id, account.AvatarRevision).ConfigureAwait(false);
            await ApplySessionUIAsync(session, () =>
            {
                if (_profileAccountId == account.Id && _avatarRevision == account.AvatarRevision)
                    AccountAvatarPath = avatarPath;
            });
        }
    }

    private Task ApplySessionUIAsync(WinoAccountSession? session, Action action)
        => _sessions is null ? ExecuteUIThread(action)
            : session is null ? Task.CompletedTask
            : _sessions.CommitAsync(session, () => ExecuteUIThread(action));

    private async Task ResetStateAsync()
    {
        await ExecuteUIThread(() =>
        {
            IsSignedIn = false;
            _entitlementState = WinoIntelligenceEntitlementState.SignedOut;
            _entitlementSource = WinoIntelligenceSource.Personal;
            PurchaseStatusMessage = string.Empty;
            AccountEmail = string.Empty;
            ApplyProfileEditor(null);
            IsCheckoutInProgress = false;
            _storeRedeemCandidate = null;
            ShowStoreRedeemCard = false;
            PurchaseAddOnCommand.NotifyCanExecuteChanged();
        });

        await ResetAddOnStatesAsync().ConfigureAwait(false);
        await ResetIntelligenceDataAsync().ConfigureAwait(false);
        // Store purchases count without a Wino Account, so the signed-out plan is loaded too.
        await RefreshPlanAsync().ConfigureAwait(false);
    }

    private WinoAddOnItemViewModel CreateAddOnItem(WinoAddOnProductType productType)
    {
        return new WinoAddOnItemViewModel(productType)
        {
            PurchaseCommand = PurchaseAddOnCommand,
            RenewalText = string.Empty
        };
    }

    private async Task ResetAddOnStatesAsync()
    {
        await ExecuteUIThread(() =>
        {
            ResetAddOnItem(_aiPackAddOn);
            ResetAddOnItem(_plusAddOn);
            ResetAddOnItem(_proAddOn);
            ResetAddOnItem(_proUpgradeAddOn);
            AiPackBillingPeriodText = string.Empty;
            AiPackRenewalOrCancellationText = string.Empty;
            _aiPackBilling = null;
            ApplySubtitleTexts();
            PurchaseAddOnCommand.NotifyCanExecuteChanged();
        });
    }

    private void ApplyAccountUsage(int mailAccountCount, bool hasUnlimitedAccounts)
    {
        AccountUsageText = hasUnlimitedAccounts
            ? string.Format(Translator.WinoAccount_Management_AccountUsageUnlimited, mailAccountCount)
            : string.Format(Translator.WinoAccount_Management_AccountUsage, mailAccountCount, Constants.FreeAccountLimit);

        // A full meter reads as "no headroom left", which is exactly wrong once the limit is lifted.
        AccountUsagePercentage = hasUnlimitedAccounts
            ? 0
            : Math.Min(100d, mailAccountCount * 100d / Constants.FreeAccountLimit);
    }

    private void ApplyAiPackBillingTexts(AiPackBillingStatusDto? aiPack)
    {
        AiPackBillingPeriodText = aiPack?.CurrentPeriodStartUtc is DateTimeOffset periodStart &&
                                  aiPack.CurrentPeriodEndUtc is DateTimeOffset periodEnd
            ? string.Format(Translator.WinoAccount_Management_AiPackBillingPeriodValue,
                            periodStart.LocalDateTime,
                            periodEnd.LocalDateTime)
            : string.Empty;

        if (aiPack?.CancelAtPeriodEnd == true && aiPack.CurrentPeriodEndUtc is DateTimeOffset cancelsAt)
        {
            AiPackRenewalOrCancellationText = string.Format(
                Translator.WinoAccount_Management_AiPackCancels,
                cancelsAt.LocalDateTime);
        }
        else
        {
            AiPackRenewalOrCancellationText = _aiPackAddOn.RenewalText;
        }
    }

    private void ApplySubtitleTexts()
    {
        // Price is deliberately absent everywhere in the app. Stripe Checkout is the only
        // place that can state it correctly for the customer's currency and locale.
        AiPackSubtitleText = _aiPackAddOn.IsPurchased
            ? Translator.WinoAccount_Management_AiPackOwnedSubtitle
            : Translator.WinoAccount_Management_AiPackUnownedSubtitle;

        ApplyPlanTexts();
        ApplySubscriptionTexts();
    }

    private async Task<WinoPlanSnapshot> LoadPlanAsync()
    {
        try
        {
            return await _billingService.GetPlanAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(LoadPlanAsync));
            return _plan;
        }
    }

    /// <summary>The billing status can confirm a purchase before the profile row is refreshed.</summary>
    private static WinoPlanSnapshot WithBilling(WinoPlanSnapshot plan, BillingStatusResultDto? billing)
        => billing is null ? plan : plan with
        {
            HasUnlimitedAccounts = plan.HasUnlimitedAccounts || billing.IsUnlimitedAccountsEnabled || billing.IsProEnabled,
            HasPro = plan.HasPro || billing.IsProEnabled
        };

    private async Task RefreshPlanAsync()
    {
        var plan = await LoadPlanAsync().ConfigureAwait(false);
        var mailAccountCount = (await _accountService.GetAccountsAsync().ConfigureAwait(false))?.Count ?? 0;
        await ExecuteUIThread(() => ApplyPlan(plan, mailAccountCount));
    }

    private void ApplyPlan(WinoPlanSnapshot plan, int mailAccountCount)
    {
        _plan = plan;
        _mailAccountCount = mailAccountCount;

        foreach (var addOn in new[] { _plusAddOn, _proAddOn, _proUpgradeAddOn })
        {
            addOn.IsLoading = false;
            addOn.ErrorText = string.Empty;
        }

        _plusAddOn.IsPurchased = plan.HasUnlimitedAccounts;
        _proAddOn.IsPurchased = plan.HasPro;
        _proUpgradeAddOn.IsPurchased = plan.HasPro;

        ApplyAccountUsage(mailAccountCount, plan.HasUnlimitedAccounts);
        ApplyPlanTexts();
        PurchaseAddOnCommand.NotifyCanExecuteChanged();
    }

    private void ApplyPlanTexts()
    {
        var plan = _plan;
        IsPlanFromOrganization = plan.IsUnlimitedAccountsFromOrganization || plan.IsProFromOrganization;
        CanUpgradeToPro = plan.CanUpgradeToPro;
        CurrentPlan = plan.Plan;

        var planName = plan.Plan switch
        {
            WinoPlan.Pro => Translator.WinoAddOn_PRO_Name,
            WinoPlan.Plus => Translator.WinoAddOn_PLUS_Name,
            _ => Translator.WinoPlan_Free
        };
        PlanText = plan.Plan == WinoPlan.Free
            ? string.Format(Translator.WinoPlan_CurrentFree, _mailAccountCount, Constants.FreeAccountLimit)
            : IsPlanFromOrganization && !string.IsNullOrEmpty(plan.OrganizationPlanName)
                ? string.Format(Translator.WinoPlan_CurrentIncluded, planName, plan.OrganizationPlanName)
                : planName;

        var seatText = string.Format(Translator.WinoPlan_IncludedWithSeat, plan.OrganizationPlanName);
        PlusSubtitleText = plan.IsUnlimitedAccountsFromOrganization ? seatText
            : plan.HasPro ? Translator.WinoPlan_PlusIncludedWithPro
            : plan.HasUnlimitedAccounts ? Translator.WinoPlan_PlusOwnedSubtitle
            : string.Format(Translator.WinoPlan_PlusUnownedSubtitle, Constants.FreeAccountLimit);
        ProSubtitleText = plan.IsProFromOrganization ? seatText
            : plan.HasPro ? Translator.WinoPlan_ProOwnedSubtitle
            : plan.CanUpgradeToPro ? Translator.WinoPlan_ProUpgradeSubtitle
            : Translator.WinoPlan_ProUnownedSubtitle;
        UnlimitedAccountsSubtitleText = PlusSubtitleText;

        var canSell = IsPurchaseAvailable && ShowsPurchaseOffers && !IsPlanFromOrganization;
        ShowPlusPurchase = canSell && !plan.HasUnlimitedAccounts && !_plusAddOn.IsLoading;
        ShowProPurchase = canSell && !plan.HasPro && !plan.CanUpgradeToPro && !_proAddOn.IsLoading;
        ShowProUpgrade = canSell && plan.CanUpgradeToPro && !_proUpgradeAddOn.IsLoading;
        ShowPlusOwned = plan.HasUnlimitedAccounts && !_plusAddOn.IsLoading;
        ShowProOwned = plan.HasPro && !_proAddOn.IsLoading;
    }

    private static string GetProductName(WinoAddOnProductType productType)
        => productType switch
        {
            WinoAddOnProductType.PLUS => Translator.WinoAddOn_PLUS_Name,
            WinoAddOnProductType.PRO => Translator.WinoAddOn_PRO_Name,
            WinoAddOnProductType.PLUS_UPGRADE => Translator.WinoAddOn_PLUS_UPGRADE_Name,
            WinoAddOnProductType.UNLIMITED_ACCOUNTS => Translator.WinoAddOn_UNLIMITED_ACCOUNTS_Name,
            _ => Translator.WinoAddOn_AI_PACK_Name
        };

    /// <summary>The organization pays for the user's Wino Intelligence; nothing here is the user's to buy or manage.</summary>
    private bool IsProvidedByOrganization => _entitlementSource == WinoIntelligenceSource.Organization;

    private void ApplySubscriptionTexts()
    {
        var aiPack = _aiPackBilling;
        var isActive = _aiPackAddOn.IsPurchased;
        var isEnded = !isActive && _entitlementState == WinoIntelligenceEntitlementState.Expired;
        var endedAt = aiPack?.CurrentPeriodEndUtc;
        var fromOrganization = isActive && IsProvidedByOrganization;
        var organizationName = _organizationPolicy?.Current.OrganizationName;
        var quotaExhausted = _entitlementState == WinoIntelligenceEntitlementState.QuotaExhausted;
        var limitReason = fromOrganization ? _snapshotService?.CurrentEntitlement.OrganizationLimitReason : null;

        IsAiPackEnded = isEnded;
        IsAiPackNotActive = !isActive && !isEnded && !_aiPackAddOn.IsLoading;

        AiPackStatusText = _aiPackAddOn.IsLoading ? Translator.WinoAccount_Management_AiPackCheckingSubtitle
            : fromOrganization ? OrganizationIntelligenceTexts.IncludedWith(organizationName)
            : isActive ? DescribeActiveSubscription(aiPack)
            : isEnded && endedAt is DateTimeOffset ended ? string.Format(Translator.WinoAccount_Management_AiPackEndedSubtitle, ended.LocalDateTime)
            : Translator.WinoAccount_Management_AiPackNotActiveSubtitle;

        SubscriptionEndedText = isEnded && endedAt is DateTimeOffset endedOn
            ? string.Format(Translator.WinoIntelligence_SubscriptionEndedInfo, endedOn.LocalDateTime)
            : string.Empty;

        SubscriptionRenewalLine = fromOrganization ? DescribeOrganizationLine(organizationName)
            : isActive ? DescribeRenewalLine(aiPack)
            : string.Empty;

        var exhaustedNames = IntelligenceUsageItems.Where(item => item.IsExhausted).Select(item => item.DisplayName).ToArray();
        var resetsAt = _usageResetsAtUtc ?? aiPack?.CurrentPeriodEndUtc;
        ExhaustedBucketsText = fromOrganization
            ? exhaustedNames.Length > 0 || quotaExhausted || limitReason is not null
                ? OrganizationIntelligenceTexts.AllowanceUsedUp(_organizationPolicy?.Current.IntelligenceAllowanceResetsUtc ?? _usageResetsAtUtc)
                : string.Empty
            : isActive && exhaustedNames.Length > 0 && resetsAt is DateTimeOffset resets
                ? string.Format(Translator.WinoIntelligence_QuotaExhaustedInfo, string.Join(", ", exhaustedNames), resets.LocalDateTime)
                : string.Empty;
        HasExhaustedBuckets = !string.IsNullOrEmpty(ExhaustedBucketsText);

        IsLimitReached = isActive &&
            (exhaustedNames.Length > 0 || quotaExhausted || limitReason is not null);

        CanManageSubscription = isActive &&
            !IsProvidedByOrganization &&
            _platformCapabilities.Purchases &&
            !_platformCapabilities.AppleAppStore &&
            !string.Equals(aiPack?.Source, AiPackBillingSources.AppStore, StringComparison.OrdinalIgnoreCase);

        var hasUnusedPersonalPack = fromOrganization && _organizationPolicy?.Current.HasUnusedPersonalPack == true;
        UnusedPersonalPackText = hasUnusedPersonalPack ? OrganizationIntelligenceTexts.PersonalPackNotUsed(organizationName) : string.Empty;
        var personalPackSource = hasUnusedPersonalPack ? _organizationPolicy?.Current.UnusedPersonalPackSource : null;
        CanManagePersonalSubscription = hasUnusedPersonalPack &&
            !OrganizationIntelligenceTexts.IsAppStorePack(personalPackSource) &&
            _platformCapabilities.Purchases &&
            !_platformCapabilities.AppleAppStore;
        UnusedPersonalPackHint = hasUnusedPersonalPack
            ? OrganizationIntelligenceTexts.PersonalPackManageHint(personalPackSource, CanManagePersonalSubscription, _platformCapabilities.AppleAppStore)
            : string.Empty;

        var assistantUsage = IntelligenceUsageItems.FirstOrDefault(item => item.Bucket == IntelligenceUsage.AssistantBucket);
        var voiceUsage = IntelligenceUsageItems.FirstOrDefault(item => item.Bucket == IntelligenceUsage.VoiceBucket);
        var assistantUsageLine = DescribeAssistantUsage(assistantUsage, voiceUsage);
        VoiceUsageText = assistantUsageLine ?? Translator.WinoIntelligence_Voice_Description;
        AssistantHomeDescription = assistantUsageLine is null
            ? Translator.WinoIntelligence_Home_AssistantDescription
            : $"{Translator.WinoIntelligence_Home_AssistantDescription} {assistantUsageLine}.";

        ApplyOfferPerks();
        ApplyCtaTexts();
    }

    public static string? DescribeAssistantUsage(IntelligenceUsageItem? assistantUsage, IntelligenceUsageItem? voiceUsage)
        => (assistantUsage, voiceUsage) switch
        {
            ({ } requests, { } spoken) => string.Format(Translator.WinoIntelligence_Voice_UsageDescription, requests.Used, requests.Limit, spoken.Used, spoken.Limit),
            ({ } requests, null) => string.Format(Translator.WinoIntelligence_Voice_RequestsDescription, requests.Used, requests.Limit),
            (null, { } spoken) => string.Format(Translator.WinoIntelligence_Voice_SpokenDescription, spoken.Used, spoken.Limit),
            _ => null
        };

    private static string DescribeActiveSubscription(AiPackBillingStatusDto? aiPack)
    {
        if (aiPack?.CancelAtPeriodEnd == true && aiPack.CurrentPeriodEndUtc is DateTimeOffset cancelsAt)
            return string.Format(Translator.WinoAccount_Management_AiPackCancelsSubtitle, cancelsAt.LocalDateTime);

        return aiPack?.RenewsAtUtc is DateTimeOffset renewsAt
            ? string.Format(Translator.WinoAccount_Management_AiPackActiveSubtitle, renewsAt.LocalDateTime)
            : Translator.WinoAccount_Management_AiPackActiveNoDateSubtitle;
    }

    private string DescribeOrganizationLine(string? organizationName)
    {
        var providedBy = OrganizationIntelligenceTexts.ProvidedBy(organizationName);
        return string.IsNullOrEmpty(IntelligenceResetText) ? providedBy : $"{providedBy} · {IntelligenceResetText}";
    }

    private string DescribeRenewalLine(AiPackBillingStatusDto? aiPack)
    {
        if (aiPack?.CancelAtPeriodEnd == true && aiPack.CurrentPeriodEndUtc is DateTimeOffset cancelsAt)
            return string.Format(Translator.WinoIntelligence_CancelsAndUsageUntilThen, cancelsAt.LocalDateTime);

        if (aiPack?.RenewsAtUtc is not DateTimeOffset renewsAt)
            return IntelligenceResetText;

        if (_usageResetsAtUtc is not DateTimeOffset resetsAt || resetsAt.LocalDateTime.Date == renewsAt.LocalDateTime.Date)
            return string.Format(Translator.WinoIntelligence_RenewalAndResetSameDay, renewsAt.LocalDateTime);

        return string.Format(Translator.WinoIntelligence_RenewalAndResetDifferentDays, renewsAt.LocalDateTime, resetsAt.LocalDateTime);
    }

    private void ApplyOfferPerks()
    {
        var perks = IntelligenceOfferCatalog.CreatePerks()
            .Where(perk => perk.Bucket != IntelligenceUsage.AssistantBucket)
            .ToArray();
        for (var index = 0; index < perks.Length; index++)
        {
            var perk = perks[index];
            var usage = string.IsNullOrEmpty(perk.Bucket)
                ? null
                : IntelligenceUsageItems.FirstOrDefault(item => item.Bucket == perk.Bucket);

            if (usage is not null)
                perks[index] = perk with { TrailingText = usage.Value };
        }

        if (OfferPerks.Count != perks.Length)
        {
            OfferPerks.Clear();
            foreach (var perk in perks)
                OfferPerks.Add(perk);

            return;
        }

        for (var index = 0; index < perks.Length; index++)
        {
            if (OfferPerks[index] != perks[index])
                OfferPerks[index] = perks[index];
        }
    }

    private void ApplyCtaTexts()
    {
        IntelligenceCtaTitle = IsSignedIn
            ? string.Format(Translator.WinoIntelligence_Cta_SignedIn_Title, AccountEmail)
            : Translator.WinoIntelligence_Cta_SignedOut_Title;

        IntelligenceCtaButtonText = IsAiPackEnded
            ? Translator.WinoIntelligence_Cta_Renew
            : Translator.WinoAccount_Management_AiPackGetButton;

        HeroSubscribeButtonText = IsAiPackEnded
            ? Translator.WinoIntelligence_Cta_Renew
            : Translator.WinoIntelligence_Hero_Subscribe;

        IntelligenceHeroTermsText = IsSignedIn
            ? string.Format(Translator.WinoIntelligence_Hero_SignedInTerms, AccountEmail)
            : Translator.WinoIntelligence_Hero_SignedOutTerms;
    }

    private static void ResetAddOnItem(WinoAddOnItemViewModel addOn)
    {
        addOn.IsLoading = true;
        addOn.IsPurchased = false;
        addOn.IsPurchaseInProgress = false;
        addOn.ErrorText = string.Empty;
        addOn.RenewalText = string.Empty;
    }

    private static bool IsAccessTokenExpired(WinoAccount account)
        => string.IsNullOrWhiteSpace(account.AccessToken) || account.AccessTokenExpiresAtUtc <= DateTime.UtcNow;

    private async Task LoadAddOnsAsync(WinoAccount? account)
    {
        ApiEnvelope<BillingStatusResultDto>? response = null;
        var hasIntelligenceAccess = false;
        try
        {
            if (account != null)
            {
                response = await _billingService.GetStatusAsync().ConfigureAwait(false);
            }

            var plan = WithBilling(await LoadPlanAsync().ConfigureAwait(false), response?.Result);
            var mailAccountCount = (await _accountService.GetAccountsAsync().ConfigureAwait(false))?.Count ?? 0;

            await ExecuteUIThread(() =>
            {
                ApplyPlan(plan, mailAccountCount);

                var aiPack = response?.Result?.AiPack;
                var entitlement = account is not null && response?.IsSuccess == true && response.Result is not null
                    ? WinoIntelligenceEntitlementSnapshot.Evaluate(
                        account.Id,
                        response.Result,
                        usage: null,
                        DateTimeOffset.UtcNow,
                        isFreshBilling: true)
                    : WinoIntelligenceEntitlementSnapshot.SignedOut(DateTimeOffset.UtcNow);
                _entitlementState = entitlement.State;
                _entitlementSource = entitlement.Source;
                _aiPackBilling = aiPack;
                _aiPackAddOn.IsPurchased = entitlement.CanAccessSurfaces;
                hasIntelligenceAccess = _aiPackAddOn.IsPurchased;
                HasIntelligenceAccess = hasIntelligenceAccess;
                _aiPackAddOn.ErrorText = account != null && (response == null || !response.IsSuccess || response.Result == null)
                    ? Translator.WinoAccount_Management_AddOnLoadFailed
                    : string.Empty;
                _aiPackAddOn.RenewalText = aiPack?.RenewsAtUtc is DateTimeOffset renewalDateUtc
                    ? string.Format(Translator.WinoAccount_Management_AiPackRenews, renewalDateUtc.LocalDateTime)
                    : string.Empty;
                _aiPackAddOn.IsLoading = false;

                ApplyAiPackBillingTexts(aiPack);
                ApplySubtitleTexts();
                PurchaseAddOnCommand.NotifyCanExecuteChanged();
            });

            if (account is not null && response?.IsSuccess == true && response.Result is not null)
            {
                Messenger.Send(new WinoIntelligenceEntitlementChanged(
                    WinoIntelligenceEntitlementSnapshot.Evaluate(
                        account.Id,
                        response.Result,
                        usage: null,
                        DateTimeOffset.UtcNow,
                        isFreshBilling: true)));
                Messenger.Send(new WinoIntelligenceAccessChanged());
            }

            if (account != null)
            {
                await LoadIntelligenceDataAsync().ConfigureAwait(false);
            }
            else
            {
                await ResetIntelligenceDataAsync().ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            await ExecuteUIThread(() =>
            {
                _aiPackAddOn.ErrorText = Translator.WinoAccount_Management_AddOnLoadFailed;
                _plusAddOn.ErrorText = Translator.WinoAccount_Management_AddOnLoadFailed;
                _proAddOn.ErrorText = Translator.WinoAccount_Management_AddOnLoadFailed;
            });
        }
        finally
        {
            await ExecuteUIThread(() =>
            {
                _aiPackAddOn.IsLoading = false;
                _plusAddOn.IsLoading = false;
                _proAddOn.IsLoading = false;
                _proUpgradeAddOn.IsLoading = false;
                ApplyPlanTexts();
                PurchaseAddOnCommand.NotifyCanExecuteChanged();
            });
        }
    }

    private async Task LoadIntelligenceDataAsync()
    {
        IntelligenceConsentDto? consent = null;
        var consentError = string.Empty;
        try
        {
            consent = await _apiClient.GetIntelligenceConsentAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            consentError = WinoAccountApiErrorTranslator.Translate(exception.Message);
        }

        if (consent != null)
            await ExecuteUIThread(() => ApplyIntelligenceConsent(consent));

        ApiEnvelope<AiUsageStatusDto>? usageResponse = null;
        try
        {
            usageResponse = await _apiClient.GetAiUsageAsync().ConfigureAwait(false);
        }
        catch
        {
            // Mailbox intelligence remains useful when only the period-usage endpoint is unavailable.
        }

        var localAccounts = await _accountService.GetAccountsAsync().ConfigureAwait(false) ?? [];
        // Intelligence is device-local, so the list comes from the accounts on this device
        // rather than from a server mailbox registry.
        var mailboxError = string.Empty;
        var processedCounts = await LoadProcessedMessageCountsAsync(localAccounts).ConfigureAwait(false);
        var mailboxItems = localAccounts.Select(account => CreateLocalIntelligenceMailboxItem(account, processedCounts)).ToArray();

        var usage = usageResponse?.IsSuccess == true ? usageResponse.Result : null;
        await ExecuteUIThread(() =>
        {
            ApplyIntelligenceMailboxes(mailboxItems);
            ApplyIntelligenceUsage(usage);
            IntelligenceResetText = usage?.ResetsAtUtc is DateTimeOffset resetsAtUtc
                ? string.Format(Translator.WinoAccount_Management_IntelligenceResets, resetsAtUtc.LocalDateTime)
                : string.Empty;
            IntelligenceMailboxesSummary = DescribeBriefingMailboxes(mailboxItems);
            MailClassificationSummary = DescribeMailClassification(mailboxItems);
            IntelligenceDataError = mailboxError;
            ApplySubscriptionTexts();
            if (consent != null)
                ApplyIntelligenceConsent(consent);
            else
            {
                IsConsentGranted = false;
                IntelligenceConsentStatusText = Translator.WinoAccount_IntelligenceConsentNotGranted;
            }
            ConsentErrorMessage = consentError;
        });
    }

    /// <summary>
    /// Reads each account's processed-message count from the device's intelligence database,
    /// the same number the per-mailbox management page shows. The item summaries bind OneTime,
    /// so the counts must be known before the items are created.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, int>> LoadProcessedMessageCountsAsync(
        IReadOnlyCollection<Wino.Core.Domain.Entities.Shared.MailAccount> accounts)
    {
        var counts = new Dictionary<Guid, int>();
        foreach (var account in accounts)
        {
            try
            {
                var state = await _semanticIndexCoordinator.GetStateAsync(account.Id).ConfigureAwait(false);
                counts[account.Id] = state?.ProcessedMessageCount ?? 0;
            }
            catch (Exception exception)
            {
                // One unreadable mailbox must not blank the whole list.
                _logger?.CaptureException(exception, nameof(LoadProcessedMessageCountsAsync));
            }
        }

        return counts;
    }

    private static string DescribeLocalIntelligence(int processedMessageCount)
        => processedMessageCount > 0
            ? string.Format(Translator.SemanticIndex_IndexedCount, processedMessageCount)
            : Translator.WinoIntelligence_Classification_NoneYet;

    private IntelligenceMailboxData CreateLocalIntelligenceMailboxItem(
        Wino.Core.Domain.Entities.Shared.MailAccount account,
        IReadOnlyDictionary<Guid, int> processedCounts)
        => new()
        {
            MailboxId = account.Id,
            Address = account.Address,
            ProviderType = account.ProviderType,
            SpecialProvider = account.SpecialImapProvider,
            LocalAccountId = account.Id,
            Account = account,
            HasServerIntelligence = false,
            IsEnabled = account.Preferences?.IsSemanticIndexingEnabled == true,
            CanToggle = account.Preferences?.IsSemanticIndexingEnabled == true ||
                        HasIntelligenceAccess && IsConsentGranted,
            StorageSizeBytes = 0,
            IntelligenceSummary = DescribeLocalIntelligence(processedCounts.GetValueOrDefault(account.Id)),
            ManageCommand = ManageIntelligenceMailboxCommand,
            DeleteCommand = DeleteIntelligenceCommand,
            ToggleEnabledCommand = ToggleIntelligenceMailboxCommand,
            OpenCommand = OpenMailClassificationAccountCommand,
            IsInDailyBriefing = account.Preferences?.IsDailyBriefingEnabled ?? true,
        };

    /// <summary>
    /// Renders one usage response: every monthly bucket, with the intelligence bucket as the headline.
    /// </summary>
    private void ApplyIntelligenceUsage(AiUsageStatusDto? usage)
    {
        _usage = usage;
        var items = IntelligenceUsage.Describe(usage);

        IntelligenceUsageItems.Clear();
        foreach (var item in items)
        {
            IntelligenceUsageItems.Add(item);
        }

        IsIntelligenceUsageAvailable = items.Count > 0;
        _usageResetsAtUtc = usage?.ResetsAtUtc;

        var headline = IntelligenceUsage.Headline(usage);
        IntelligenceUsagePercentage = headline?.Percentage ?? 0;
        IntelligenceIncludedText = headline is null
            ? string.Empty
            : string.Format(Translator.WinoAccount_Management_IncludedMessagesValue, headline.Limit);
        IntelligenceUsageSummary = headline is null
            ? Translator.WinoAccount_Management_IntelligenceUsageUnavailable
            : string.Format(
                Translator.WinoAccount_Management_IntelligenceUsageSummary, headline.Used, headline.Remaining);
    }

    private Task ResetIntelligenceDataAsync() => ExecuteUIThread(() =>
    {
        HasIntelligenceAccess = false;
        ApplyIntelligenceUsage(null);
        IntelligenceUsageSummary = string.Empty;
        IntelligenceResetText = string.Empty;
        IntelligenceMailboxesSummary = string.Empty;
        MailClassificationSummary = string.Empty;
        IntelligenceConsentStatusText = string.Empty;
        IsConsentGranted = false;
        IsConsentBusy = false;
        ConsentPolicyUri = null;
        ConsentDataDeletionStatus = IntelligenceDeletionStatuses.NotRequired;
        ConsentErrorMessage = string.Empty;
        IntelligenceDataError = string.Empty;
        ConsentAcceptedText = string.Empty;
        IntelligenceMailboxes.Clear();
    });

    private WinoIntelligenceEntitlementSnapshot ResolveEntitlement(WinoAccountIntelligenceSnapshot snapshot)
    {
        var current = _snapshotService?.CurrentEntitlement;
        if (current?.WinoAccountId == snapshot.WinoAccountId)
            return current;

        return WinoIntelligenceEntitlementSnapshot.Evaluate(
            snapshot.WinoAccountId,
            snapshot.Billing,
            snapshot.Usage,
            DateTimeOffset.UtcNow,
            isFreshBilling: false,
            snapshot.BillingUpdatedAtUtc);
    }

    private void ApplyEntitlement(WinoIntelligenceEntitlementSnapshot entitlement)
    {
        var canAccess = entitlement.CanAccessSurfaces;
        HasIntelligenceAccess = canAccess;
        _entitlementState = entitlement.State;
        _entitlementSource = entitlement.Source;
        _aiPackAddOn.IsPurchased = canAccess;
        if (_usage is not null) ApplyIntelligenceUsage(_usage);
        ApplySubtitleTexts();
        PurchaseAddOnCommand.NotifyCanExecuteChanged();
    }

    private void ApplyIntelligenceConsent(IntelligenceConsentDto consent)
    {
        _intelligencePolicyVersion = consent.CurrentPolicyVersion;
        OnPropertyChanged(nameof(IntelligencePolicyVersion));
        OnPropertyChanged(nameof(IntelligencePolicyVersionText));
        ConsentPolicyUri = Uri.TryCreate(consent.PrivacyPolicyUrl, UriKind.Absolute, out var uri) ? uri : null;
        IsConsentGranted = IsCurrentIntelligenceConsent(consent);
        ConsentDataDeletionStatus = consent.DataDeletionStatus;
        IntelligenceConsentStatusText = IsConsentGranted
            ? Translator.WinoAccount_IntelligenceConsentGranted
            : Translator.WinoAccount_IntelligenceConsentNotGranted;
        ConsentAcceptedText = IsConsentGranted && consent.AcceptedAtUtc is { } acceptedAt
            ? string.Format(Translator.WinoIntelligence_Policy_Accepted, acceptedAt.ToLocalTime())
            : Translator.WinoIntelligence_Policy_NotAccepted;
    }

    private static bool IsCurrentIntelligenceConsent(IntelligenceConsentDto consent)
        => consent.Status == ConsentStatuses.Active &&
           consent.AcceptedPolicyVersion == consent.CurrentPolicyVersion;

    private static string DescribeMailClassification(IReadOnlyCollection<IntelligenceMailboxData> mailboxes)
        => string.Format(
            Translator.WinoIntelligence_MailClassification_Summary,
            mailboxes.Count(mailbox => mailbox.IsEnabled),
            mailboxes.Count);

    private static string DescribeBriefingMailboxes(IReadOnlyCollection<IntelligenceMailboxData> mailboxes)
        => string.Format(
            Translator.WinoAccount_Management_BriefingMailboxesSummary,
            mailboxes.Count(mailbox => mailbox.IsEnabled),
            mailboxes.Count);

    private sealed partial class IntelligenceMailboxData : WinoIntelligenceMailboxItemViewModel
    {
        public required long StorageSizeBytes { get; init; }
    }

}

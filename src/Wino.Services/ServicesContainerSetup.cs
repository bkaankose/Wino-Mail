using System;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Services.PushRelay;
using Wino.Core.Domain.Intelligence.Keys;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Services.CalDav;
using Wino.Services.CardDav;
using Wino.Services.Dav;
using Wino.Services.Exchange;
using Wino.Services.Security;
using Wino.AI;
using Wino.Services.DeviceAi;
using Wino.Services.LocalAi;
using Wino.Services.Activation;
using Wino.Services.Interfaces;
using Wino.Mail.Contracts.Envelope;
using Wino.Services.ContentProcessing;

namespace Wino.Services;

public static class ServicesContainerSetup
{
    public static void RegisterSharedServices(this IServiceCollection services)
    {
        // MimeKit's net8+ build does not register legacy code pages itself. Without them it decodes iso-8859-2,
        // windows-1250 and similar charsets as Latin-1, so every head needs the provider before parsing mail.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        services.AddSingleton<Wino.Core.Domain.Models.MailItem.DraftUpdateRegistry>();
        // The apps share the process-wide messenger with their heads; Wino.Hosting replaces it with one per host.
        services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);
        services.AddSingleton<IUIMessageSender, MessengerUIMessageSender>();
        services.AddSingleton<ITranslationService, TranslationService>();
        services.AddSingleton<IMailContentProjector, MailContentProjector>();
        services.AddSingleton<IDatabaseService, DatabaseService>();
        services.AddSingleton<IMainDatabaseMailReader, MainDatabaseMailReader>();

        services.AddSingleton<IApplicationConfiguration, ApplicationConfiguration>();
        services.AddSingleton<IWinoTelemetryContextProvider, WinoTelemetryContextProvider>();
        services.AddSingleton<IWinoLogger, WinoLogger>();
        services.AddSingleton<INotificationPolicyService, NotificationPolicyService>();
        // Every head registers an IAppLockPlatform; the lock stays off where that platform is not available.
        services.AddSingleton<IAppLockService, AppLockService>();
        services.AddSingleton<IActivationStateService, ActivationStateService>();
        services.AddSingleton<IMailUnsubscribeReader, MailUnsubscribeReader>();
        services.AddSingleton<IMailAttachmentIndexService, MailAttachmentIndexService>();
        services.AddSingleton<IMimeFileService, MimeFileService>();
        services.AddSingleton<IOpenPgpService, Security.OpenPgp.OpenPgpService>();
        services.AddTransient<IPersonHubStore, PersonHubStore>();
        services.AddTransient<IMimeBackfillStore, MimeBackfillStore>();
        services.AddSingleton<MimeBackfillStateStore>();
        services.AddSingleton<WinoAiServices>();
        services.AddSingleton(provider => provider.GetRequiredService<WinoAiServices>().Get<IAiRuntime>());
        services.AddSingleton(provider => provider.GetRequiredService<WinoAiServices>().Get<ITextAnalyzer>());
        services.AddSingleton(provider => provider.GetRequiredService<WinoAiServices>().Get<IMailAnalyzer>());
        services.AddSingleton(provider => provider.GetRequiredService<WinoAiServices>().Get<IContentTypeClassifier>());
        services.AddSingleton<ILocalAiRuntimeState, WinoAiRuntimeState>();
        services.AddSingleton<ILocalAiEntitlement, ProLocalAiEntitlement>();
        services.AddSingleton<ILocalAiAvailability, LocalAiAvailability>();
        services.AddSingleton<ILocalAiService, LocalAiService>();
        // Heads with an operating system text model register an IDeviceTextModel; without one the state is Unsupported.
        services.AddSingleton<IDeviceAiService, DeviceAiService>();
        services.AddSingleton<LocalMailAnalysisService>();
        services.AddSingleton<ILocalMailAnalysisService>(provider => provider.GetRequiredService<LocalMailAnalysisService>());
        services.AddSingleton<IStartupInitializer>(provider => provider.GetRequiredService<LocalMailAnalysisService>());
        // Lazy: the MIME store tells the analysis about saved mail, and the analysis reads the MIME store.
        services.AddSingleton<Func<ILocalMailAnalysisService>>(provider => () => provider.GetService<ILocalMailAnalysisService>());
        services.AddSingleton<IContentTypeDetectionService, ContentTypeDetectionService>();
        services.AddSingleton<IAttachmentFileService, AttachmentFileService>();
        services.AddSingleton<ICalendarIcsFileService, CalendarIcsFileService>();
        services.AddSingleton<IActivationFileImportService, ActivationFileImportService>();
        // A platform head that lists browsers registers its own IInstalledBrowserService, which wins over this one.
        services.TryAddSingleton<IInstalledBrowserService, UnsupportedInstalledBrowserService>();
        services.AddSingleton<ILinkBrowserService, LinkBrowserService>();
        // Needs the platform INotificationBuilder; each head starts it once its shell is running.
        services.AddSingleton<ICalendarReminderServer, CalendarReminderServer>();
        services.AddSingleton<ITaskReminderServer, TaskReminderServer>();

        services.AddTransient<ICalendarService, CalendarService>();
        services.AddTransient<IMailService, MailService>();
        services.AddSingleton<IMailSnoozeService, MailSnoozeService>();
        services.AddSingleton<IMailFollowUpService, MailFollowUpService>();
        services.AddSingleton<IScheduledSendService, ScheduledSendService>();
        services.AddSingleton<IIgnoredThreadService, IgnoredThreadService>();
        services.AddSingleton<IMailingListService, MailingListService>();
        services.AddSingleton<IMailingListScanner, MailingListScanner>();
        services.AddTransient<IPop3PersistenceService, Pop3PersistenceService>();
        services.AddTransient<IMailCategoryService, MailCategoryService>();
        services.AddTransient<IMailFilterService, MailFilterService>();
        services.AddTransient<IVirtualFolderService, VirtualFolderService>();
        services.AddTransient<IAccountProviderFeatureService, AccountProviderFeatureService>();
        services.AddTransient<ISentMailReceiptService, SentMailReceiptService>();
        services.AddTransient<IReadReceiptResponseService, ReadReceiptResponseService>();
        services.AddTransient<IFolderService, FolderService>();
        services.AddTransient<IUnreadBadgeService, UnreadBadgeService>();
        services.AddTransient<IAccountService, AccountService>();
        services.AddTransient<IServerCertificateTrustService, ServerCertificateTrustService>();
        services.AddTransient<IAccountOAuthProfileService, AccountOAuthProfileService>();
        // Lazy and optional: AccountService must not build the OAuth token graph, and heads without it still resolve.
        services.AddSingleton<Func<IOAuthTokenService>>(provider => () => provider.GetService<IOAuthTokenService>());
        services.AddTransient<IContactService, ContactService>();
        services.AddTransient<IContactQueryService>(provider => provider.GetRequiredService<IContactService>());
        services.AddTransient<IRecipientHistoryService, RecipientHistoryService>();
        services.AddTransient<IRemoteContentRuleStore, RemoteContentRuleStore>();
        services.AddSingleton<IRemoteContentSessionService, RemoteContentSessionService>();
        services.AddTransient<IRemoteContentPolicyService, RemoteContentPolicyService>();
        services.AddSingleton<ILinkSanitizer, LinkSanitizer>();
        services.AddTransient<IRecipientSuggestionService, RecipientSuggestionService>();
        services.AddSingleton<IItemLinkService, ItemLinkService>();
        services.AddTransient<ITaskService, TaskService>();
        services.AddTransient<ITaskQueryService>(provider => provider.GetRequiredService<ITaskService>());
        services.AddTransient<ISignatureService, SignatureService>();
        services.AddTransient<IEmailTemplateService, EmailTemplateService>();
        services.AddTransient<IContextMenuItemService, ContextMenuItemService>();
        services.AddSingleton<IKnownImapProviderCatalogLoader, KnownImapProviderCatalogLoader>();
        services.AddSingleton<IKnownImapProviderCatalog, EmbeddedKnownImapProviderCatalog>();
        services.AddTransient<ISpecialImapProviderConfigResolver, SpecialImapProviderConfigResolver>();
        services.AddSingleton<Wino.Core.Domain.Models.Accessibility.AccessibilityBehavior>();
        // Hosts without Accessibility mode keep these; Windows registers its own.
        services.TryAddSingleton<IScreenReaderDetector, Platform.NoScreenReaderSupport>();
        services.TryAddSingleton<IScreenReaderAnnouncer, Platform.NoScreenReaderSupport>();
        services.AddSingleton<IKeyboardShortcutService, KeyboardShortcutService>();
        services.AddSingleton<ICommandPaletteUsageService, CommandPaletteUsageService>();
        services.AddSingleton<IWinoAccountSessionService, WinoAccountSessionService>();
        services.AddSingleton<IWinoAccountApiClient, WinoAccountApiClient>();
        RegisterAssistantServices(services);
        services.AddSingleton<IIntelligenceBackend, CloudIntelligenceBackend>();
        services.AddSingleton<IWinoAccountProfileService, WinoAccountProfileService>();
        RegisterPushRelayServices(services);
        services.AddSingleton<IWinoBillingService, WinoBillingService>();
        services.AddSingleton<IWinoPendingCheckoutStore, WinoPendingCheckoutStore>();
        services.AddSingleton<IWinoPurchaseReconciliationService, WinoPurchaseReconciliationService>();
        services.AddSingleton<IWinoStorePurchaseRedeemService, WinoStorePurchaseRedeemService>();
        services.AddSingleton<IWinoAppStorePurchaseService, WinoAppStorePurchaseService>();
        services.AddSingleton<IWinoAccountIntelligenceSnapshotService, WinoAccountIntelligenceSnapshotService>();
        services.AddSingleton<ISettingsCatalog, SettingsCatalogService>();
        services.AddSingleton<ISemanticIndexJobRegistry, SemanticIndexJobRegistry>();
        services.AddSingleton<IIntelligenceMessageContextResolver, IntelligenceMessageContextResolver>();
        services.AddSingleton<IMailIntelligenceCoordinator, MailIntelligenceCoordinator>();
        services.AddSingleton<IIntelligenceSetupService, IntelligenceSetupService>();
        services.AddSingleton<MailIntelligenceEnvelopeBuilder>();
        services.AddSingleton<IWinoIntelligenceCoordinator, WinoIntelligenceCoordinator>();
        services.AddSingleton<ISmartSearchService, SmartSearch.SmartSearchService>();
        services.AddSingleton<IIntelligenceCoverageHandoff, IntelligenceCoverageHandoff>();
        services.AddSingleton<MailIntelligenceStore>();
        services.AddSingleton<IMailIntelligenceStore>(provider => provider.GetRequiredService<MailIntelligenceStore>());
        services.AddSingleton<IIntelligenceResultKeyRows>(provider => provider.GetRequiredService<MailIntelligenceStore>());
        services.AddSingleton<IntelligenceResultKeyPresence>();
        services.AddSingleton<IIntelligenceResultKeyStore, IntelligenceResultKeyStore>();
        services.AddSingleton<IntelligenceResultKeyLifecycle>();
        services.AddSingleton<IntelligenceTransportKeyProvider>();
        services.AddSingleton<Briefing.MailFlowClient>();
        services.AddSingleton<Briefing.BriefingOpenItemsService>();
        services.AddSingleton<IBriefingOpenItemsService>(provider => provider.GetRequiredService<Briefing.BriefingOpenItemsService>());
        services.AddSingleton<IMailFlowProcessor>(provider => provider.GetRequiredService<Briefing.BriefingOpenItemsService>());
        services.AddSingleton<IStartupInitializer>(provider => provider.GetRequiredService<Briefing.BriefingOpenItemsService>());
        services.AddSingleton<ILocalIntelligenceService, LocalIntelligenceService>();
        services.AddSingleton<IContentEnvelopeEncryptor>(_ =>
            new PemContentEnvelopeEncryptor(EmbeddedIntelligencePublicKeyProvider.Load()));
        services.AddSingleton<ISyncSnapshotKeyService, SyncSnapshotKeyService>();
        services.AddTransient<IWinoAccountDataSyncService, WinoAccountDataSyncService>();
        services.AddSingleton<IPictureStorageService, PictureStorageService>();
        services.AddSingleton<ICustomNotificationSoundService, CustomNotificationSoundService>();
        services.AddSingleton<IThumbnailService, ThumbnailService>();
        services.AddSingleton<IBrandIndicatorService, BrandIndicators.BrandIndicatorService>();
        services.AddSingleton<AccountProfilePictureMaintenance>();
        services.AddSingleton<AccountSenderPictureDirectory>();

        services.AddSingleton<IDavTransport>(provider => new DavTransport(provider.GetRequiredService<IServerCertificateTrustService>()));
        services.AddSingleton<IDavMultistatusReader, DavMultistatusReader>();
        services.AddSingleton<IDavResponseHandler, DavResponseHandler>();
        services.AddSingleton<IDavCredentialStore, DavCredentialStore>();
        services.AddSingleton<IExchangeTokenStore>(provider => new SecureItemExchangeTokenStore(
            provider.GetService<ISecureItemStore>() ?? new ProtectedFileSecureItemStore(
                System.IO.Path.Combine(provider.GetRequiredService<IApplicationConfiguration>().ApplicationDataFolderPath, "credentials", "exchange"),
                provider.GetRequiredService<ISecretProtector>())));
        services.AddTransient<IDavOAuthAuthenticationProvider, DavOAuthAuthenticationProvider>();
        services.AddSingleton<IVCardCodec, VCardCodec>();
        services.AddTransient<IContactVCardExporter, ContactVCardExporter>();
        services.AddTransient<ICardDavSynchronizationStore, CardDavSynchronizationStore>();
        services.AddTransient<ICardDavClient, CardDavClient>();
        services.AddTransient<ICalDavClient>(provider => new CalDavClient(
            provider.GetRequiredService<IDavTransport>(),
            provider.GetRequiredService<IDavResponseHandler>()));
        services.AddSingleton<ICalDavStateStore, CalDavStateStore>();
        services.AddTransient<ICalendarCapabilityService, CalendarCapabilityService>();
        services.AddSingleton<IWhatsNewService, WhatsNewService>();
        services.AddSingleton<IRelayIntroductionService>(provider => new PushRelay.RelayIntroductionService(
            provider.GetRequiredService<IPreferencesService>(),
            provider.GetRequiredService<IConfigurationService>(),
            provider.GetRequiredService<IAccountService>(),
            provider.GetRequiredService<IPlatformCapabilities>(),
            () => provider.GetRequiredService<IAppPolicyAcceptanceSyncService>()));
        services.AddSingleton<IAppPolicyAcceptanceSyncService>(provider => new PushRelay.AppPolicyAcceptanceSyncService(
            provider.GetRequiredService<IConfigurationService>(),
            provider.GetRequiredService<IWinoAccountProfileService>(),
            provider.GetRequiredService<IWinoAccountApiClient>(),
            provider.GetService<IPushRelayDeviceInfo>(),
            provider.GetService<IMessenger>()));

        // One owner for sync mode, per-account live coverage, intervals, catch-ups and relay retries. It is also the
        // IRelayHealth the shell binds; the socket coordinator stays the raw input underneath it.
        services.AddSingleton(provider => new Synchronization.TaskQuotaGate(
            provider.GetRequiredService<IMailProviderRegistry>(),
            provider.GetRequiredService<ITaskService>()));
        services.AddSingleton<ISyncCoordinator>(provider => new Synchronization.SyncCoordinator(
            provider.GetRequiredService<IPreferencesService>(),
            provider.GetRequiredService<IPlatformCapabilities>(),
            provider.GetRequiredService<IAccountService>(),
            provider.GetRequiredService<IPushRelayRegistrationService>(),
            provider.GetRequiredService<ISynchronizationManager>(),
            provider.GetRequiredService<IMessenger>(),
            provider.GetRequiredService<Synchronization.TaskQuotaGate>(),
            provider.GetRequiredService<IMailProviderRegistry>(),
            provider.GetService<IRelayIntroductionService>(),
            provider.GetService<IRelaySocketCoordinator>()));
        services.AddSingleton<IRelayHealth>(provider => provider.GetRequiredService<ISyncCoordinator>());
    }

    /// <summary>
    /// Wino Assistant: the capture transport (the interpret socket), the Wino Agent Runtime's ports (plan section 4.3)
    /// and the runtime host that owns the brain and its sync. The runtime never executes; <c>Wino.Core</c> registers
    /// the plan executor.
    /// </summary>
    private static void RegisterAssistantServices(IServiceCollection services)
    {
        services.AddSingleton<IAssistantCommandService, Assistant.AssistantCommandService>();
        services.AddSingleton<Assistant.AssistantReadingClient>();
        services.AddSingleton<Wino.Agent.Runtime.Ports.IReadingClient>(provider => provider.GetRequiredService<Assistant.AssistantReadingClient>());
        services.AddSingleton<Wino.Agent.Runtime.Ports.IAgentDomainQueries, Assistant.AgentDomainQueries>();
        services.AddSingleton<Wino.Agent.Runtime.Ports.IAgentBrainStorage>(provider => new Assistant.AgentBrainStorage(
            provider.GetRequiredService<IApplicationConfiguration>(), provider.GetService<ISecureItemStore>(), provider.GetService<ISecretProtector>()));
        services.AddSingleton<Wino.Agent.Runtime.Ports.IAgentClock, Assistant.AgentClock>();
        services.AddSingleton<Wino.Agent.Runtime.Ports.IBrainSyncTransport, Assistant.AgentBrainSyncTransport>();
        services.AddSingleton<Assistant.AgentPrompterRelay>();
        services.AddSingleton<Assistant.IAgentRuntimeHost, Assistant.AgentRuntimeHost>();
        services.AddSingleton<Wino.Agent.Runtime.IAgentRuntime>(provider => provider.GetRequiredService<Assistant.IAgentRuntimeHost>().Runtime);
    }

    /// <summary>
    /// Live notifications through WinoRelay. The platform adapters (<see cref="IPushRelayDeviceIdentityStore"/>,
    /// <see cref="IPushRelayDeviceInfo"/>, <see cref="IPushTokenProvider"/>) come from the heads and are optional:
    /// without them the registration service reports <c>UnsupportedPlatform</c> and sends nothing.
    /// </summary>
    private static void RegisterPushRelayServices(IServiceCollection services)
    {
        services.AddSingleton<IPushRelayDeviceCredentialStore>(provider =>
            provider.GetService<ISecureItemStore>() is { } secureItems
                ? new SecureItemPushRelayDeviceCredentialStore(secureItems)
                : new ProtectedFilePushRelayDeviceCredentialStore(provider.GetRequiredService<ISecretProtector>(), provider.GetRequiredService<IApplicationConfiguration>()));
        services.AddSingleton<IPushRelayTokenProvider>(provider => new PushRelayTokenProvider(
            provider.GetRequiredService<IWinoAccountApiClient>(),
            provider.GetRequiredService<IWinoAccountSessionService>(),
            provider.GetRequiredService<IPushRelayDeviceCredentialStore>(),
            // Every head registers its provider (iOS App Attest, Android Play Integrity, Windows and macOS bound keys); "none" is the fallback.
            provider.GetService<IDeviceAttestationProvider>() ?? new NoDeviceAttestationProvider(),
            provider.GetService<IPushRelayDeviceInfo>()));
        services.AddSingleton<IPushRelayClient>(provider => new PushRelayClient(provider.GetRequiredService<IPushRelayTokenProvider>()));
        services.AddSingleton<IPushRelayStateStore>(provider => new ConfigurationPushRelayStateStore(provider.GetRequiredService<IConfigurationService>()));
        services.AddSingleton<IPushRelayMailboxRegistrationBuilder>(provider => new ImapPushRelayMailboxRegistrationBuilder(
            provider.GetRequiredService<IAccountService>(), provider.GetService<IPushRelayDeviceInfo>()));
        services.AddSingleton<IPushRelayRegistrationService>(provider => new PushRelayRegistrationService(
            provider.GetRequiredService<IPushRelayClient>(),
            provider.GetRequiredService<IPushRelayTokenProvider>(),
            provider.GetRequiredService<IPushRelayStateStore>(),
            provider.GetRequiredService<IWinoAccountSessionService>(),
            provider.GetRequiredService<IAccountService>(),
            provider.GetServices<IPushRelayMailboxRegistrationBuilder>(),
            provider.GetRequiredService<IPlatformCapabilities>(),
            provider.GetRequiredService<IAppMetadataService>(),
            provider.GetService<ITranslationService>(),
            provider.GetService<IMessenger>(),
            provider.GetService<IPushRelayDeviceIdentityStore>(),
            provider.GetService<IPushRelayDeviceInfo>(),
            provider.GetService<IPushTokenProvider>(),
            socketKeys: provider.GetService<IPushRelaySocketKeyStore>(),
            preferences: provider.GetService<IPreferencesService>()));
        // Lazy, so the profile service (which signs the relay device out) is never built around the relay graph.
        services.AddSingleton<Func<IPushRelayRegistrationService>>(provider => () => provider.GetRequiredService<IPushRelayRegistrationService>());
        services.AddSingleton<IRelayAlertCoverage>(new RelayAlertCoverage());
        services.AddSingleton<IPushRelayNotificationHandler>(provider => new PushRelayNotificationHandler(
            provider.GetRequiredService<IPushRelayRegistrationService>(),
            provider.GetRequiredService<IAccountService>(),
            () => provider.GetRequiredService<IApplicationRuntime>(),
            () => provider.GetService<INotificationBuilder>(),
            provider.GetService<IPushRelayAppManagedRegistrationStore>(),
            provider.GetRequiredService<IRelayAlertCoverage>(),
            provider.GetService<IPushRelayDeviceInfo>(),
            provider.GetService<IPushRelayClient>()));
    }
}

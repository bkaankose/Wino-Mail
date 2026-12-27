using Wino.Core.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Wino.Authentication.OAuth;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Interfaces;
using Wino.Core.Integration.Processors;
using Wino.Core.Providers;
using Wino.Core.Services;
using Wino.Core.Synchronizers.Errors;
using Wino.Services;
using Wino.Services.Interfaces;

namespace Wino.Core;

public static class CoreContainerSetup
{
    public static void RegisterCoreServices(this IServiceCollection services)
    {
        var loggerLevelSwitcher = new LoggingLevelSwitch();

        services.AddSingleton(loggerLevelSwitcher);
        services.AddSingleton<IMailProviderRegistry>(provider => new MailProviderRegistry(() => provider.GetServices<IMailProviderModule>()));
        services.AddSingleton<IAccountTraitsResolver, AccountTraitsResolver>();
        services.AddSingleton<SynchronizerFactory>();
        services.AddSingleton<ITaskTransferService, TaskTransferService>();
        services.AddSingleton<ISynchronizerFactory>(provider => provider.GetRequiredService<SynchronizerFactory>());

        // Relay registrations the app manages itself (Gmail watch, Graph subscription). IMAP's builder lives in Wino.Services.
        services.AddSingleton<Wino.Core.PushRelay.PushRelayAppManagedRegistrationStore>();
        services.AddSingleton<IPushRelayAppManagedRegistrationStore>(provider => provider.GetRequiredService<Wino.Core.PushRelay.PushRelayAppManagedRegistrationStore>());
        services.AddSingleton<Wino.Core.PushRelay.RelayWellKnownCache>(provider => new Wino.Core.PushRelay.RelayWellKnownCache(provider.GetRequiredService<IPushRelayClient>()));
        services.AddSingleton<ModeSynchronizerFactory>();
        services.AddSingleton<IMailSynchronizerFactory>(provider => provider.GetRequiredService<ModeSynchronizerFactory>());
        services.AddSingleton<ICalendarSynchronizerFactory>(provider => provider.GetRequiredService<ModeSynchronizerFactory>());
        services.AddSingleton<IContactSynchronizerFactory>(provider => provider.GetRequiredService<ModeSynchronizerFactory>());
        services.AddSingleton<ITaskSynchronizerFactory>(provider => provider.GetRequiredService<ModeSynchronizerFactory>());
        services.AddSingleton<RequestUiChangeCoordinator>();
        services.AddSingleton(_ => new MimeDownloadCoordinator());
        services.AddSingleton(provider => new SynchronizationManager(
            provider.GetRequiredService<CommunityToolkit.Mvvm.Messaging.IMessenger>(),
            provider.GetRequiredService<RequestUiChangeCoordinator>(),
            provider.GetRequiredService<IAppLockService>(),
            provider.GetRequiredService<SynchronizerFactory>(),
            provider.GetRequiredService<IMailServerTestService>(),
            provider.GetRequiredService<IAccountService>(),
            provider.GetRequiredService<INotificationBuilder>(),
            provider.GetRequiredService<IAuthenticationProvider>(),
            provider.GetRequiredService<IPreferencesService>(),
            provider.GetRequiredService<IDraftSyncRetryService>(),
            provider.GetRequiredService<IMailService>(),
            provider.GetRequiredService<Wino.Services.Synchronization.TaskQuotaGate>(),
            provider.GetRequiredService<IWinoLogger>(),
            provider.GetRequiredService<Wino.Core.Domain.Models.MailItem.DraftUpdateRegistry>(),
            provider.GetRequiredService<IFolderService>(),
            provider.GetRequiredService<MimeDownloadCoordinator>(),
            provider.GetRequiredService<IMimeFileService>(),
            provider.GetRequiredService<IMailProviderRegistry>(),
            provider.GetRequiredService<ICalendarService>(),
            provider.GetService<IPlatformCapabilities>()));
        services.AddSingleton<ISynchronizationManager>(provider => provider.GetRequiredService<SynchronizationManager>());
        services.AddSingleton<IDraftUpdateCoordinator>(provider => provider.GetRequiredService<SynchronizationManager>().DraftUpdates);
        services.AddTransient<IApplicationLocalRequestExecutor, ApplicationLocalRequestExecutor>();
        services.AddSingleton<ScheduledSendDispatcher>();
        services.AddSingleton(provider => new ApplicationRuntimeInitialization(
            () => provider.GetRequiredService<IDatabaseService>(),
            () => provider.GetRequiredService<IMailIntelligenceStore>(),
            () => provider.GetRequiredService<ITranslationService>(),
            () => provider.GetRequiredService<IKeyboardShortcutService>(),
            () => provider.GetRequiredService<Wino.Services.AccountProfilePictureMaintenance>(),
            () => provider.GetRequiredService<Wino.Services.AccountSenderPictureDirectory>(),
            () => provider.GetRequiredService<IWinoAccountIntelligenceSnapshotService>(),
            () => provider.GetRequiredService<IMailIntelligenceCoordinator>(),
            () => provider.GetRequiredService<Wino.Services.IntelligenceResultKeyLifecycle>(),
            () => provider.GetRequiredService<IPushRelayRegistrationService>(),
            () => provider.GetService<IRelaySocketCoordinator>(),
            () => provider.GetRequiredService<ISyncCoordinator>(),
            () => provider.GetService<IAppPolicyAcceptanceSyncService>(),
            () => provider.GetServices<IStartupInitializer>(),
            () => provider.GetService<ICredentialStoreMigrationService>(),
            () => provider.GetRequiredService<ScheduledSendDispatcher>(),
            () => provider.GetRequiredService<IMailFollowUpService>(),
            () => provider.GetRequiredService<IMcpServerController>()));
        services.AddSingleton<IApplicationRuntime>(provider => new ApplicationRuntime(
            provider.GetRequiredService<ISynchronizationManager>(),
            provider.GetRequiredService<IAccountService>(),
            provider.GetRequiredService<IPreferencesService>(),
            provider.GetRequiredService<IPlatformCapabilities>(),
            provider.GetRequiredService<CommunityToolkit.Mvvm.Messaging.IMessenger>(),
            provider.GetRequiredService<IWinoLogger>(),
            provider.GetRequiredService<ApplicationRuntimeInitialization>().InitializeAsync,
            provider.GetRequiredService<ApplicationRuntimeInitialization>().RunBackgroundStartupAsync,
            provider.GetRequiredService<ISyncCoordinator>(),
            provider.GetRequiredService<IAutomaticReplyService>(),
            provider.GetRequiredService<IMimeBackfillService>(),
            provider.GetRequiredService<IAdditionalCalendarService>()));

        services.AddTransient<IWinoRequestProcessor, WinoRequestProcessor>();
        services.AddTransient<IWinoRequestDelegator, WinoRequestDelegator>();
        services.AddSingleton<IMailTransferService, MailTransferService>();
        services.AddSingleton<IPersonHubService, PersonHubService>();
        // One executor per app: the platform sets its window host on it (AgentPlanExecutor.Host) when the shell is up.
        services.AddSingleton<Services.Assistant.AgentPlanExecutor>();
        services.AddSingleton<Wino.Agent.Runtime.Ports.IAgentPlanExecutor>(provider => provider.GetRequiredService<Services.Assistant.AgentPlanExecutor>());
        services.AddSingleton<IMcpServerSettings, Services.Mcp.McpServerSettings>();
        services.AddSingleton<Services.Mcp.McpApprovalQueue>();
        services.AddSingleton<IMcpApprovalQueue>(provider => provider.GetRequiredService<Services.Mcp.McpApprovalQueue>());
        services.AddSingleton<Services.Mcp.McpMailWriter>();
        services.AddSingleton<Services.Mcp.McpDraftChecks>();
        services.AddSingleton<Services.Mcp.McpToolServices>();
        services.AddSingleton<IMcpServerController>(provider => new Services.Mcp.McpServerController(
            provider.GetRequiredService<IMcpServerSettings>(),
            provider.GetRequiredService<IPlatformCapabilities>(),
            provider.GetRequiredService<IApplicationRuntime>(),
            provider.GetRequiredService<IWinoBillingService>(),
            provider.GetRequiredService<CommunityToolkit.Mvvm.Messaging.IMessenger>(),
            provider.GetRequiredService<Services.Mcp.McpApprovalQueue>(),
            () => provider.GetRequiredService<Services.Mcp.McpToolServices>(),
            provider.GetService<IAppMetadataService>()?.AppVersion ?? "1.0",
            provider.GetRequiredService<IApplicationConfiguration>().ApplicationTempFolderPath));
        services.AddTransient<IMailFilterExecutor, MailFilterExecutor>();
        services.AddSingleton<ISenderBlockService, SenderBlockService>();
        services.AddTransient<IMailFilterProviderService, MailFilterProviderService>();
        services.AddSingleton<IAutomaticReplyService, AutomaticReplyService>();
        services.AddSingleton<ICalendarAvailabilityService, CalendarAvailabilityService>();
        services.AddSingleton<ISharedMailboxService, SharedMailboxService>();
        services.AddTransient<IProviderFeatureAuthorizationService, ProviderFeatureAuthorizationService>();
        services.AddTransient<IAccountReauthenticationService, AccountReauthenticationService>();
        services.AddTransient<IAccountCapabilityService, AccountCapabilityService>();
        services.AddSingleton<IMailSynchronizationRangeService, MailSynchronizationRangeService>();
        services.AddSingleton<IMimeBackfillService, MimeBackfillService>();
        services.AddSingleton<IAppModeReadinessService, AppModeReadinessService>();
        services.AddTransient<IDraftSaveService, DraftSaveService>();
        services.AddTransient<IDraftSyncRetryService, DraftSyncRetryService>();
        services.AddTransient<IAuthenticationProvider, AuthenticationProvider>();
        services.AddSingleton<IDnsLookupService, DnsLookupService>();
        services.AddTransient<IAutoDiscoveryService, AutoDiscoveryService>();
        services.AddTransient<IAccountRouteResolver, AccountRouteResolver>();
        services.AddTransient<IAccountSetupRunner, AccountSetupRunner>();
        services.AddTransient<IMailClientAccountImportService, Services.MailClientImport.MailClientAccountImportService>();
        services.AddSingleton<IMailFileImportService, Services.MailFileImport.MailFileImportService>();
        services.AddTransient<IUnsubscriptionService, UnsubscriptionService>();
        services.AddTransient<IMailingListUnsubscriber, MailingListUnsubscriber>();
        services.AddTransient<IMailInvitationService, MailInvitationService>();
        services.AddSingleton<IAdditionalCalendarService, AdditionalCalendarService>();
        services.AddWinoOAuth();

        services.AddTransient<EntityNotFoundHandler>();
        services.AddTransient<IRetryExecutor, RetryExecutor>();

        // The ICS calendar store that CalDAV, local calendars and mail invitations write through for every provider.
        services.AddTransient<ICalDavChangeProcessor, CalDavChangeProcessor>();

        // Wino.Core references no provider project. Every host registers the providers directly after this call,
        // Gmail before Outlook, so the relay registration builders keep their order.
    }
}

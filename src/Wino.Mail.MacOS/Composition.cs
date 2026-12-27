using AppKit;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Serilog;
using Wino.Authentication;
using Wino.Authentication.OAuth;
using Wino.Core;
using Wino.Core.Providers;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Platform;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Platform.Apple;
using Wino.Platform.Apple.PushRelay;
using Wino.Platform.Apple.Security;
using Wino.Platform.Apple.Services;
using Wino.Platform.MacOS;
using Wino.Platform.MacOS.Services;
using Wino.Services;
using Wino.Services.Dav;
using Wino.Services.Platform;
using Wino.PushRelay.Socket;
using Wino.PushRelay.Socket.KeyStores;
using Wino.Services.PushRelay;
using Wino.Services.Security;
using Wino.Core.Domain.Models.Authentication;
using Wino.Providers.Dav.Providers;
using Wino.Providers.Exchange.Providers;
using Wino.Providers.Gmail.Providers;
using Wino.Providers.Imap.Providers;
using Wino.Providers.Outlook.Providers;
using Wino.Services.Interfaces;

namespace Wino.Mail.MacOS;

internal static class Composition
{
    /// <summary>The bundle identifier. It names the Keychain services and the container folders, so it never changes.</summary>
    private const string BundleIdentifier = "com.winomail.macos";

    public static ServiceProvider Create(IDispatcher dispatcher, Func<NSWindow?> owner, Func<NSViewController, Action?> host, Action<Exception> error)
    {
        // Paths/protection precede database or credential service construction.
        var identity = new AppleApplicationIdentity(BundleIdentifier);
        var paths = new ApplePaths(identity, NSBundle.MainBundle.ResourcePath ?? AppContext.BaseDirectory);
        var newInstallation = paths.IsVerifiedNewInstallation;
        var keychain = new AppleKeychainStore(identity);
        ISecureItemStore secureStore = keychain;
        ISecureItemStore? labStore = null;
#if DEBUG
        // The local lab app (ad hoc signed, its own container) cannot use the data protection keychain.
        if (LabSecureItemStore.IsLabBundle) secureStore = labStore = new LabSecureItemStore();
#endif
        var protector = new AesGcmEnvelopeSecretProtector(new SecureItemSecretProtectionKeyProvider(secureStore, identity.Value));
        if (newInstallation) protector.ProvisionNewInstallationKey(true);
        paths.CreateDirectories();

        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(dispose: false);
        });
        services.RegisterSharedServices();
#if DEBUG
        Views.Settings.WinoAccountSessionSimulation.Register(services);
#endif
        services.RegisterCoreServices();
        services.AddGmailProvider().AddOutlookProvider().AddImapProvider().AddExchangeProvider().AddDavProvider();
        services.AddSingleton(dispatcher);
        services.AddSingleton(identity);
        services.AddSingleton(paths);
        services.AddSingleton(keychain);
        // The bundle's CFBundleShortVersionString is the app version; CFBundleVersion is the build (Sentry dist).
        services.AddPortablePlatformServices(new ApplicationConfiguration
        {
            ApplicationDataFolderPath = paths.ApplicationDataRoot,
            ApplicationTempFolderPath = paths.TemporaryRoot,
            ApplicationDisplayName = "Wino Mail",
        }, secureStore, protector, new HostAppMetadataService(BundleString("CFBundleShortVersionString"), identity.Value,
#if DEBUG
            true
#else
            false
#endif
            , BundleString("CFBundleVersion"), "Mac"));
        services.AddSingleton<IApplicationResourceResolver, AppleApplicationResourceResolver>();
        services.AddSingleton<IGoogleTokenStore, SecureItemGoogleTokenStore>();
        services.AddSingleton<IOAuthTokenStore, SecureItemOAuthTokenStore>();
        // Gmail mailboxes sign in with the Wino Mail iOS client in the web authentication sheet; Windows keeps the UWP client.
        services.AddSingleton<IAuthenticatorConfig>(provider => new MailAuthenticatorConfiguration(
            provider.GetService<IApplicationConfiguration>(), WinoAuthenticationClientIds.Google.Apple));
        services.AddSingleton<IOutlookAuthenticationHost>(provider => new MacOSOutlookAuthenticationHost(
            provider.GetRequiredService<IApplicationConfiguration>(), provider.GetRequiredService<IAuthenticatorConfig>(),
            identity, () => owner() != null, provider.GetRequiredService<IWinoAccountBrowserAuthBroker>(), labStore));
        services.AddSingleton<IExternalLauncher, MacExternalLauncher>();
        // Apple Intelligence & Siri in System Settings.
        services.AddSingleton(provider => new AppleDeviceTextModel(provider.GetRequiredService<IExternalLauncher>(),
            new Uri("x-apple.systempreferences:com.apple.Siri-Settings.extension")));
#if DEBUG
        services.AddSingleton<IDeviceTextModel>(provider => new Views.Settings.DeviceAiDebug(provider.GetRequiredService<AppleDeviceTextModel>()));
#else
        services.AddSingleton<IDeviceTextModel>(provider => provider.GetRequiredService<AppleDeviceTextModel>());
#endif
        services.AddSingleton<IClipboardService, MacClipboardService>();
        services.AddSingleton<IReadAloudService, MacReadAloudService>();
        services.AddSingleton<IShortcutPlatformService, MacShortcutPlatformService>();
        services.AddSingleton<IScreenReaderDetector, MacScreenReaderDetector>();
        services.AddSingleton<IScreenReaderAnnouncer, MacScreenReaderAnnouncer>();
        services.AddSingleton<IAttachmentPlatformService, MacAttachmentPlatformService>();
        services.AddSingleton<IReaderRuntimeService, AppleReaderRuntimeService>();
        // The native mail renderer: one engine per process over Core Text and Core Graphics, with the Mac's spell
        // checker and settings; its unsubscribe reader replaces the header reader of the web view path.
        services.AddSingleton<Wino.Mail.Rendering.IMailEngineBackendFactory>(_ =>
            new Wino.Mail.Rendering.Apple.AppleMailEngineBackendFactory(() => Wino.Tuval.AppKit.AppKitBackend.Create()));
        Wino.Mail.Rendering.MailRenderingRegistration.AddMailRendering(services);
        services.AddSingleton<Wino.Mail.Rendering.Apple.MailEngineMemoryPressure>();
        services.AddSingleton<MacInfoBarMessageRelay>();
        services.AddSingleton<IHtmlPrintPresenter, MacEngineHtmlPrintPresenter>();
        Wino.Mail.Search.AdvancedSearchRegistration.AddAdvancedSearch(services);
        services.AddSingleton<IStartupIntegrationService, MacStartupIntegrationService>();
        services.AddSingleton<ISmimeCertificateService, MacSmimeCertificateService>();
        services.AddSingleton<IAppLockPlatform, UnavailableAppLockPlatform>();
        services.AddSingleton<ITaskCompletionSound, MacTaskCompletionSound>();
        services.AddSingleton<IUserPresenceStateProvider, MacUserPresenceStateProvider>();
        services.AddSingleton<INotificationSoundCatalog, MacNotificationSoundCatalog>();
        services.AddSingleton<INotificationImageConverter, MacNotificationImageConverter>();
        services.AddSingleton<IApplicationBadgePresenter, MacDockBadgePresenter>();
        services.AddSingleton<AppleNotificationSounds>();
        services.AddSingleton<INotificationSoundProvider>(provider => provider.GetRequiredService<AppleNotificationSounds>());
        services.AddSingleton<AppleCustomNotificationSounds>();
        services.AddSingleton<INotificationBuilder, AppleNotificationBuilder>();
        services.AddSingleton<MacCalendarReminderScheduler>();
        services.AddSingleton<AppleMailSnoozeScheduler>();
        // WinoRelay on the Mac is socket-only: no push token is registered, so nothing arrives while the app is not running.
        services.AddSingleton<IPushRelayDeviceIdentityStore, SecureItemPushRelayDeviceIdentityStore>();
        services.AddSingleton<IPushRelayDeviceInfo, MacPushRelayDeviceInfo>();
        services.AddSingleton<IDeviceAttestationProvider, MacBoundKeyAttestationProvider>();
        // The desktop socket (Wino.PushRelay.Socket): the key lives in the Keychain; RelaySocketCoordinator starts it with relay-based sync.
        services.AddSingleton<IPushRelaySocketKeyStore, SecureItemPushRelaySocketKeyStore>();
        services.AddWinoRelaySocketClient();
        // The app-level theme service adds the Wino themes (accent + backdrop, custom themes in the Windows file layout) on top of native appearance.
        services.AddSingleton(provider => new Wino.Services.Themes.CustomThemeFileStore(provider.GetRequiredService<IApplicationConfiguration>()));
        services.AddSingleton<MacWinoThemeService>();
        services.AddSingleton<INewThemeService>(provider => provider.GetRequiredService<MacWinoThemeService>());
        services.AddSingleton<IMicrosoftStoreService>(provider => new MacMicrosoftStoreService(provider.GetRequiredService<IConfigurationService>(),
#if WINO_APPSTORE
            isAppStoreBuild: true));
        // StoreKit purchases; WinoAppStorePurchaseService links them to the Wino Account.
#if DEBUG
        services.AddSingleton<IAppStoreClient>(new SimulatedAppStoreClient(new AppleAppStoreClient()));
#else
        services.AddSingleton<IAppStoreClient, AppleAppStoreClient>();
#endif
#else
            isAppStoreBuild: false));
#endif
        // The companion's global shortcut is a Carbon hotkey (MacCompanionHotKeyController).
        services.AddSingleton<IMicrophoneService, AppleMicrophoneService>();
        services.AddSingleton<MacGlobalHotKeyService>();
        services.AddSingleton<MacCompanionHotKeyController>();
        services.AddSingleton<Infrastructure.Voice.MacVoiceHotKeyAccess>();
        // The tray is the menu bar icon (MacStatusItemController), so every close behaviour is offered.
        // Additional windows are the pop-out reader, composer and event details windows; the global
        // hotkey is the companion shortcut. The Microsoft Store stays unsupported on macOS.
        services.AddSingleton<IPlatformCapabilities>(new PlatformCapabilities(
            Printing: true, PdfExport: true, Smime: true, AdditionalWindows: true, Notifications: true, NotificationActions: true,
            StartupIntegration: true, Tray: true, GlobalHotkeys: true, GeneralActivation: true, VoiceControl: true,
            // Live notifications need APNs and the user's opt-in (mailbox credentials go through Wino servers).
            RemoteNotifications: false, KeyboardShortcuts: true, FileBackup: true, Purchases: true,
            // The Dock badge launches the app; there is one Dock tile, so the taskbar identity never follows the mode.
            PointerHover: true, MailListDensity: true, PresentationDetection: true, ConfigurableSyncIntervals: true,
            BadgeLaunchNavigation: true, AddressFirstAccountSetup: true, FlaggedMailTaskView: true, MailTriage: true,
            MailFollowUp: true, SharedMailboxSettings: true, VirtualFolders: true, MailingLists: true, McpServer: true,
            LocalSearch: true, CommandPalette: true, SingleLineMailList: true,
            // Wino's local models run on Apple silicon only.
            LocalAi: System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64,
            LocalAiMailInsights: System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64,
            // Apple Intelligence needs Apple silicon too.
            DeviceTextModel: System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64,
            // Accessibility mode (#1306): the AppKit views act on every option; see WinoAppShellViewController.Accessibility.
            AccessibilityMode: true,
            // Accounts are set up for Wino Intelligence (the setup sheet) and their mail goes through the mail flow.
            IntelligenceAccountSetup: true,
#if WINO_APPSTORE
            AppleAppStore: true
#else
            AppleAppStore: false
#endif
        ));
        services.AddSingleton<IMailDialogService>(provider => new AppKitDialogService(dispatcher, owner, error, provider));
        services.AddSingleton<IDialogServiceBase>(provider => provider.GetRequiredService<IMailDialogService>());
        // Wino Account external sign-in. Google runs natively in a web authentication session with the Wino Accounts iOS
        // client. Apple is native in builds with the applesignin entitlement (the csproj defines WINO_APPLE_SIGNIN with
        // it) and goes through the API browser flow, in the same web session, everywhere else.
        var anchors = new MacPresentationAnchorProvider(owner);
        services.AddSingleton(anchors);
        services.AddSingleton<IWinoAccountBrowserAuthBroker>(new AppleWebAuthenticationBroker(dispatcher, anchors, () => anchors.HasAnchor));
        services.AddSingleton<IOAuthBrowserBroker>(new AppleOAuthBrowserBroker(new AppleWebAuthenticationBroker(dispatcher, anchors, () => anchors.HasAnchor)));
        // Exchange modern-auth sign-in: a WKWebView sheet that captures the redirect in-process, apart from every
        // system-browser flow above.
        var embeddedBrowser = new MacEmbeddedBrowserAuthBroker(dispatcher, owner);
#if DEBUG
        embeddedBrowser.RegisterDebugCommands();
#endif
        services.AddSingleton<IEmbeddedBrowserAuthBroker>(embeddedBrowser);
        services.Replace(ServiceDescriptor.Transient<IGoogleAuthorizationCodeReceiver>(provider => new WebSessionGoogleAuthorizationCodeReceiver(
            provider.GetRequiredService<IAuthenticatorConfig>(), provider.GetRequiredService<IWinoAccountBrowserAuthBroker>())));
        services.AddSingleton<IGoogleNativeSignInProvider>(provider => new GoogleWebSessionSignInProvider(provider.GetRequiredService<IWinoAccountBrowserAuthBroker>()));
#if WINO_APPLE_SIGNIN
        services.AddSingleton<IAppleNativeSignInProvider>(new AppleNativeSignInProvider(dispatcher, anchors));
#endif
        services.AddSingleton<IWinoAccountExternalSignInService>(provider => new WinoAccountExternalSignInService(
            provider.GetRequiredService<IWinoAccountApiClient>(), provider.GetRequiredService<IWinoAccountProfileService>(),
            provider.GetService<IAppleNativeSignInProvider>(), provider.GetRequiredService<IGoogleNativeSignInProvider>(), provider.GetRequiredService<IWinoAccountBrowserAuthBroker>()));
        services.AddSingleton<AppKitNavigationService>(provider => new(provider, dispatcher, host));
        services.AddSingleton<INavigationService>(provider => provider.GetRequiredService<AppKitNavigationService>());
        services.RegisterMacViewModels();
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        // The engine gives its decoded images back when the system runs short of memory.
        provider.GetRequiredService<Wino.Mail.Rendering.Apple.MailEngineMemoryPressure>();
        provider.GetRequiredService<MacInfoBarMessageRelay>();
        return provider;
    }

    /// <summary>A string value from the main bundle's Info.plist; empty when missing.</summary>
    private static string BundleString(string key)
        => NSBundle.MainBundle.InfoDictionary?.ObjectForKey(new NSString(key)) is NSString value ? value.ToString() : string.Empty;
}

namespace Wino.Core.Domain.Interfaces;

public interface IPlatformCapabilities
{
    bool Printing { get; }
    bool PdfExport { get; }
    bool Smime { get; }
    bool AdditionalWindows { get; }
    bool Notifications { get; }
    bool NotificationActions { get; }
    bool StartupIntegration { get; }
    bool Tray { get; }
    bool GlobalHotkeys { get; }
    bool GeneralActivation { get; }
    bool MicrosoftStore { get; }
    bool AppleAppStore { get; }

    /// <summary>The app handles configurable hardware keyboard shortcuts (the Keyboard shortcuts settings page).</summary>
    bool KeyboardShortcuts { get; }

    /// <summary>
    /// The platform saves and opens backup files by path, so the Backup and restore settings page can export and
    /// import a snapshot file.
    /// </summary>
    bool FileBackup { get; }

    /// <summary>
    /// The app sells add-ons here (a store, or Wino Account checkout). False on Android v1, which has no Play Billing:
    /// purchase entry points are hidden and the account limit is only explained.
    /// </summary>
    bool Purchases { get; }

    /// <summary>The platform can receive relay pushes (APNs). Live notifications follow the app-wide sync method on desktop and are always on when mobile.</summary>
    bool RemoteNotifications { get; }

    /// <summary>Each app mode has its own taskbar entry, so the window's taskbar identity can follow the mode (Windows).</summary>
    bool AppModeTaskbarIdentity { get; }

    /// <summary>The mail list has a hovering pointer, so hover actions are offered.</summary>
    bool PointerHover { get; }

    /// <summary>The mail list offers more than one row density.</summary>
    bool MailListDensity { get; }

    /// <summary>The app can tell when the user is presenting or sharing the screen, so notifications can wait.</summary>
    bool PresentationDetection { get; }

    /// <summary>
    /// The app synchronizes on its own timer at the user's chosen intervals. False on mobile, where the system decides
    /// when the app runs in the background and the foreground loop uses the default intervals.
    /// </summary>
    bool ConfigurableSyncIntervals { get; }

    /// <summary>The unread badge sits on a taskbar or Dock button that launches the app, so a launch can open the counted folder.</summary>
    bool BadgeLaunchNavigation { get; }

    /// <summary>
    /// Add account opens the address-first setup page instead of the provider page. Each head switches when it renders
    /// that page; the shared entry points read this flag.
    /// </summary>
    bool AddressFirstAccountSetup { get; }

    /// <summary>
    /// OAuth sign-in can receive its redirect on a 127.0.0.1 listener while the browser is open. False on iOS, which
    /// suspends the app (and may reclaim its listening socket) while Safari is in front, and whose web authentication
    /// sheet completes only custom-scheme redirects; registrations that need loopback are not offered there.
    /// </summary>
    bool OAuthLoopbackRedirect { get; }

    /// <summary>Windows widgets on the Widgets Board and Live Tiles on the Start menu (the Widgets / Live Tiles settings page).</summary>
    bool WidgetsAndLiveTiles { get; }

    /// <summary>Received attachments can be checked by the operating system before they open (Windows SmartScreen and the attachment manager).</summary>
    bool AttachmentSecurityCheck { get; }

    /// <summary>The app hosts the voice bubble (the Voice Control settings page).</summary>
    bool VoiceControl { get; }

    /// <summary>The platform has secure storage and a lock prompt, so the app lock can be turned on (the App lock settings page).</summary>
    bool AppLock { get; }

    /// <summary>The To Do page shows the Flagged mail view. A head turns it on once it renders that view.</summary>
    bool FlaggedMailTaskView => false;

    /// <summary>
    /// The head asks for a snooze time and confirms blocking a sender, so the mail menus offer Snooze and Block sender.
    /// A head turns it on once it has both dialogs.
    /// </summary>
    bool MailTriage => false;

    /// <summary>
    /// The head asks for a follow-up reminder time and shows the no-reply notification, so the mail menus offer Remind
    /// me if no reply. A head turns it on once it has the dialog.
    /// </summary>
    bool MailFollowUp => false;

    /// <summary>The head has the Shared mailboxes page of an account's mail settings. A head turns it on once it has the page.</summary>
    bool SharedMailboxSettings => false;

    /// <summary>The head shows virtual folders in the folder list and has their Settings pages. A head turns it on once it has them.</summary>
    bool VirtualFolders => false;

    /// <summary>The head has the Mailing lists settings page. A head turns it on once it has the page.</summary>
    bool MailingLists => false;

    /// <summary>
    /// The head draws the folder pane's items as they are, so a separator item goes above an account's block of virtual
    /// folders (Windows). The other heads place that separator themselves from the rows they show.
    /// </summary>
    bool VirtualFolderBlockSeparatorItem => false;

    /// <summary>
    /// The head searches the full content of messages, always: the background MIME download, the local search index
    /// and the index results and operators in the search box. There is no setting.
    /// </summary>
    bool LocalSearch => false;

    /// <summary>
    /// The device can run Wino's local AI models and Magika (ONNX Runtime on the CPU): Windows, macOS on Apple silicon,
    /// Linux and iOS; never Android. The switch is on Settings > General > On-Device AI.
    /// </summary>
    bool LocalAi => false;

    /// <summary>
    /// The head can use the operating system's own text model (Apple Intelligence or the Windows AI model). Whether this
    /// device has it is asked at run time through <see cref="IDeviceTextModel"/>.
    /// </summary>
    bool DeviceTextModel => false;

    /// <summary>
    /// The local text model reads mail here, so dates, times and requests are found (Windows, macOS on Apple silicon and
    /// Linux). iPhone and iPad run only the attachment check.
    /// </summary>
    bool LocalAiMailInsights => false;

    /// <summary>AI apps on this computer can connect to Wino's local MCP server, and the head shows its approval window.</summary>
    bool McpServer => false;

    /// <summary>
    /// The head hosts the command palette and its Settings > General page (Windows, macOS and Linux). A head turns it
    /// on once it has the palette window and the page.
    /// </summary>
    bool CommandPalette => false;

    /// <summary>
    /// The head draws a single-line mail row (sender, subject and date on one line), so the mail spacing setting offers
    /// it. A head turns it on once it has the row.
    /// </summary>
    bool SingleLineMailList => false;

    /// <summary>
    /// The head has the Accessibility settings page and implements its options. Elsewhere every option is off, whatever
    /// the preferences say.
    /// </summary>
    bool AccessibilityMode => false;

    /// <summary>
    /// The head sets mail accounts up for Wino Intelligence (<see cref="IIntelligenceSetupService"/>). Its mail is then
    /// processed only through the mail flow, for set-up accounts only; the automatic intelligence stream does not run.
    /// </summary>
    bool IntelligenceAccountSetup => false;
}

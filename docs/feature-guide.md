# Wino Mail feature guide

This is the detailed guide to every user-visible feature of Wino Mail as the code has it today: where each feature is
on every platform, its UI labels, what it needs and where its code is. The public website docs in the Wino-Account-Web
repository (`content/docs`) are written from it, so it is the source of truth for what the apps do. For a quick view
of which features exist on which platform, see the matrix in [feature-map.md](feature-map.md).
Any change that adds, moves, renames or removes a user-visible feature updates this guide and the matrix in the same
commit.

Platforms: Windows, macOS, iPhone, iPad, Android, Linux (beta)

Last checked against `main` at `abf1ae3c7` (version 2.2.17). Anything marked `(unverified)` was not confirmed in the code.

## How to read this file

- UI labels are the English strings from `src/Wino.Core.Domain/Translations/en_US/resources.json`.
- "Where" paths start at the platform's Settings entry:
  - **Windows:** "Settings" in the app switcher at the bottom of the navigation pane. The Settings pane has Home, Manage Accounts, Wino Account and Wino Intelligence, then the groups General, Mail, Calendar, People and To Do.
  - **macOS:** app menu > "Settings…" (Cmd+,). This opens a Settings window with the same sidebar. There is no Home page; the window opens on General.
  - **iPhone and iPad:** tap the account picture to open the drawer, then "Settings" at its foot. Settings opens as a sheet with the same sections.
  - **Android:** the "Settings" row at the foot of the drawer (phone), the rail (tablet), or the mode card (wide windows).
  - **Linux:** "Settings" in the app switcher, the header "More" menu, or Ctrl+comma. It opens a separate Settings window with the same sidebar.
- Account settings:
  - **Windows, macOS and Linux:** Settings > Manage Accounts > (account) opens the account page. It has "Edit name, picture and color", an "Apps" section (Mail, Calendar, People, To Do), "Sign-in and servers", "Troubleshooting" and "Remove this account".
  - **iPhone and iPad:** the account page lists its apps as rows (Mail, Calendar, Contacts and To Do); each app opens its own page. There are no account tabs.
  - **Android:** the account page lists its apps as rows (Mail, Calendar, People, To Do); each row opens that app's own page with its switch, source and settings.
- "Settings > Mail > Preferences" means the Preferences page in the Mail group. The Calendar, People and To Do groups each also have a page called "Preferences".
- Settings pages appear only where the platform supports them (`src/Wino.Core.Domain/Models/Settings/SettingsPageAvailability.cs`):

  | Settings page | Windows | macOS | iPhone / iPad | Android | Linux |
  | --- | --- | --- | --- | --- | --- |
  | Companion | yes | yes (menu bar) | no | no | no |
  | Widgets / Live Tiles | yes | no | no | no | no |
  | App lock | yes | yes | no | no | yes |
  | Keyboard Shortcuts | yes | yes | iPad only | no | yes |
  | Backup and restore | yes | yes | no | no | yes |
  | Signature and Encryption (S/MIME) | yes | yes | no | no | yes |
  | Wino Assistant | yes | yes | no | no | yes |
  | Team and Business | yes | yes | yes | yes | yes |

- Capability flags per platform are set in:
  - Windows: `src/Wino.Mail.WinUI/CoreUWPContainerSetup.cs`
  - macOS: `src/Wino.Mail.MacOS/Composition.cs`
  - iPhone and iPad: `src/Wino.Platform.iOS/IOSPlatformRegistration.cs`
  - Android: `src/Wino.Platform.Android/AndroidPlatformRegistration.cs`
  - Linux: `src/Wino.Platform.Linux/LinuxPlatformRegistration.cs`

---

## Getting started

### Install
- **What:** Get Wino Mail for your device.
- **Where:**
  - Windows: Microsoft Store, or a sideload package that updates through App Installer.
  - macOS: a notarized DMG that updates itself with Sparkle (app menu > "Check for Updates…"). A Mac App Store package is also built, but the website says the store listing is coming soon.
  - iPhone and iPad: App Store (release status unverified).
  - Android: Google Play is the target. Not published yet; the app is tested from local APKs.
  - Linux (beta, amd64 only): `.deb`, an Arch Linux package and the AUR package `wino-mail-bin`, and a Fedora RPM. Header "More" menu > "Check for Updates…"; on Arch it opens the download page.
- **Needs:** Nothing. The app is free.
- **Code:** `docs/releases.md`, `docs/releases-linux.md`, `docs/releases-android.md`

### Welcome screen
- **What:** The first screen you see. It shows "Welcome to Wino Mail" and "Get started by adding an account", with links under "Already have a setup? Import from".
- **Where:**
  - Windows, macOS, Linux: the links are "Your Wino Account", "Backup file" and "Other mail clients".
  - iPhone, iPad, Android: "Your Wino Account" and "Backup file". The backup file link shows even though these platforms have no Backup and restore page; whether it works there is unverified.
- **Needs:** Restoring from a Wino Account needs a signed-in Wino Account with a backup.
- **Code:** `src/Wino.Mail.WinUI/Views/WelcomePageV2.xaml`, `src/Wino.Mail.ViewModels/WelcomePageV2ViewModel.cs`, `src/Wino.Mail.Linux/Views/Onboarding/WelcomeView.cs`

### Add an account
- **What:** You type your email address. Wino finds the provider and signs you in, then you choose what the account is used for (Mail, Calendar, People, To Do), its name, its color and how much mail to download ("Download mail from the last").
- **Where:**
  - All platforms: Welcome screen > "Get started by adding an account", or Settings > Manage Accounts > "Add Account". On Android the Add Account action is the “+” button in the Manage Accounts app bar.
  - The address-first page ("Where is your mailbox?") has "Choose the provider", "Set up manually" and "Advanced setup".
- **Needs:** Free use allows 3 mail accounts. More need a paid plan (see Free vs paid).
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountSetupPage.xaml`, `src/Wino.Mail.ViewModels/Data/AccountSetupNavigation.cs`, `src/Wino.Core.Domain/Constants.cs` (`FreeAccountLimit = 3`)
- **Business:** on Windows, a Wino Business organization can allow only mail accounts on its own domains; other addresses are refused when you add or restore an account.
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, a Wino Business organization can preset the provider or the mail servers for its domains: setup goes straight to that provider, or for IMAP and POP3 straight to the password step with the organization's servers, user name format and calendar and contacts addresses ("Set up manually" still opens Advanced setup with them). For Exchange, the organization can give the server address so it is not searched for. You still type your own password. The sign-in step says which organization set the servers.

### Supported providers
- **What:** The kinds of account Wino can connect.
- **Where:** Add account (all platforms). The provider list is under "Choose the provider" / "All providers" / "IMAP / SMTP".
- **Needs:** Depends on the provider:
  - **Outlook / Microsoft 365** (Microsoft sign-in): mail, calendar, contacts and Microsoft To Do. Server categories, Focused Inbox, server-side mail filters and automatic replies. Outlook accounts are never offered read receipts.
  - **Gmail / Google Workspace** (Google sign-in): mail with labels, Google Calendar, Google Contacts and Google Tasks. Google Tasks and contacts sync automatically on a quota window (the exact interval is unverified); manual sync is always allowed. Automatic replies are managed in Gmail itself ("Managed in Gmail").
  - **IMAP / SMTP:** any server. Calendar and contacts come from CalDAV and CardDAV, and To Do from CalDAV, when they are set up.
  - **POP3:** mail only. Account Mail settings have "POP3 downloads" options: "Leave messages on the server", "Remove from the server after", and "Remove from the server when deleted here".
  - **Exchange Server (on-premises), experimental:** setup warns "Exchange Server support is experimental". "Connection method" can be Automatic, MAPI over HTTP, Exchange Web Services (EWS) or Exchange ActiveSync (EAS). Sign-in is by password or the organization's own sign-in page. Mail, calendar, contacts and To Do come from the server, plus server categories, server mail filters and automatic replies (EWS and MAPI).
  - **Local account:** no mail. Calendar, People and To Do are kept on the device only ("Local account setup").
  - **Known IMAP providers** (server settings filled in for you):
    - **Featured:** iCloud (needs an app-specific password; CalDAV and CardDAV are set up too) and Yahoo Mail (app password; CalDAV).
    - **App password required:** AOL, AT&T Mail, Fastmail (also CalDAV and CardDAV), Mail.ru, Zoho Mail (regions: zoho.com, zoho.eu, zoho.in, zoho.com.au).
    - **Normal password:** BT Mail, Infomaniak (also DAV), IONOS (regions: .com, .de, .fr, .es), Libero, mailbox.org (also DAV), Migadu, Orange, Posteo (also DAV), Runbox, Seznam, STRATO.
    - **IMAP must be turned on first in the provider's web settings:** GMX, Mail.com, WEB.DE.
    - **Third-party access must be allowed first:** Comcast / Xfinity.
    - **Authorization code required:** NetEase 163 Mail, QQ Mail.
    - **Separate email password required:** T-Online.
    - **Needs the local Proton Mail Bridge:** Proton Mail.
    - **Yandex Mail:** sign in with Yandex (OAuth) or an app password (also CalDAV and CardDAV).
  - On iPhone and iPad, providers whose sign-in needs a loopback redirect are not offered (`OAuthLoopbackRedirect: false`). Which providers this hides is unverified.
- **Code:** `src/Wino.Services/Configuration/known-imap-providers.json`, `src/Wino.Core.Domain/Models/Accounts/MailProviderTraits.cs`, `src/Wino.Providers.*/Providers/*Provider.cs`

### Import from other mail apps
- **What:** Reads the account list of another mail app and sets up each account you pick through the normal setup page. Passwords and tokens are not imported.
- **Where:**
  - Windows: Welcome > "Other mail clients", or Settings > Manage Accounts > "Import from other mail clients". Reads Thunderbird, Outlook (classic) and the new Outlook.
  - macOS: same two entry points. Reads Thunderbird only.
  - Linux: same two entry points. Reads Thunderbird, Evolution and GNOME Online Accounts.
  - iPhone, iPad, Android: not available.
- **Needs:** The other app must be installed on the same computer.
- **Code:** `src/Wino.Core/Services/MailClientImport/MailClientAccountImportService.cs`, `src/Wino.Mail.WinUI/Dialogs/MailClientImportDialog.xaml`

### Restore a backup
- **What:** Restores your accounts and settings from a backup file or from your Wino Account.
- **Where:** All platforms: Welcome screen > "Your Wino Account" / "Backup file". Windows, macOS and Linux also have Settings > General > Backup and restore.
- **Needs:** Restoring from a Wino Account needs that account signed in.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/BackupRestorePage.xaml`

---

## Wino Account

- **Business:** accounts outside the organization's allowed domains are skipped.

### Wino Account
- **What:** An optional, free account. It is needed to buy add-ons on the website, to move your setup to another device and for Wino Intelligence. Your mail stays with your mail provider; a Wino Account never sees your mailbox passwords or tokens.
- **Where:**
  - All platforms: Settings > Wino Account.
  - Windows: also the Wino Account button in the title bar. Personalization has "Hide Wino account button in title bar".
  - Linux: also the account popover in the header.
- **Needs:** Free.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/WinoAccountManagementPage.xaml`, `src/Wino.Mail.ViewModels/Common/WinoAccountManagementPageViewModel.cs`

### Sign in and create an account
- **What:** "Sign In" or "Create Account" with email and password ("Forgot password", email confirmation). You can also use "Sign in with Microsoft", "Sign in with Google" or "Sign in with Apple".
- **Where:** Settings > Wino Account > "Sign In" / "Create Account". How the provider sign-ins work per platform:
  - Windows and Linux: all three open your browser.
  - macOS: Google opens a web sign-in sheet. Apple is native in App Store builds and opens the browser in DMG builds.
  - iPhone and iPad: native Google and Apple sign-in.
  - Android: Google through the system account picker; Apple and Microsoft in the browser.
  - Each button shows only when that provider is available.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Dialogs/WinoAccountLoginDialog.xaml`, `src/Wino.Services/WinoAccountExternalSignInService.cs`, `src/Wino.Mail.Linux/Views/Account/WinoAccountLoginDialog.cs`

### Sign in with a work email
- **What:** Members of a Wino Business organization sign in with their work email and a code Wino emails them; there is no password. After a wrong code the dialog says how many tries are left; three wrong codes block the address for 15 minutes. "Send a new code" counts down until another code can be sent. After the code, the dialog shows what the organization offers: the organization of your email's verified domain with its banner and logo ("Join", or "Ask to join" and then "Cancel request" while an admin decides), your invitations ("You're invited to:", each with "Join"), "This organization is full and can't accept new members. Reach out to your admin." when it has no room, or "No organization uses this email yet. Ask your admin for an invitation." with "Start a team". A member goes straight to Settings > Business. Wino Mail holds one Wino Account at a time: when another one is signed in, the dialog asks before signing it out. A work email account buys nothing: Settings > Wino Account shows no purchase or redeem offers for it.
- **Where:**
  - Windows, macOS, iPhone, iPad, Android and Linux: "Sign in with a work email" in the Wino Account sign-in dialog (a sheet on macOS, iPhone and iPad) and on Settings > Team and Business when signed out. While a personal Wino Account is signed in, it is also on Settings > Wino Account next to "Sign out" and on Settings > Team and Business when you are in no organization; the dialog asks before it replaces the personal account. Every platform has the same steps: work email, the replace question, the code with "Send a new code" and "Use another email", then join, ask to join or invitations, or "Start a team". A work email account sees no "Change password", "Refresh purchases", purchase or redeem offers on Settings > Wino Account.
  - macOS: the link is under the providers in the Wino Account sign-in sheet. The organization's logo and banner are not shown on the Mac.
  - Android: the link closes the Wino Account sign-in dialog and opens the work email dialog. An organization seat reads "Included with {organization}" on the Wino Intelligence row of Settings > Wino Account, and the organization's Wino Intelligence switch shows as a notice at the top.
  - App Store builds (macOS from the Mac App Store, iPhone and iPad) leave out "Start a team".
  - Website: winomail.app/business/signin.
- **Needs:** An address your organization's admin invited or that is on its verified domain. Local branch only (feature/business-plan).
- **Code:** `src/Wino.Mail.WinUI/Dialogs/BusinessSignInDialog.xaml`, `src/Wino.Mail.MacOS/Views/Account/BusinessSignInSheet.cs`, `src/Wino.Mail.UIKit/Views/Account/BusinessSignInSheet.cs`, `src/Wino.Mail.Android/Infrastructure/AndroidDialogService.Business.cs`, `src/Wino.Mail.Linux/Views/Account/BusinessSignInDialog.cs`, `src/Wino.Mail.ViewModels/BusinessSignInViewModel.cs`, `src/Wino.Services/WinoAccountProfileService.cs` (`SignInWithBusinessCodeAsync`)

### Manage your Wino Account
- **What:** On the Wino Account page you can:
  - Change or remove your profile photo ("Change photo", "Remove photo").
  - "Edit display name".
  - "Change password".
  - "Sign out".
  - "Delete Wino Account".
  - See your plan and buy Plus, Pro or Wino Intelligence under "Plan and add-ons".
  - Use "Refresh purchases".
- **Where:** All platforms: Settings > Wino Account.
- **Needs:** Signed in.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/WinoAccountManagementPage.xaml`

### Free vs paid
- **What:** Wino Mail is free with up to 3 mail accounts, plus Mail, Calendar, Contacts and To Do. Paid plans are optional: Wino Plus, Wino Pro, the Wino Pro Upgrade and the Wino Intelligence subscription (see [Wino Intelligence overview](#wino-intelligence-overview)). What each plan includes comes from the plan rules in code and the API, not from this guide.
  - Plans bought with a Wino Account follow you to every device where you sign in. A store purchase works without a Wino Account; it belongs to the store account until it is redeemed.
  - When an organization seat includes a plan, the plan cards show "Included with your … seat" and offer nothing to buy.
- **Where:** Settings > Wino Account > "Plan and add-ons": the plan line (the current plan's name), then the Wino Plus card ("Get Plus"), the Wino Pro card ("Get Pro", or "Upgrade to Pro" for Plus owners), the Wino Intelligence card, and "Microsoft Store purchase found" > "Redeem" while a store purchase isn't in the Wino Account yet. On Windows, macOS and iOS the plan line and the Wino Plus and Wino Pro cards also show while signed out, above "What you get with a Wino Account", because store purchases need no Wino Account; "Choose where to buy" then offers the store, and Stripe with Wino Account after signing in. Adding a mail account past the free limit shows "Account Limit Reached" with the plan offers. Settings > Manage Accounts offers a plan when the limit is reached. Settings > General > "AI Features" shows "See plans" when the plan does not include them. Buying works per platform as follows:
  - Windows: "Choose where to buy" between the Microsoft Store and Wino Account web checkout. A Store purchase can be redeemed into the Wino Account. Checkout refusals (for example a plan that is already owned) have their own messages.
  - macOS: the same plan line and Wino Plus and Wino Pro cards; App Store builds show the App Store price next to "Get Plus", "Get Pro" and "Upgrade to Pro". Past the free account limit the "Account Limit Reached" alert shows the plan offers. "Choose where to buy" names the product: App Store builds offer the Apple App Store (and Wino Account checkout where the storefront allows it), the DMG build Wino Account checkout. "Restore Purchases" and "App Store purchase found" (naming the product) are available.
  - iPhone and iPad: "Plan and add-ons" starts with the plan row, then "Wino Plus" and "Wino Pro" rows ("Unlocked" when owned) that open their cards with "Get Plus", "Get Pro" or "Upgrade to Pro" and the App Store price, then Wino Intelligence. Past the free account limit the "Account Limit Reached" alert shows the plan offers; Settings > Manage Accounts shows them under "Wino Plus". Buying uses the Apple App Store, or "Choose where to buy" (naming the product) with "Stripe with Wino Account" where the storefront allows it; "App Store purchase found" names the product to redeem.
  - Android: nothing is sold (no Google Play Billing yet). Settings > Wino Account shows the plan as status rows, signed in ("Plan and add-ons") and signed out: "Plan", "Wino Plus" and "Wino Pro", each "Unlocked", "Included with …" or "Not owned", with a footer that says where plans are sold. "Refresh purchases" works. Past the free account limit, "Account Limit Reached" says a plan is needed and where to buy it, with OK only. Android has no AI Features setting.
  - Linux: Wino Account web checkout only. "Plan and add-ons" shows the plan line under its title, then the Wino Plus row ("Get Plus" with the usage meter, or "Unlocked"), the Wino Pro row ("Get Pro", "Upgrade to Pro" for Plus owners, or "Unlocked") and Wino Intelligence. Past the free account limit, "Account Limit Reached" shows the plan offers.
- **Needs:** Website purchases need a free Wino Account. Store purchases belong to the store account until redeemed.
- **Code:** `src/Wino.Core.Domain/Models/Accounts/WinoPlanRules.cs`, `src/Wino.Core.Domain/WinoLaunch.cs`, `src/Wino.Services/WinoBillingService.cs` (`GetPlanAsync`), `src/Wino.Services/LocalAi/ProLocalAiEntitlement.cs`, `src/Wino.Mail.ViewModels/Common/WinoPlanPurchase.cs`, `src/Wino.Mail.ViewModels/Common/WinoAccountManagementPageViewModel.cs`, `src/Wino.Platform.Windows/Services/MicrosoftStoreService.cs`, `src/Wino.Mail.WinUI/Dialogs/AccountLimitDialog.xaml`, `src/Wino.Mail.WinUI/Dialogs/UnlimitedAccountsPurchaseChannelDialog.xaml`, `src/Wino.Platform.Apple/Services/AppleAppStoreClient.cs`, `src/Wino.Mail.MacOS/Views/Settings/WinoAccountSettings/WinoAccountManagementPageViewController.AddOns.cs`, `src/Wino.Mail.MacOS/Infrastructure/AppKitDialogService.WinoAccount.cs`, `src/Wino.Mail.MacOS/Views/Account/PurchaseChannelSheet.cs`, `src/Wino.Mail.UIKit/Views/Settings/WinoAccountSettings/WinoAccountManagementPageViewController.AddOns.cs`, `src/Wino.Mail.UIKit/Infrastructure/UIKitDialogService.WinoAccount.cs`, `src/Wino.Mail.Linux/Views/Settings/WinoAccount/WinoAccountPage.AddOns.cs`, `src/Wino.Mail.Linux/Infrastructure/GtkDialogService.Purchases.cs`

### Business
- **What:** A Wino Team or Wino Business organization manages Wino Mail for its members: a company signature, shared templates, a company directory and policies the organization's admins set. Each policy, and where the app applies it, is in the "Business:" notes of the features it changes and in `docs/business-architecture.md`. Admins can also make settings stricter for a group; a group can only turn settings on, never off. On the website admins get policy baselines (Essential, Balanced, Strict), each member's policies in effect and policy history. An organization can provide Wino Intelligence to its members; there are no per-person Intelligence controls. Admins and the owner manage members, invites, policies, the company signature and billing on the website; in the app they are treated as any other user, except that they are told when an invoice is overdue.
- **Plans:** an organization is a Wino Team or a Wino Business. Which features it has comes from the organization state the API sends (`features`); the app shows and applies only what the state turns on. A Wino Business member signs in with a work email and a code (see "Sign in with a work email"); a Team member uses a personal Wino Account.
- **Where:**
  - Windows: Settings > Business is titled after the plan, "Wino Team" or "Wino Business", and "Team and Business" without an organization. It shows the organization, your role, seats ("Seats used: x of y") or active accounts ("Active accounts: N", or "N of LIMIT active accounts" with an account limit), as the organization's plan counts them, the policies in effect and every other setting the organization manages, plus what admins can see about you (name, email, role, job details, last check-in and app version, whether app lock is set and how many accounts are outside the allowed domains; never mail, accounts or contacts). It also shows the announcement, the IT support contact, an offer to join when your Wino Account address is on a verified company domain, and your pending invitations; "Join", "Ask to join", "View request" and "View invitations" open the join step of "Sign in with a work email" in the app. When an admin turned your account off, the page says so ("Your admin turned off your account in {organization}. Reach out to your admin.") and nothing of the organization applies. Signed out, it offers "Sign in with a work email" next to "Sign In"; a work email account in no organization reads that it should ask its admin for an invitation, with no plan offers. The announcement and the join offer also show once at the top of the window. After you leave an organization, the page lists the mail accounts on its domains and offers "Remove these accounts…" (after a confirmation naming each address) or "Keep them"; POP3 and local-only accounts are listed for removal in Manage accounts. When the Wino Account session ends, the page asks you to sign in again while the organization's settings keep applying. Admins see "Manage on the website"; members see "Managed by {organization}". "Use for all my accounts" applies the company signature. For 30 days after joining, a Get started card shows the welcome message and the first steps (add your work mail account, set the app lock, use the company signature, add your job details); a welcome notice also shows once at the top of the window. The page also shows the mail footer and which group your signature comes from. Managed settings are grouped by area (Wino Intelligence, app lock, privacy and security, notifications, mail accounts, backup, signature, message list, outgoing and incoming mail, directory); each card opens the settings page that applies it. "This device" shows exactly what the last device report sent and whether anything needs your attention, and the page shows when it last checked. When some managed settings come from your groups, the page names them ("Some of these settings apply to your groups: Sales"). When the organization changes the settings it manages on this device, a notice names what was turned on and off (up to three each, then "and N more"), and the page shows the last change in full until Wino Mail closes. "Send email" to IT support opens Wino's composer. When the organization takes reports of suspicious mail, "Your reports" lists your last reports with IT's verdict, and a notice says when IT reviewed one. When the organization may send practice phishing emails, the page says so and that admins see who clicked a practice link and who reported it. For the owner and admins, while the organization's last invoice is overdue the page says so with its due date, and a notice shows once per app session at the top of the window: the owner's "Pay the invoice" opens the invoice's payment page (or Billing on the website when the API has no link), an admin's "Open billing" opens Billing on the website and says the owner needs to pay. It goes away once the invoice is paid. Members never see billing. When the organization's state does not include a feature, the page leaves out its parts ("This device", "Your reports", the practice notice, the mail accounts card) and what admins can see shrinks to match; without the device report feature the app sends no device report. While a window is open, Wino Mail checks the organization every 15 minutes, and setting the app lock or removing an account updates the device report at once.
  - Website: winomail.app/business (admin panel, invite acceptance, and "Start with Business", where an admin creates the organization), including the Security center (every setting, a protection score, No restrictions to Strict in one click), Reported mail and Phishing practice.
  - macOS, iPhone, iPad, Android and Linux: Settings > Team and Business, titled after the plan as on Windows ("Wino Team", "Wino Business", or "Team and Business" without an organization), with the same states and sections. Signed out it offers "Sign in with a work email" and "Sign in"; signed in without an organization it explains the plans; in an organization it shows the organization ("Manage on the website" for admins), your role, seats or active accounts, IT support (phone, "Send email", the support page), the announcement, Get started for 30 days after joining, the managed settings by area (each opens the settings page that applies it, where the platform has one), the company signature, what admins can see, and Refresh with when the page last checked. When the organization has those features it also shows where to report suspicious mail, "Your reports", the practice notice and "This device". It shows the join offer, pending invitations, the "access turned off" and session notices and, for the owner and admins, the overdue invoice. On macOS, iPhone, iPad and Android, after you leave an organization it offers to remove the organization's mail accounts.
  - The organization's one-time notices (announcement, policy change, welcome, overdue invoice, offboarding, report verdict, join offer) show in the main window's info bar on macOS and Linux, as banners at the top of the window on iPhone and iPad, and as snackbars at the bottom on Android; on iPhone, iPad and Android they show one after another, and "View" opens Settings > Team and Business. Wino Mail checks the organization at start, when it comes back to the foreground or becomes active (if the last check is older than 15 minutes) and every 15 minutes while it runs; on iPhone, iPad and Android only while it is in the foreground.
  - macOS and Linux ask once to set up an app lock the organization requires, and "Block until set" covers the main window with a setup screen (see "App lock"). iPhone, iPad and Android have no app lock: the requirement does not apply there, Get started has no app lock step, and on Android the app lock and backup rows open nothing.
  - App Store builds (macOS from the Mac App Store, iPhone and iPad) hide the web purchase links: "Learn more" and the overdue invoice's "Pay the invoice" or "Open billing" button. "Manage on the website" stays.
  - iPhone and iPad: the page is in the account group under Wino Intelligence. Android: the page follows the mobile settings layout, with info bars for the session, inactive, access turned off, overdue invoice, invitation and announcement states.
- **Needs:** A Wino Account that is a member of an active organization. A Wino Team is started on the website (winomail.app/team/start); a Wino Business organization is created through "Start with Business". Local branch only (feature/business-plan); billing is simulated in Development.
- **Code:** `src/Wino.Services/Organizations/`, `src/Wino.Mail.ViewModels/BusinessPageViewModel.cs`, `src/Wino.Mail.WinUI/Views/Settings/BusinessPage.xaml`, `src/Wino.Mail.MacOS/Views/Settings/BusinessPageViewController.cs`, `src/Wino.Mail.UIKit/Views/Settings/BusinessPageViewController.cs`, `src/Wino.Mail.Android/Views/Settings/WinoAccountSettings/BusinessPageFragment.cs`, `src/Wino.Mail.Linux/Views/Settings/BusinessPage.cs`; architecture in `docs/business-architecture.md`

### Move to a new device
- **What:** One click sends your whole Wino setup to your Wino Account; one click brings it back on the next device ("Move to a new PC in one click").
- **Where:**
  - Windows, macOS, Linux: Settings > Wino Account > "Backup and restore", or Settings > General > Backup and restore > "Wino Account".
  - iPhone, iPad, Android: restore only, from the Welcome screen > "Your Wino Account". Whether these platforms can upload a backup is unverified.
- **Needs:** Wino Account. A sync password protects the backup.
- **Code:** `src/Wino.Mail.WinUI/Dialogs/WinoAccountSyncExportDialog.xaml`, `src/Wino.Mail.WinUI/Dialogs/WinoAccountSyncSecretDialog.xaml`

---

## Accounts

- **Business:** an organization can turn off backup to a Wino Account; backup to a file still works. Windows, macOS and Linux say so on the Backup and restore page.

### Manage Accounts
- **What:** The list of your accounts and account groups. Buttons: "Add Account", "Reorder Accounts", "Create account group", "Import from other mail clients".
- **Where:** All platforms: Settings > Manage Accounts (Import is not on iPhone, iPad or Android).
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountManagementPage.xaml`, `src/Wino.Mail.MacOS/Views/Settings/ManageAccountsPageViewController.cs`, `src/Wino.Mail.Android/Views/Settings/Accounts/ManageAccountsPageFragment.cs`
- **Business:** on Windows, macOS, iPhone, iPad and Android, after you leave an organization, Settings > Team and Business offers to remove the accounts on its domains. Nothing is removed without your confirmation.

### Account name, picture and color
- **What:** Rename the account, change, refresh or remove its profile picture, and pick an "Account color".
- **Where:**
  - Windows, macOS, Linux: Settings > Manage Accounts > (account) > "Edit name, picture and color". On Windows and macOS the "Account color" card shows the current color (or "No color") and opens a grid of colors with "Reset" and "Cancel".
  - iPhone, iPad: Account details; the picture is a detail page, and the name and color are rows at the top.
  - Android: Account details > General. iPhone, iPad and Android pick the account color from a grid of colors with "Reset" right on that page.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountHubPage.xaml`

### Apps used by an account
- **What:** Turn Mail, Calendar, People and To Do on or off for each account.
- **Where:**
  - Windows, macOS, Linux: Settings > Manage Accounts > (account) > "Apps".
  - iPhone, iPad: Account details > Apps. Mail, Calendar, Contacts and To Do each open their own page with a main switch; there are no account tabs on iPhone and iPad.
  - Android: Account details.
- **Needs:** The provider must offer that app (see Supported providers).
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountHubPage.xaml`

### Sign-in and servers
- **What:** Shows the connection state. Here you can "Sign in again", update the password, and edit the server settings (IMAP, SMTP, CalDAV, CardDAV, Exchange "Connection method").
- **Where:**
  - Windows, macOS, Linux: (account) > "Sign-in and servers".
  - iPhone, iPad: Account details > "Server settings" (IMAP and CalDAV settings; Exchange connection and sign-in rows).
  - Android: Account details. IMAP accounts have "Open settings" there; Exchange accounts have password and sign-in rows. This folding-in is inferred and unverified.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountSignInPage.xaml`, `src/Wino.Mail.WinUI/Views/Account/ImapCalDavSettingsPage.xaml`, `src/Wino.Mail.WinUI/Views/Account/ExchangeSettingsPage.xaml`

### Fix sign-in
- **What:** An account that needs you to sign in again shows "Fix sign-in" on its page, plus an item in the navigation pane.
- **Where:** All platforms: the account page and the navigation pane.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.ViewModels/MenuItems/FixAccountIssuesMenuItem.cs`

### Remove an account
- **What:** Removes the account and its data from this device.
- **Where:**
  - Windows, macOS, Linux: (account) > "Remove this account".
  - iPhone, iPad, Android: Account details > "Delete this account".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountHubPage.xaml`

### Account groups
- **What:** Group several accounts under one name, icon and color. With "Combine folders" on, the group becomes one inbox whose Inbox, Sent, Drafts and other common folders are merged (this used to be called linked inboxes). Icons include Billing, Bank, Shipping, Newsletter, Code, Flag, Attachment, Calendar, Chat and Alerts besides the earlier ones.
- **Where:** All platforms: Settings > Manage Accounts > "Create account group", or select a group > "Edit account group". Android picks the icon on its own page, colors are discs, and it reorders group members with Move up and Move down.
- **Needs:** At least 2 accounts.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountGroupDetailsPage.xaml`, `src/Wino.Mail.ViewModels/MenuItems/AccountGroupMenuItem.cs`

### Reorder accounts
- **What:** Change the order of accounts in the navigation pane.
- **Where:** All platforms: Settings > Manage Accounts > "Reorder Accounts".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Dialogs/AccountReorderDialog.xaml`

### Protocol diagnostics (per account)
- **What:** Record the account's server traffic, then "Export protocol logs" ("Save archive") or "Upload to Sentry" for support.
- **Where:**
  - Windows, macOS, Linux: (account) > "Troubleshooting".
  - iPhone, iPad, Android: Account details ("Protocol diagnostics").
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountTroubleshootingPage.xaml`

---

## Mail

### Mail synchronization
- **What:** Wino syncs mail on a schedule and when you refresh.
  - Settings > Mail > Preferences > "Email sync interval" sets the schedule on Windows, macOS and Linux. On iPhone, iPad and Android the system decides when the app runs, and the intervals are fixed.
  - Android has no Sync button; pull to refresh.
  - Per account, "Mail synchronization period" can be widened later; "Downloading older mail…" shows while it works.
- **Where:**
  - Settings > Mail > Preferences.
  - The account's Mail page > "Initial synchronization".
- **Needs:** Widening the period works for Outlook, Gmail and IMAP.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/MailPreferencesPage.xaml`, `src/Wino.Mail.WinUI/Views/Account/AccountMailSettingsPage.xaml`

### Folders
- **What:** The account's folders in the navigation pane. With Personalization > "Folder navigation" set to "All accounts as a tree", every account (and every account group) expands to show its folders in one list; a click on an account only expands or collapses it, and the expanded accounts are remembered on this device. Right-click (or long-press) a folder for: "Pin" / "Unpin", "Rename", "Delete", "Create sub folder", "Empty this folder", "Mark all as read", and "Don't sync this folder".
- **Where:**
  - Windows, macOS, Linux: right-click a folder in the navigation pane.
  - Windows: Shift+F10 or the Menu key on the focused folder. The menu lists only the operations available for that folder.
  - iPhone, iPad: the folder menu in the drawer (Mailboxes). In the tree a tap on an account expands or collapses it.
  - Android: long-press in the drawer (unverified which items show).
- **Needs:** Renaming and deleting work only on folders that are not system folders.
- **Code:** `src/Wino.Services/ContextMenuItemService.cs`, `src/Wino.Mail.ViewModels/MenuItems/FolderMenuItem.cs`

### Pinned folders
- **What:** Pinned folders appear at the top of the account in the navigation pane.
- **Where:** All platforms: folder menu > "Pin". You can also manage them in the account's Mail page > "Customize folder list".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/FolderCustomizationPage.xaml`

### Customize folder list and system folders
- **What:** "Customize folder list" lets you rename, hide and reorder folders. "Configure System Folders" maps Sent, Drafts, Junk, Trash and Archive. "Synchronize" chooses which folders sync.
- **Where:**
  - Windows, macOS, Linux: (account) > Mail > "Folders and organization".
  - iPhone, iPad: Account details > Mail > Folders > "Folder list". Edit turns on the reorder handles; swipe a folder to hide or pin it; press and hold a folder to rename it.
  - Android: Account details > Mail.
- **Needs:** Gmail shows its category tabs as "Categories".
  - Folder color: on Windows, macOS and Linux the "Folder color" button on a folder in "Customize folder list", on iPhone and iPad press and hold a folder in "Folder list" > "Folder color", on Android the palette button on a folder in "Customize folder list". It opens a grid of colors with "Reset" and "Cancel"; the color is kept on this device and drawn behind the folder name in that list and in the folder list (sidebar, Mailboxes drawer, navigation drawer or folder pane). Gmail labels and shared mailbox levels can't get one; Gmail labels keep the colors set on the server.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/FolderCustomizationPage.xaml`, `src/Wino.Mail.WinUI/Views/Account/AccountMailSettingsPage.xaml`

### Virtual folders
- **What:** A virtual folder shows mail from the folders you choose that matches your conditions. Nothing is moved or copied, and nothing changes on the server. Every platform.
  - Sources: "All accounts" or chosen accounts (a wrapping set of account tiles with avatar, name and address, "All accounts" first), and the Inbox, Sent, Archive, "All folders", "Folders named…" (exact name, upper and lower case ignored, optionally with subfolders; a "?" button lists the folders found) or "Pick folders…". "Include Junk, Deleted and Drafts" is off by default.
  - Conditions: "Match" "All conditions" or "Any condition", with the mail filter fields plus unread, flagged and received (Today, Last 7, 30 or 90 days, This year). No conditions shows all mail in the sources.
  - "Start from" offers All inboxes, All unread, Flagged everywhere, From a person, Combine folders by name and Recent attachments.
  - "Icon and colors" picks one of the account group icons and an optional text and background color, each with its own "Reset".
  - In the folder list virtual folders sit above More (one account at a time) or above the accounts (tree), in one shared order. Right-click one for Edit, Move up, Move down, "Show in this account's folder list", "Move back" and "Hide in this account". Mail cannot be dropped on a virtual folder.
  - Opening one lists its mail like any folder, with no strip above it. Rows carry their account and real folder. Synchronize syncs the source folders. Search looks only in its results on this device. A message that stops matching stays until you leave the folder. A deleted or renamed picked folder shows "A source folder is missing.".
  - The unread count on a virtual folder never counts toward the taskbar badge, tiles or notifications.
- **Where:**
  - Windows: Settings > Mail > "Virtual folders" (list, reorder, "New virtual folder"); (account) > Mail > "Folders and organization" > "Customize folder list" has a "Virtual folders" section between Pinned and More, where the pin places a folder in that account's list. Every row there also has Move up and Move down, and Alt+Up and Alt+Down move the focused row.
  - macOS: Settings > Mail > "Virtual folders" (list with Move up and Move down, "New virtual folder"); (account) > "Customize folder list" has the same "Virtual folders" section, and every row there has Move up and Move down. Right-click a virtual folder in the sidebar for its actions.
  - Linux: Settings > Mail > "Virtual folders" (list with drag, Move up, Move down, Edit and Delete, "New virtual folder"); (account) > Mail > "Folders and organization" > "Customize folder list" has the "Virtual folders" section between Pinned and More, with the same row actions as on Windows. Right-click a virtual folder in the sidebar for its menu.
  - Android: Settings > Mail > "Virtual folders" (list with Move up, Move down, Edit and Delete; "New virtual folder" in the app bar); (account) > Mail > "Folder list" has the "Virtual folders" section between Pinned and More, and every row's reorder button offers Move up and Move down. Long-press a virtual folder in the drawer for its actions.
  - iPhone, iPad: Settings > Mail > "Virtual folders" ("+" or "New virtual folder"; tap a folder to edit it, press and hold for Move up, Move down, Edit and Delete, Edit to drag). The editor's "Which folders match" row lists what "Folders named…" finds. In Mailboxes press and hold a virtual folder for its menu. Account details > Mail > Folders > "Folder list" has a "Virtual folders" section between Pinned and More; press and hold a row for Move up, Move down, "Show in this account's folder list", "Move back", "Hide in this account" and "Edit virtual folder" (every real folder row also has Move up and Move down).
- **Needs:** Only mail already synchronized to this device is searched.
- **Code:** `src/Wino.Services/VirtualFolderService.cs`, `src/Wino.Core.Domain/Presentation/VirtualFolderConditions.cs`, `src/Wino.Mail.ViewModels/VirtualFolderEditorPageViewModel.cs`, `src/Wino.Mail.WinUI/Views/Settings/VirtualFoldersPage.xaml`, `src/Wino.Mail.WinUI/Views/Settings/VirtualFolderEditorPage.xaml`, `src/Wino.Mail.Linux/Views/Settings/VirtualFoldersPage.cs`, `src/Wino.Mail.Linux/Views/Settings/VirtualFolderEditorPage.cs`, `src/Wino.Mail.Linux/Views/Mail/MailListView.VirtualFolders.cs`, `src/Wino.Mail.Android/Views/Settings/GeneralAndMail/VirtualFolderEditorPageFragment.cs`


### Message list
- **What:** The list of conversations in a folder. You can:
  - Select several ("Select Multiple", "Select all messages").
  - Use "Filter messages" and "Undo".
  - Drag messages onto folders (Windows, macOS, Linux).
  - Resize the list (Windows: "Resize message list").
  - Open the date jump list (Windows).
  - See where a message of an expanded conversation lives: a message from another folder (Sent, Archive, Deleted) shows that folder's name next to its time (all platforms).
- **Where:** All platforms: Mail.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/MailListPage.xaml`, `src/Wino.Mail.ViewModels/MailListPageViewModel.cs`

### Message list settings
- **What:** These are all on the Message List page:
  - Mail density ("Mail Spacing": Compact, Medium, Spacious).
  - "Show Sender Avatars", with "Gravatar" and "Domain icons (Favicons)", and "Clear cached avatars".
  - "Show Preview Text" and "Clock format".
  - "Show account name in combined account groups".
  - "Hover Actions" (left, center, right).
  - "Swipe Actions" ("Left Swipe", "Right Swipe").
  - "Show group headers" and "Date grouping type". With group headers off, each message shows its date instead of only the time on Windows: the time for today, the weekday within the last week, then the date. macOS, iOS, Android and Linux always show it this way. With group headers on, a message of an expanded conversation from an earlier day than its header shows that date before the time (Windows).
  - "Enable conversation threading" and "Thread item sorting".
  - "Other inbox notice".
  - "Mark as read when moved to Trash".
  - "Configure for" sets quick actions per account; "Use All accounts actions" uses the shared set.
- **Where:**
  - All platforms: Settings > Mail > Message List.
  - Hover actions are on Windows, macOS and Linux only. Density is on every platform, including iPhone, iPad and Android, where a phone that never chose a density starts at Medium.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/MessageListPage.xaml`, `src/Wino.Mail.ViewModels/MessageListPageViewModel.cs`

### Mail actions (context menu)
- **What:** The right-click menu holds these actions:
  - "Retry upload" (local drafts only).
  - "Reply", "Reply all", "Forward".
  - "Archive" / "Unarchive", "Delete".
  - "Move".
  - "Create" > "Task" / "Event".
  - "Set flag" / "Clear flag", "Mark as read" / "Mark as unread".
  - "Snooze", "Ignore conversation", "Block sender".
  - "Remind me if no reply" / "Cancel reminder" (your own sent messages).
  - "Move to Junk" / "Mark as Not Junk".
  - "Move to Focused" / "Move to Other", "Always Move to Focused" / "Always Move to Other".
  - "Pin" / "Unpin", "Category".
  - Expand or collapse the thread.
- **Where:**
  - Windows, macOS, Linux: right-click a message, or use the toolbar.
  - Windows: Shift+F10 or the Menu key on the focused message.
  - iPhone, iPad: long-press enters edit mode. The toolbar has Archive, Delete, Move, Flag and Read; "More" holds the rest. Swipe "More" opens an action sheet.
  - Android: long-press starts multi-select, with a toolbar and a More menu.
  - Focused/Other moves are hidden on Linux.
  - Assigning a category from the list on Android is unverified.
- **Needs:** Focused/Other needs Outlook.
- **Code:** `src/Wino.Services/ContextMenuItemService.cs`, `src/Wino.Core.Domain/Enums/MailOperation.cs`

### Swipe and hover actions
- **What:** Swipe a message, or hover over it, to run the action you chose for that side.
- **Where:**
  - Swipe: all platforms. Android defaults to Archive on the leading side and Delete on the trailing side.
  - Hover: Windows, macOS, Linux.
  - Both are set in Settings > Mail > Message List.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Controls/WinoSwipeControlItems.cs`, `controls/Wino.Mail.Controls.Android/MailList/WinoMailSwipeHelper.cs`

### Snooze
- **What:** Hide a conversation until a time you choose ("Snooze until", e.g. "This weekend" or a custom date and time). It comes back at the top of the folder in a "Back from snooze" group. While waiting, snoozed conversations are in the Snoozed folder ("Nothing is snoozed" when empty). Use "Unsnooze" to bring one back early.
- **Where:**
  - Windows, macOS, Linux: context menu > "Snooze", or the open message's More menu.
  - iPhone, iPad, Android: the list's More actions and the reader's More menu.
- **Needs:** Snooze is stored on this device only. It is not synced to the server or to other devices.
- **Code:** `src/Wino.Services/MailSnoozeService.cs`, `src/Wino.Core.Domain/Entities/Mail/MailSnooze.cs`, `src/Wino.Mail.WinUI/Dialogs/SnoozeMailDialog.xaml`

### Follow-up reminder
- **What:** "Remind me if no reply" on a message you sent ("In 1 day", "In 3 days", "In 1 week" or a picked date and time). The row shows "Reminder if no reply by …". When someone else replies, the reminder goes away. If nobody replied by then, the conversation comes back at the top of the Inbox in the "Back from snooze" group with "No reply yet", and a "No reply yet" notification shows while Wino runs. A reminder fires only after the account synchronized since Wino started, so a reply that is not downloaded yet is not missed. "Cancel reminder" removes it; deleting the message or moving it to Junk does too. Setting one on a message someone already replied to says "No reminder needed".
- **Where:**
  - Windows, macOS: context menu or the open message's More menu > "Remind me if no reply"; in the composer, the "Remind me" option (works with "Send" and "Send later"). On macOS it is in the composer toolbar's Options tab.
  - iPhone, iPad, Android: the list's More actions and the reader's More menu > "Remind me if no reply"; in the composer, More > "Remind me".
  - Linux: context menu or the open message's More menu > "Remind me if no reply"; in the composer, "Remind me" in the toolbar's Options tab (works with "Send" and "Send later"). The "No reply yet" notification shows while Wino runs.
- **Needs:** Stored on this device only. Not synced to the server or to other devices. Auto-replies count as replies.
- **Code:** `src/Wino.Services/MailFollowUpService.cs`, `src/Wino.Core.Domain/Entities/Mail/MailFollowUpReminder.cs`, `src/Wino.Mail.ViewModels/ComposePageViewModel.FollowUp.cs`

### Ignore conversation
- **What:** Archives the conversation and keeps later replies out of the Inbox. "Stop ignoring" undoes it.
- **Where:** All platforms: context menu, or the open message's More menu > "Ignore conversation".
- **Needs:** The conversation must have a thread. Ignoring runs while Wino syncs (Outlook, Gmail, IMAP). Whether Exchange supports it is unverified.
- **Code:** `src/Wino.Services/ContextMenuItemService.cs`, `src/Wino.Core.Domain/Models/Accounts/MailProviderTraits.cs` (`RunsLocalMailRules`)

### Block sender
- **What:** "Block {sender}?" moves new mail from that sender to Junk when it arrives. You can also move their existing Inbox mail. "Unblock sender" reverses it, and blocks show as "Blocked sender: …" mail filters.
- **Where:** All platforms: context menu, or the open message's More menu > "Block sender". On Linux it is in the message menu.
- **Needs:** On Outlook and Exchange the block "Runs on your mail server, also when Wino is closed". Elsewhere it "Runs while Wino syncs this account".
- **Code:** `src/Wino.Mail.WinUI/Dialogs/BlockSenderDialog.xaml`, `src/Wino.Mail.Linux/Views/Dialogs/BlockSenderDialog.cs`
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, an organization can flag senders and domains; Wino shows a warning on their mail ("Flagged by your organization") and asks before opening links. Nothing is moved or blocked by the organization. Their messages also show a warning icon in the message list, and the warning in the reader offers "Report to IT" and Block sender, which is your own action and asks first. A new-mail notification for a flagged sender says so and has no reply buttons (see "Notifications").
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, with the organization's safety tips on (the default), the reader also warns about a first-time sender ("You don't often get email from…"), a domain that looks like a company domain, a colleague's or protected name on an outside address, and mail your mail server could not verify. Only the strongest tip shows, merged with the external-sender warning. These are checked on the device; nothing is moved or blocked.

### Focused Inbox
- **What:** Splits the Inbox into Focused and Other. Messages can be moved between the two, and you can always move a sender's mail to one of them.
- **Where:**
  - Turn it on: (account) > Mail > "Focused Inbox" (Account details on mobile).
  - Switch views: the Focused/Other switch above the list.
- **Needs:** Outlook only.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountMailSettingsPage.xaml`

### Search
- **What:** Search mail. Options:
  - Scope: "Current folder", "Subfolders", "All folders".
  - "Filters": "From", "Subject", "Keywords", "Date", "Read status", "Has attachments", "Flagged".
  - Local search first, then online search on the server on request ("Try online search.").
- **Where:**
  - Windows: the search box above the message list.
  - macOS: the toolbar search (Opt+Cmd+F), with a filters popover.
  - iPhone, iPad: the list search, with a filter sheet.
  - Android: the docked search bar with chips.
  - Linux: the header search with a scope bar, a filter popover and search history.
- **Needs:** Online search depends on the provider.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/MailListPage.xaml`, `src/Wino.Mail.MacOS/Views/Mail/MailListSearchFilterPopover.cs`

### Full-content search
- **What:** Always on, with no setting. After an account's first synchronization, Wino downloads the full content of its synchronized mail in the background and indexes it on the device, so the local search finds the words of the whole message, the people in it and attachment names, in any language, and a name finds every address that person uses. Index results come first, best match first; the keyword search then adds what the index does not have. Chips under the search box show the people and words it searched for ("Burak", "invoice"); removing a chip searches again without that part. Gmail-style operators narrow the search, in any language: `from:`, `to:`, `cc:` and `bcc:` take a name or an address (`from:burak`, `to:"Burak Kaan"`, `cc:ayse@example.com`), `has:attachment` keeps mail with attached files, and `filename:` matches attachment names and types (`filename:pdf`). Each operator shows as its own chip ("From: Burak Kaan Köse", "Has attachment", "File: pdf"); the keyword search runs for the other words, with `from:` and `has:attachment` applied as its sender and attachment filters. Unknown keys are searched as plain words. No AI and nothing leaves the device.
  - The download takes one message at a time: Inbox first, then Sent, Archive, the other folders and shared mailboxes last, newest first in each. Junk, deleted mail, drafts and folders that are not synchronized are skipped, and so is mail older than the account's synchronization range or older than content the user deleted on the Storage page. It waits while the account synchronizes or while an opened message is downloading, while the device has no network, and while the account needs attention (for example a new sign-in); it stops when less than 2 GB is free, and slows down on its own when the provider limits it. Messages of every size are downloaded; one the server reports as larger than 10 MB waits until the smaller ones are done. A message that fails is tried again later (after 1 hour, 6 hours, then daily) behind the others. POP3 accounts are left out.
  - Once a day, while nothing downloads, the downloaded content of mail older than three months that was not opened for a week is removed from the device, if the message is already searchable. It stays in search results, and opening it downloads it again. Flagged, pinned and draft mail is kept.
  - There is no button to delete the search data. Deleting downloaded content on the Storage page removes it from the index too; removing an account removes its entries, and removing the last account deletes the search data.
- **Where:**
  - Windows: the mail list search box; the chips appear under it. There is no settings page.
  - macOS: the toolbar search field; the chips appear in the search bar under it. There is no settings page.
  - Linux: the header search; the chips are removable tokens in the search scope bar at the top of the mail list. There is no settings page.
  - Not on iPhone, iPad or Android.
- **Needs:** A finished first synchronization of the account, a network connection for the download, and an account that does not need attention. Online search is not changed.
- **Code:** `src/Wino.Mail.Search`, `src/Wino.Core/Services/MimeBackfillService.cs`, `src/Wino.Core/Services/MimeDownloadFailure.cs`, `src/Wino.Core/Services/MimeDownloadCoordinator.cs`, `src/Wino.Services/MimeBackfillStore.cs`, `src/Wino.Mail.ViewModels/MailListPageViewModel.AdvancedSearch.cs`, `src/Wino.Mail.Linux/Views/Mail/MailListView.AdvancedSearch.cs`, `src/Wino.Mail.MacOS/Views/Mail/MailListPageViewController.Search.cs`

### Reading pane and reader
- **What:** Shows the open message. It includes:
  - Sender and recipients ("You" for mail sent to any of your aliases). Clicking a name opens the person hub (see "Person hub").
  - Attachments, with "Show all attachments" and "Save all attachments". Forwarded messages show as `.eml` attachments; images used inside the message do not.
  - "Unsubscribe".
  - A Junk banner ("This message is in Junk.").
  - Light or dark message view ("Dark" / "Light").
  - Pop out into a window: Windows, macOS, Linux, and iPad (iPad unverified).
- **Where:** All platforms: open a message.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/MailRenderingPage.xaml`, `src/Wino.Mail.ViewModels/MailRenderingPageViewModel.cs`
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, an organization can mark mail from outside its domains: the reader shows "External sender" above the message. It is a hint, not sender authentication.

### Person hub
- **What:** Everything with one person, gathered when you open it, never while a message is shown. Three tabs:
  - "Overview": the person's addresses (and phones and postal addresses of a saved contact), each with copy, the latest messages and files, and "Meetings" ("Upcoming" and "Recent", with an "Organizer" badge). Actions: "Send mail", "Open in People" for a saved contact or "Add to People".
  - "Messages": the last 20 messages from the person, and the other messages in conversations they wrote in, from all accounts (the account shows when there are several).
  - "Files": the files the person sent, with "Open", "Save" and "Open message". Messages whose content is not on the device yet are downloaded, newest first, up to 30 at a time ("Checking mail for files (n of m)…"); "Look in older mail" continues. Closing the hub does not stop the search, and opening it again shows where it is.
- **Where:**
  - All platforms: click or tap a sender or recipient in an open message.
  - "Show person" in the mail list's item menu (iPhone, iPad and Android: the More menu), in a recipient's menu in the composer, and on an event's attendees and organizer.
  - People: Windows and Linux show the hub's tabs in the contact's details; macOS, iPhone, iPad and Android have a "Show person" button there.
  - Windows, macOS and Linux: a flyout or popover. iPad: a popover. iPhone: a sheet. Android: a bottom sheet.
- **Needs:** Nothing. Files come from messages from that person; downloading needs a connection.
- **Code:** `src/Wino.Core/Services/PersonHubService.cs`, `src/Wino.Mail.ViewModels/PersonHubViewModel.cs`, `src/Wino.Services/MailAttachmentIndexService.cs`, `src/Wino.Mail.WinUI/Controls/PersonHubPanel.xaml`, `src/Wino.Mail.MacOS/Views/Contacts/PersonHubViewController.cs`, `src/Wino.Mail.UIKit/Views/Mail/PersonHubViewController.cs`, `src/Wino.Mail.Android/Views/PersonHub/PersonHubBottomSheet.cs`, `src/Wino.Mail.Linux/Views/PersonHub/PersonHubView.cs`

### Reader actions
- **What:** Choose and reorder the buttons above an open message. Unchecked actions move to the More menu.
- **Where:** All platforms: Settings > Mail > Rendering > "Reader actions".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ReaderActionsPage.xaml`
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, "Report to IT" (on the external-sender, safety-tip and flagged-sender warnings, and in More on Windows, macOS, iPhone, iPad and Android) creates a new message to the organization's report address with the open message attached as an .eml file. You send it yourself; Wino's servers are not involved. The flagged-sender warning also offers Block sender. When the organization takes reports, "Report to IT" first shows what its admins will see (sender, subject, time, sender verification, the sites links go to, attachment names; never the message text), files the report, can move the message to Junk, and can also email the full message to IT. Reporting one of the organization's practice emails says so. With the organization's safety tips on, a link whose text names one site but opens another, a link to a look-alike of a company domain, or a link to a bare IP address always asks first; the warning is at the top of the open-link question.

### Find in message
- **What:** Find text in the open message ("Find in message", with "Previous match", "Next match" and "Close").
- **Where:**
  - Windows: Ctrl+F or "Find".
  - macOS: Cmd+F or the Find command.
  - iPhone, iPad: More > Find, or Cmd+F on iPad.
  - Android: More > Find, or Ctrl+F with a keyboard.
  - Linux: Ctrl+F.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/MailRenderingPage.xaml`, `src/Wino.Mail.Linux/Views/Mail/MailReaderView.Find.cs`

### Print and save a message
- **What:** "Print" a message. "Save As" saves it as a PDF ("Export to PDF") or an .eml file. "View message source" shows the raw message.
- **Where:**
  - All platforms: the reader's actions or More menu.
  - Android has no PDF export; "Save As" saves an .eml file and Print uses the system print dialog.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.MacOS/Infrastructure/MacEngineMailPrintPresenter.cs`, `src/Wino.Mail.Android/Rendering/AndroidMailPrintPresenter.cs`, `src/Wino.Mail.Linux/Infrastructure/LinuxMailPrintPresenter.cs`

### Open .eml files and mail links
- **What:** Open saved .eml files in their own reader window. Wino handles `mailto:` links, which open a new message.
- **Where:**
  - Windows: file associations for .eml and .ics; protocols mailto, webcal and webcals.
  - macOS: opens .eml, .ics and .vcf from Finder, plus mailto and webcal links.
  - Linux: .eml reader window (other associations unverified).
  - iPhone, iPad: .eml reader sheet.
  - Android: unverified.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Package.appxmanifest`, `src/Wino.Mail.MacOS/AppDelegate.Activation.cs`

### Remote content and sender rules
- **What:** Remote images and content are blocked until you choose "Load once" or add a rule. Settings on this page:
  - "Remote content": "Load everything from people in my contacts", "Load everything from people I've written to".
  - "Sender rules": per-sender or per-domain rules that apply on every account on this device. "Edit rule" opens them from a message. On Android, "Add rule" is the top bar action and opens a dialog with the address and the policy.
  - "Links": "Remove tracking parameters from links", "Confirm before opening links", and "Open links in" (a browser per account).
  - "Always show the sender's address next to their name".
  - Junk always blocks all remote content.
  - In a message, the shield button shows how many trackers were blocked and lists the sites they came from, with the tracking service when it is known. "Load once" loads the images but keeps trackers blocked (unless the mode is "Load everything"); "Load them once" loads the trackers too.
- **Where:** All platforms: Settings > Mail > Privacy & security, and > "Sender rules".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/PrivacySecurityPage.xaml`, `src/Wino.Mail.WinUI/Views/Settings/RemoteContentRulesPage.xaml`
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, an organization can block remote images by default: the mode and the auto-load exceptions are locked, "Load once" still works. It can also force "Ask before opening links", "Remove tracking from links" and "Always show the sender's address"; those toggles are locked. It can stop sender-picture lookups at Gravatar and the favicon service (Settings > Message list locks both switches; on Android they are on Settings > Privacy & security) and make Wino never send read receipts (the read receipt choice is locked). Each page that has a managed setting shows a note naming the organization (a banner on iPhone and iPad, an info bar on Android).

### Read receipts
- **What:** When a sender asks for a read receipt, a "Read receipt" card above the message offers "Send", "Don't send" and "Don't ask again". The "Read receipts" setting chooses "Ask every time", "Always send" or "Never send".
- **Where:**
  - The card: all platforms, in the open message.
  - The setting: Settings > Mail > Privacy & security > "Read receipts".
- **Needs:** Gmail and IMAP accounts. Not offered for Outlook, which delivers receipts back to your own Inbox. Exchange is unverified (its provider does not declare read-receipt support).
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/MailRenderingPage.xaml`, `src/Wino.Core.Domain/Models/Accounts/MailProviderTraits.cs` (`SendsReadReceipts`)

### Smart content in messages
- **What:** In messages you get:
  - "Booking and order cards" with action buttons (for example Check in or Track package).
  - "Copy code" for verification codes.
  - Underlined "Dates in messages", which you can add to Calendar or To Do. Dates come from the local model (see [Dates found in messages](#dates-found-in-messages)); without it, on iPhone, iPad and Android, no dates are underlined.
  - "Make web addresses clickable".
  - Copy menus for links, images and tables (tables also as CSV on Mac).
- **Where:**
  - In the open message on all platforms.
  - Settings > Mail > Rendering > "Smart content" (and "Ask before opening the sender's links").
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ReadComposePanePage.xaml`, `src/Wino.Mail.WinUI/Views/Mail/MailRenderingPage.xaml`

### Rendering settings
- **What:** These are all on the Rendering page:
  - "Default font", "Font Family" and "Font Size".
  - "Dark mode for messages", with "How messages are darkened": "Adapt colors (recommended)" or "Invert everything".
  - "Hide earlier messages in replies" and "Fold each earlier message separately".
  - Under "Writing": "Font for new messages", "Reply style", "Composer spellchecker", "Auto-correct", "Spellchecking language", "Suggest contacts when I type @" with "Add contact to", and "Keep formatting when pasting".
  - "Check before sending".
- **Where:**
  - All platforms: Settings > Mail > Rendering.
  - Linux: the page has the sections "Reading", "Smart content", "Writing" and "Related", as on the other platforms; spell checking needs Enchant 2 and a dictionary.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ReadComposePanePage.xaml`, `src/Wino.Mail.Linux/Views/Settings/ReadComposePanePage.cs`

### Mail preferences
- **What:** These are all on the Mail Preferences page:
  - "Startup Item".
  - "Email sync interval" (desktop only).
  - "Undo recent actions", "Undo sending drafts" and "Undo deleting mails".
  - "Mark item as read": "When selected", "When viewed in the reading pane" after a number of seconds, or "Don't automatically mark item as read".
  - "Auto select next item".
  - "Permanent Delete Protection".
  - "Show empty spam folder command".
- **Where:** All platforms: Settings > Mail > Preferences.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/MailPreferencesPage.xaml`

### Compose
- **What:** Write a new message, reply or forward. The composer has:
  - "From" (aliases), "To", "Cc & Bcc", "Subject".
  - Formatting toolbar with links, pictures, tables and emoji.
  - "Attach files", drag and drop on desktop.
  - "Importance".
  - "Request read receipt".
  - "Remind me" if nobody replies (see Follow-up reminder).
  - @mentions ("People to mention"): Windows, macOS and Linux.
  - Recipient suggestions ("Don't suggest this address").
  - Find and replace.
  - Spell check.
  - Drafts autosave; "Discard".
  - "Pop out" into its own window (Windows, macOS, Linux).
  - Light or dark editor.
- **Where:** All platforms: "New Mail" (Windows navigation pane, Mac File menu Cmd+N, the mobile floating button), or Reply / Forward.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/ComposePage.xaml`, `src/Wino.Mail.ViewModels/ComposePageViewModel.cs`, `src/Wino.Mail.Linux/Views/Mail/Compose/`
- **Business:** on Windows, an organization can ask before mail leaves the company: Send and Send later list the recipients outside its domains and ask to confirm. It can also ask before a message goes to 20 or more people (To and Cc).
- **Business:** on Windows, macOS, iPhone, iPad and Android, an organization can keep undo send on at 10 seconds; Settings > Mail > Preferences says so and locks Undo send and its wait.
- **Business:** on Windows, colleagues from the company directory are suggested as recipients, labeled with the organization's name.
- **Business:** on Windows, the organization's groups are suggested as recipient lists and expand to their members.
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, an organization can add a footer to the end of mail you send, to all mail or only to mail leaving the company. It is added when the message is sent and is not shown in the editor; the composer says when it will be added. On macOS and Linux the notice has the footer text as its tooltip; on iPhone, iPad, Android and Linux closing the notice hides it for that draft.

### Draft upload retry
- **What:** If a draft can't reach the server, it stays local with "Draft upload failed". Use "Retry upload" or "Send to server".
- **Where:** All platforms: the composer, and the message context menu.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/ComposePage.xaml`

### Send later
- **What:** The composer's Send button has a menu with "Send later", which asks for a date and time. Outlook and Exchange (EWS and MAPI) accounts hand the message to the server, which sends it at that time even when Wino is closed. On Outlook accounts the message stays in Drafts with a "[Scheduled]" tag until then; opening it shows "Scheduled to send …" with "Cancel sending", which makes it an editable draft again, and no other actions; its row has no context menu, swipe or hover actions (all platforms). On Android a long press still selects it, but the selection toolbar's actions are disabled; on Linux the action bar's are. On Exchange (EWS and MAPI) it can't be cancelled from Wino. Other accounts keep the draft with "Scheduled for …" in the message list and "Scheduled to send …" with "Cancel schedule" in the composer; Wino sends it at that time, or at its next start if it was closed. A failed send leaves the draft with "Scheduled send failed". Signed or encrypted messages can't be scheduled on those accounts.
- **Where:**
  - Windows, macOS: the arrow beside "Send" in the composer.
  - iPhone, iPad: touch and hold "Send".
  - Android: touch and hold "Send", or the composer's More menu.
  - Linux: the arrow beside "Send" in the composer.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.ViewModels/ComposePageViewModel.SendLater.cs`, `src/Wino.Core/Services/ScheduledSendDispatcher.cs`, `src/Wino.Mail.WinUI/Views/Mail/ComposePage.xaml`
- **Business:** the organization's footer is added when the message is sent.

### Check before sending
- **What:** When you select Send, Wino points out "Pictures without a description", "Text colors that are hard to read" and "Messages too large for your account". You can always send anyway.
- **Where:** All platforms: Settings > Mail > Rendering > "Check before sending".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ReadComposePanePage.xaml`

### Reply style
- **What:** How the original message appears in replies: "Header block (Outlook style)" or "Quoted (On … wrote:)". Forwards always show the full header.
- **Where:** All platforms: Settings > Mail > Rendering > "Reply style".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ReadComposePanePage.xaml`

### Signatures
- **What:** Create signatures per account and choose which one new messages and replies use. The composer has a "Signature" picker with "Manage signatures".
- **Where:**
  - Windows, macOS, Linux: (account) > Mail > "Signature".
  - iPhone, iPad, Android: Account details > Mail > "Signature".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/SignatureManagementPage.xaml`, `src/Wino.Mail.MacOS/Views/Dialogs/SignatureEditorSheet.cs`
- **Business:** on Windows, the organization's company signature appears as "Company signature" in every account's list, filled with your details and the account's address. It is read-only. The organization can make it the default for every account, including new ones; the default pickers are then locked, and a message can still use another signature. macOS, iPhone, iPad, Android and Linux show the same note on the Signatures settings and lock the signature switch and the default pickers.
- **Business:** the company signature can differ per group; you get your group's.

### Email templates
- **What:** Save reusable messages ("New template") and insert one from the composer's "Template" picker.
- **Where:**
  - All platforms: Settings > Mail > Email Templates.
  - The composer picker shows only when templates exist.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/EmailTemplatesPage.xaml`, `src/Wino.Mail.WinUI/Views/Settings/CreateEmailTemplatePage.xaml`
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, an organization's shared templates appear in the template list, marked "From your organization", and the composer's picker. They are read-only (the editor says so and offers no Save or Delete), never backed up, and removed when you leave the organization. macOS and Linux also leave Delete out of the list.
- **Business:** shared templates can be limited to groups.

### Aliases
- **What:** Send from other addresses of the same mailbox. You can add, sync, copy, set a primary address and delete aliases. "Sender Display Name" is set per account.
- **Where:**
  - Windows, macOS, Linux: (account) > Mail > "Sending" > "Aliases".
  - iPhone, iPad, Android: Account details > Mail > "Aliases". On Android, "Sync aliases" is in the top bar for accounts that can sync aliases, and "Add alias" is the other bar action.
- **Needs:** Outlook, Gmail and Exchange read aliases from the server. For IMAP you add them yourself.
  - The address of each shared mailbox added to an Outlook account is listed as an alias. It can't be deleted or made primary here; removing the shared mailbox removes it.
  - Windows: an alias the server sends from your main address instead shows "Sent from your main address".
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/AliasManagementPage.xaml`, `src/Wino.Mail.WinUI/Dialogs/CreateAccountAliasDialog.xaml`

### Shared mailboxes
- **What:** Read and send mail from mailboxes your organization shares with you, such as a team or support address. You add a mailbox by its email address, with an optional name; Wino checks access before adding it. Its folders appear under the account in the folder list, and mail moves only within the same mailbox. "Rename" changes the name shown in the folder list and as the sender name. "Remove" removes the mailbox, its folders and its mail from this device only. The mailbox's node in the folder list is pinned by default, below the pinned folders; "Unpin" moves it with its folders into "More", and "Pin" brings it back. Right-click the node for "Pin" / "Unpin", "Rename" (the local name only), "Create folder" (a top-level folder in that mailbox), "Mark all as read" (its Inbox) and "Shared mailbox settings".
- **Where:**
  - Windows: (account) > Mail > "Sending" > "Shared mailboxes". The node menu: right-click the shared mailbox in the navigation pane, or Shift+F10 or the Menu key on it.
  - macOS: (account) > Mail > "Sending" > "Shared mailboxes" in the Settings window, after "Aliases". The node menu: right-click the shared mailbox in the sidebar.
  - iPhone, iPad: Account details > Mail > "Shared mailboxes", after "Aliases"; "+" in the bar adds a mailbox, and each mailbox's "…" menu has "Rename…" and "Remove". The node menu: touch and hold the shared mailbox in the Mailboxes drawer.
  - Android: Account details > Mail > "Sending" > "Shared mailboxes", after "Aliases"; "+" in the top bar adds a mailbox, and each row's "…" menu has "Rename…" and "Remove". The node menu: touch and hold the shared mailbox in the navigation drawer (phone) or the folder pane (tablet).
  - Linux: (account) > Mail > "Sending" > "Shared mailboxes" in the Settings window, after "Aliases"; each mailbox row has "Rename" and "Remove". The node menu: right-click the shared mailbox in the sidebar, or Shift+F10 or the Menu key on it.
  - All of these: the address is in the composer's From list.
- **Needs:** An Outlook work or school account that has been given access to the mailbox. New mail in a shared mailbox arrives on the normal sync schedule, without instant notifications.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/SharedMailboxesPage.xaml`, `src/Wino.Mail.ViewModels/SharedMailboxesPageViewModel.cs`

### Append sent messages to Sent folder
- **What:** Saves a copy of each sent message in the Sent folder, for servers that don't do it themselves.
- **Where:** (account) > Mail > "Append messages to Sent folder" (Account details on mobile).
- **Needs:** IMAP (unverified which providers show it).
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountMailSettingsPage.xaml`

### Automatic replies
- **What:** "Send automatic replies" while you're away. You can set a time period ("Only send during a time period"), which turns them on and off by themselves. While they are on, the message list shows "Automatic replies are on" with "Turn off".
- **Where:**
  - Windows, macOS, Linux: (account) > Mail > "Automatic replies".
  - iPhone, iPad, Android: Account details > Mail.
  - Turning them off from the message list works on Windows, macOS, iPhone and iPad; on Android and Linux it is unverified.
- **Needs:**
  - Outlook: asks for an extra mailbox-settings permission the first time.
  - Exchange: EWS and MAPI connections.
  - Gmail: shows "Managed in Gmail" with "Open Gmail settings".
  - Other account types: "Automatic replies are not available for this account type."
- **Code:** `src/Wino.Core/Services/AutomaticReplyService.cs`, `src/Wino.Mail.WinUI/Views/Account/AccountMailSettingsPage.xaml`

### Mail filters (rules)
- **What:** Rules that act on incoming mail. Each rule runs either at the provider or in Wino. Blocked senders show up here too.
- **Where:**
  - Windows, macOS, Linux: (account) > Mail > "Mail filters".
  - iPhone, iPad, Android: Account details > Mail > "Mail filters".
- **Needs:** Server-side rules: Outlook and Exchange. Rules that run in Wino: Outlook, Gmail and IMAP, while Wino syncs.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/MailFiltersPage.xaml`, `src/Wino.Mail.WinUI/Views/Settings/MailFilterEditorPage.xaml`

### Categories
- **What:** Colored categories on messages. Assign them from the context menu ("Category"), manage them per account (Add, Edit, Delete, favorite), and see favorites in the navigation pane.
- **Where:**
  - Assign: the context menu "Category".
  - Manage: (account) > Mail > "Categories" (Account details on mobile).
- **Needs:** Outlook and Exchange categories sync with the server. For other accounts they stay on this device (unverified for Gmail labels).
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/MailCategoryManagementPage.xaml`, `src/Wino.Mail.ViewModels/MenuItems/MailCategoryMenuItem.cs`

### S/MIME signing and encryption
- **What:** Sign and encrypt messages with certificates. In the composer: "S/MIME Signature" and "S/MIME Encryption". In settings: "My certificates" (Import, Export, Remove) and "Recipient certificates". Received messages show signed and encrypted badges.
- **Where:**
  - Windows, macOS, Linux: Settings > Mail > Signature and Encryption.
  - iPhone, iPad, Android: not available.
- **Needs:** A certificate.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/SignatureAndEncryptionPage.xaml`, `src/Wino.Mail.Linux/Views/Mail/Compose/ComposeView.Smime.cs`
- **Business:** the organization's footer is added before the message is signed or encrypted.

### Meeting invitations in mail
- **What:** Invitations show a card with "Accept", "Tentative" and "Decline" (with an optional message), "Open in calendar" and remove from calendar.
- **Where:** All platforms: the open message.
- **Needs:** Outlook and Gmail answer through their calendar. IMAP accounts answer by email when CalDAV is set up. On Linux, answers for IMAP+CalDAV accounts send no reply to the organizer (known gap).
- **Code:** `src/Wino.Mail.Linux/Views/Mail/MailInvitationCard.cs`, `src/Wino.Mail.Android/Views/Mail/MailReaderFragment.Invitation.cs`

### Create a task or event from a message
- **What:** Turn a message into a task or an event. The new item keeps a "Linked" reference back to the mail.
- **Where:** All platforms: context menu or the reader > "Create" > "Task" / "Event". Shortcut Ctrl+Shift+T (Cmd on Mac) for a task.
- **Needs:** The account has Calendar or To Do available.
- **Code:** `src/Wino.Services/ContextMenuItemService.cs`, `src/Wino.Mail.ViewModels/Links/ConnectedItemsCoordinator.Tasks.cs`

### Storage
- **What:** "Scan local data folder", then "Delete all MIME content" or "Delete old MIME content" (older than 1 month, 3 months, 6 months or 1 year).
- **Where:** All platforms: Settings > Mail > Storage.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/StoragePage.xaml`

### Unread badges
- **What:** Choose which accounts and folders count toward the app icon badge ("Include in app icon badge", "Configure"). "Open unread badge location on launch" opens the counted folder when you launch the app.
- **Where:**
  - All platforms: Settings > Mail > Unread badges.
  - Android: the account switches are under "Count on app icon", and each account has its own page for its counts.
  - Windows taskbar and Mac Dock: open-on-launch works there only.
  - Linux: the badge rows are hidden.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/UnreadBadgeSettingsPage.xaml`, `src/Wino.Mail.WinUI/Views/Settings/AccountUnreadBadgePage.xaml`

### Agenda in the title bar
- **What:** A title bar button opens the "Agenda" over the page you are on: a "New event" button and your events for the next 7 days, with join links.
- **Where:**
  - Windows: the title bar in Mail, Calendar, People and Settings, grouped with Daily briefing.
  - macOS: the toolbar in Mail, Calendar, People and To Do, grouped with Daily briefing.
  - Linux: the header in Mail, Calendar, People and To Do, grouped with Daily briefing.
  - Turn it on or off: Settings > Calendar > Preferences > "Agenda in the title bar".
  - iPhone, iPad, Android: not available. Calendar has its own list view instead.
- **Needs:** An account with Calendar. It is offered by default when Calendar is available.
- **Code:** `src/Wino.Mail.ViewModels/Shell/ShellSidePaneKind.cs`, `src/Wino.Mail.WinUI/Views/Calendar/CalendarPreferenceSettingsPage.xaml`

### Jump List (Windows)
- **What:** Folders and actions in the taskbar Jump List.
- **Where:**
  - Windows only: (account) > Mail > "Jump List".
  - Mac has a similar Dock menu with New Mail, New Event and Quick folders.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountMailSettingsPage.xaml`, `src/Wino.Mail.MacOS/AppDelegate.Dock.cs`

---

## Calendar

### Calendar views
- **What:** Day, Week / Work week, and Month views. There is a Today button, a mini month in the sidebar, and calendars with color toggles. A "Tasks due in these days" strip shows tasks with due dates.
- **Where:**
  - Windows, macOS, Linux: Calendar mode. Week and Work week share one toolbar button.
  - Year view: Windows, macOS and Linux, the Year button after Month (Linux: also Alt+5, and Year in the view drop-down of a narrow window); iPhone and iPad, Year in the view menu after Month. All 12 months of one year fitted to the window without scrolling, with today highlighted and no events; a date opens it in Day view and a month name opens it in Month view. Android: Year in the date sheet after Month (phones: tap the range title) and the Year segment after Month in the period header (tablets). On Windows, macOS and Linux the arrows change the year; on iPhone, iPad and Android a horizontal swipe does (also the date selector on iPhone and iPad, the header arrows on Android tablets), and "Show as list" / the agenda list is not offered in Year.
  - iPhone, iPad: the Calendar tab, with Day, Week, Month and Year, plus Work week on iPad, and "Show as list" (agenda).
  - Android: Day, Week, Month and Year with an agenda toggle on phones; tablets add Work week.
  - Week number: an option, "Week number" in Calendar Preferences, off by default. When on, Windows shows the calendar week ("CW 49") next to the date range in Day, Week and Work week; a range that crosses weeks shows "CW 52–1", and Month shows none. It follows the region's week rule and "First day of week". macOS shows "CW 49" after the date range in the calendar toolbar, iPad after the date in the calendar title, Android after the range title (phones) or in the period header (tablets), in Day, Week and Work week; Month and Year show none. Linux shows it after the date range in the calendar toolbar in Day, Week and Work week. iPhone shows "Week 49" in the date panel, whether or not the option is on.
- **Needs:** An account with Calendar.
- **Code:** `src/Wino.Mail.WinUI/Views/Calendar/CalendarPage.xaml`, `src/Wino.Core.Domain/Enums/CalendarDisplayType.cs`

### Create and edit events
- **What:** A quick event popup ("Event name", "All day", "Location", "More details") or the full editor. The full editor has:
  - Calendar, "Show as", "Reminder", "Private", "Time zone".
  - "Repeat" (recurrence), "Location", an online meeting link, "Notes".
  - "Attendees" ("Invite someone") and "Attachments".
- **Where:**
  - All platforms: Calendar > New event, or click an empty slot.
  - Drag to move or resize: Windows, macOS, Linux.
  - Android has no drag and no custom recurrence editor.
- **Needs:** The online meeting link depends on the provider (unverified which ones).
- **Code:** `src/Wino.Mail.WinUI/Views/Calendar/CalendarEventComposePage.xaml`, `src/Wino.Mail.WinUI/Controls/Calendar/CalendarPeriodControl.Input.cs`

### Event details and responses
- **What:** Event details show the title, date and time, location, repeat rule, description, people and attachments, with "Join Online", "Accept", "Tentative" and "Decline", "Show as", "Reminder" ("Customize reminders..."), "Edit Series", "Add follow-up task", "Print" and "Delete".
- **Where:**
  - All platforms: open an event.
  - It opens in a separate window on Windows, macOS, Linux and iPad (iPad unverified).
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Calendar/EventDetailsPage.xaml`

### Print the calendar
- **What:** "Print calendar":
  - "Layout": "Agenda list" or a month grid.
  - "Date range": "Current view", "This week", "This month" or "Custom".
  - "Include": "Description", "Declined events".
  - "Print in color", or "Save as PDF".
  - A single event can be printed from its details.
- **Where:**
  - Windows, macOS, Linux: the calendar toolbar's More menu > Print.
  - iPhone, iPad: Print calendar sheet.
  - Android: the app bar overflow.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Dialogs/CalendarPrintDialog.xaml`

### Calendar settings
- **What:** Three places:
  - Preferences: "Overlapping events", "Calendar sync interval", "Show tasks on the calendar" (off by default), "Agenda in the title bar", "Week number" (off by default), "Group calendar accounts", "Startup account", "New Event button behavior".
  - Rendering: "First day of week", "Working days", "Highlight working hours", "Hour height", "Current time line", "Clock format", day header format.
  - Per calendar ("Calendar Account Settings"): "Account Color", "Enable Synchronization", "Default Show As Status", "Default reminder", and the account's "Primary Calendar".
- **Where:**
  - All platforms: Settings > Calendar > Preferences / Rendering.
  - Per calendar: (account) > Calendar (Account details on mobile).
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Calendar/CalendarPreferenceSettingsPage.xaml`, `src/Wino.Mail.WinUI/Views/Calendar/CalendarRenderingSettingsPage.xaml`, `src/Wino.Mail.WinUI/Views/Account/AccountCalendarSettingsPage.xaml`

### Calendar sources
- **What:** Calendars come from:
  - Outlook and Microsoft 365.
  - Google Calendar.
  - Exchange (experimental).
  - CalDAV, including iCloud, Yahoo, Fastmail and others.
  - Local calendars.
  - Subscribing to `webcal:` links and opening .ics files: Windows and macOS. Other platforms are unverified.
- **Where:** Add account, or (account) > "Apps" > Calendar.
- **Needs:** Nothing.
- **Code:** `src/Wino.Providers.Dav/`, `src/Wino.Providers.Outlook/`, `src/Wino.Providers.Gmail/`

---

## Contacts (People)

### Contacts
- **What:** A list of contacts with a detail view. From a contact you can "Send mail", "Edit contact", "Delete contact", mark a favorite, add it to a list or "Remove from this list", and set categories. Other features:
  - Address books, with "New address book" (on the server for CardDAV, or on this device).
  - Address lists.
  - Categories.
  - Favorites.
- **Where:**
  - Windows, macOS, Linux: People mode.
  - iPhone, iPad: the Contacts tab (Call, FaceTime and Send mail on the card).
  - Android: the Contacts tab (All and Favorites chips on phones; address books pane on tablets).
- **Needs:** An account with contacts (Outlook, Google, Exchange, CardDAV) or a local account.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ContactsPage.xaml`, `src/Wino.Mail.MacOS/Views/Contacts/`, `src/Wino.Mail.Android/Views/Contacts/`
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, People lists your organization's directory and its groups under the organization's name, read-only, while the organization shares it. "Save to my contacts" opens the contact editor prefilled from a directory entry. Directory entries have no favorite star, Edit or Delete on macOS, iPhone, iPad, Android and Linux, and no favorite, list or category actions on iPhone, iPad and Linux.

### Edit a contact
- **What:** Full contact editor:
  - Photo, "Identity" (name fields, "Nickname", "File as").
  - "Email addresses", "Phone numbers".
  - "Work" (company, department, job title, office).
  - "Postal addresses".
  - "Personal details" (birthday, website).
  - "Instant messaging", "Relations".
  - "Lists", "Categories", "Notes".
  - "Save to" chooses the address book.
- **Where:** All platforms: "Add Contact" / "Edit contact". It is a full-screen sheet on iPhone.
- **Needs:** Writing a photo back works for Outlook, Google and Exchange.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ContactEditPage.xaml`

### People settings
- **What:** "Save new contacts to", "Display names as", "Sort contacts by", and "Suggested recipients" ("Clear").
- **Where:**
  - All platforms: Settings > People > Preferences.
  - Per account: (account) > People ("Address books", "Categories").
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ContactsPreferenceSettingsPage.xaml`, `src/Wino.Mail.WinUI/Views/Account/AccountPeopleSettingsPage.xaml`

### vCard files
- **What:** Opening .vcf files.
- **Where:**
  - macOS: from Finder.
  - Linux: opens .vcf files.
  - Windows: no .vcf association.
  - There is no vCard import or export command on any platform (unverified).
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.MacOS/AppDelegate.Activation.cs`

---

## To Do

### Tasks and lists
- **What:**
  - Smart views: "My Day", "Important", Tasks, and "Flagged mail".
  - Your own lists and groups.
  - "Add task".
  - Filters ("Active", "Completed", "All") and "Sort by" (Importance, Due date, Added to My Day, Alphabetically, Creation date, Manual). Each list and smart view remembers its filter and sort on this device.
  - "Suggestions" for My Day.
  - Multi-select actions ("Mark completed", "Mark important", "Delete selected tasks").
- **Where:**
  - Windows, macOS, Linux: To Do mode.
  - iPhone, iPad: the To Do tab with a quick-add bar.
  - Android: chips on phones; a pane on tablets.
- **Needs:** An account with To Do (Microsoft To Do, Google Tasks, Exchange, CalDAV) or a local account.
- **Code:** `src/Wino.Mail.WinUI/Views/ToDo/ToDoPage.xaml`, `src/Wino.Mail.ViewModels/ToDoPageViewModel.cs`

### Task details
- **What:**
  - "Steps" ("Add step").
  - "My Day".
  - "Due date" (Today, Tomorrow, Next week).
  - Reminder (Later today, Tomorrow morning, Next week, "Pick a date and time").
  - Repeat: Daily, Weekdays, Weekly, Monthly, Yearly, Custom.
  - Priority, "Categories", "Notes", and "Linked" items.
  - "Move task to...".
  - "Delete task".
- **Where:**
  - All platforms: select a task.
  - Android: full screen on phones, a pane on tablets. Android has steps, My Day, due date and notes; whether it has repeat and reminder is unverified.
- **Needs:** Steps need a provider with checklist steps (Microsoft To Do, Google Tasks, CalDAV).
- **Code:** `src/Wino.Mail.WinUI/Views/ToDo/ToDoPage.xaml`, `src/Wino.Core.Domain/Models/Tasks/TaskFields.cs`

### Flagged mail view
- **What:** Flagged messages appear as tasks. "Complete and clear the flag" clears the flag in Mail.
- **Where:**
  - Windows, macOS, Linux: To Do > "Flagged mail".
  - iPhone, iPad, Android: not available.
- **Needs:** Nothing.
- **Code:** `src/Wino.Core.Domain/Interfaces/IPlatformCapabilities.cs` (`FlaggedMailTaskView`)

### List options
- **What:** "Rename list", "Copy list to", "Export tasks" ("Export as iCalendar (.ics)", "Export as CSV (.csv)"), "Import tasks", "Print list", "Email list", "Delete list".
- **Where:**
  - Windows, macOS, Linux: list "Options" / "List options".
  - iPhone, iPad: list options with rename, delete, Print list and Email list; import and export are unverified.
  - Android: unverified.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/ToDo/ToDoPage.xaml`

### To Do settings
- **What:** "New task goes to", "Start view", "Completed tasks", "Play completion sound", "Confirm before deleting".
- **Where:**
  - All platforms: Settings > To Do > Preferences.
  - Per account: (account) > To Do ("Task lists").
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ToDoPreferenceSettingsPage.xaml`, `src/Wino.Mail.WinUI/Views/Account/AccountToDoSettingsPage.xaml`

---

## App modes

### Switching apps
- **What:** Wino has four apps in one window: Mail, Calendar, People (Contacts) and To Do.
- **Where:**
  - Windows, Linux: the app switcher at the bottom of the navigation pane.
  - macOS: the app switcher, or View > Mail / Calendar / Contacts / To Do (Cmd+1 to Cmd+4).
  - iPhone, iPad: the tab bar.
  - Android: the bottom navigation, the rail, or the mode card.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Controls/AppModeSwitcherControl.xaml`, `src/Wino.Mail.ViewModels/Shell/ShellModeActivator.cs`

### Show or hide app modes
- **What:** Choose which modes appear in the app switcher. Modes that none of your accounts provide are hidden automatically. The last visible mode can't be hidden.
- **Where:** Settings > General > Personalization > "App modes" (presence on iPhone, iPad and Android is unverified).
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/PersonalizationPage.xaml`

### Separate taskbar entries per mode (Windows)
- **What:** Each mode can have its own taskbar icon. "Keep taskbar icon when switching modes" turns this off.
- **Where:** Windows only: Settings > General > General.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/AppPreferencesPage.xaml`

---

## Wino Intelligence

### Wino Intelligence overview
- **What:** An optional monthly subscription. It covers the daily briefing, smart labels and priority, summaries, translations, rewrites, and Wino Assistant. Allowances as the app states them:
  - 2,500 indexed messages a month (smart labels and the briefing).
  - 200 summaries a month.
  - 300 translations a month.
  - 150 rewrites a month.
  - Wino Assistant: 200 requests a month, 50 of them spoken.
  - Usage shows as "Usage - {used}/{limit} used"; "This month's allowance … is used up" when one runs out.
- **Where:** All platforms: Settings > Wino Intelligence ("Get Wino Intelligence", "Subscribe", "Manage subscription").
- **Needs:** A Wino Account and the subscription. The page also explains the subscription to signed-out users. Android offers sign-in and "Learn more" but no checkout.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/WinoIntelligencePage.xaml`, `src/Wino.Core.Domain/Models/Intelligence/IntelligenceOfferCatalog.cs`
- **Business:** an organization can turn Wino Intelligence off for everyone or for a group. The API refuses AI requests; on Windows the Intelligence pages say so, on Linux Settings > Wino Intelligence says so and hides Subscribe, and on Android Settings > Wino Account shows it as a notice at the top. Settings > Team and Business lists it among the managed settings on every platform.
- **Business:** an organization can provide Wino Intelligence to its members; there are no per-person controls. On Windows, Settings > Wino Account shows "Included with {organization}" without Buy, Renew or Manage subscription (a member who also pays for a personal AI Pack reads "Your own Wino Intelligence subscription isn't used while {organization} provides it."; one bought through the Wino Account keeps Manage subscription, one bought in the App Store is pointed to the Apple Account's subscriptions instead), Settings > Wino Intelligence shows "Provided by {organization}", and Settings > Business shows "Provided by {organization}", "Not provided; you can use your own subscription" or "Turned off by {organization}". When the monthly allowance is used up, Intelligence stops until the next month and every surface (Settings > Wino Account, the reader, mail intelligence, the assistant and the voice bubble) says "You've used this month's Wino Intelligence. It resets on {date}." (without the date when the app doesn't know it), never that it resets on a renewal date. On Linux, Settings > Wino Account shows the same texts and hides Buy and Renew the same way. On Android, the Wino Intelligence row of Settings > Wino Account reads "Included with {organization}". macOS, iPhone and iPad get the same texts from the shared view model; their pages have not been checked with an organization that provides Intelligence.

### AI provider access (consent)
- **What:** Nothing is processed until you allow "AI provider access" ("Allowed" / "Not allowed") and turn on indexing for at least one mailbox. You can withdraw the permission at any time ("Review privacy policy").
- **Where:**
  - All platforms: Settings > Wino Intelligence > "Privacy".
  - A consent sheet opens the first time.
- **Needs:** Wino Intelligence.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/WinoIntelligencePage.xaml`, `docs/mail-intelligence.md`

### Smart Labels
- **What:** Labels and priority on incoming mail ("Labels in the mail list", "Needs reply").
- **Where:**
  - Per mailbox: "Index this account's mail", "What gets indexed" ("Pick folders", "Choose what to index"), "New mail" ("Automatic" or "On-demand"), "Cancel indexing", "Include in daily briefing", and "Indexed data on this device" ("Delete").
  - Path: Settings > Wino Intelligence > "Smart Labels and Daily Briefing" > (account), or (account) > Mail > "Smart Labels".
  - A single message can be indexed from the reader ("Index message").
- **Needs:** Wino Intelligence and AI provider access. The website says up to 10 mailboxes; the app's limit is unverified. With AI Features, mail the on-device model reads that Intelligence will classify automatically keeps no local labels (see [Smart labels on this device](#smart-labels-on-this-device)); the two work together, Intelligence adding better labels and priority on top.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/MailClassificationPage.xaml`, `src/Wino.Mail.WinUI/Views/Account/WinoIntelligenceManagementPage.xaml`, `src/Wino.Mail.WinUI/Views/Account/IntelligenceCoveragePage.xaml`

### Daily briefing
- **What:** Every day Wino picks the messages that matter and sums each one up, with the next step ready (for example Pay invoice or Track shipment).
- **Where:**
  - Windows: the title bar button, in Mail, Calendar, People and Settings.
  - macOS: the toolbar, in Mail, Calendar, People and To Do.
  - iPhone, iPad: the button with the sun icon at the top of the side menu, in Mail, Calendar, People and To Do.
  - Android: the app bar action in Mail, Calendar, People and To Do; a bottom sheet on phones, a side sheet on tablets.
  - Linux: the header button, in Mail, Calendar, People and To Do.
  - All platforms: also from Settings > Wino Intelligence > "Smart Labels and Daily Briefing" > "Open daily briefing".
- **Needs:** Wino Intelligence, with Smart Labels indexing on.
- **Code:** `src/Wino.Mail.MacOS/Views/Extras/DailyBriefingPanelViewController.cs`, `src/Wino.Mail.Linux/Views/Extras/DailyBriefingPanel.cs`, `src/Wino.Mail.Android/Views/Extras/AndroidDailyBriefingPresenter.cs`

### Summaries and translations
- **What:** "Summarize" and "Translate" in the open message's Wino Intelligence header. Translate has "Source language", "Target language" and "Show original". "Default translation language" and "Summary language" are set on the Wino Intelligence page.
- **Where:**
  - Windows, macOS, iPhone, iPad, Linux: the reader.
  - Android: summarize is in the reader; the reader's intelligence card is not built.
- **Needs:** Wino Intelligence; each use counts against the monthly allowance.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/MailRenderingPage.Insights.cs`

### Rewrite
- **What:** "Rewrite" a draft for tone and clarity, then "Keep" or "Regenerate".
- **Where:** The composer on Windows, macOS, iPhone, iPad and Linux. Android is unverified.
- **Needs:** Wino Intelligence.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/ComposePage.xaml`, `src/Wino.Mail.Linux/Views/Mail/Compose/ComposeView.Rewrite.cs`

### Wino Assistant
- **What:** Type or speak a request ("find a message", "move mail", "add an event or task") and Wino does it from a floating bubble. Settings:
  - "Voice shortcut", "Typing shortcut".
  - "Microphone" ("Test").
  - "Bubble position" (not on Linux: Wayland lets the compositor place the bubble).
  - "How Wino answers".
  - "Run requests without asking".
- **Where:**
  - Windows, macOS: Settings > Wino Intelligence > "Wino Assistant", plus the global shortcuts.
  - Linux: Settings > Wino Intelligence > "Wino Assistant". The desktop owns the keys (GlobalShortcuts portal): Wino proposes Ctrl+Alt+P to speak and Ctrl+Alt+A to type, the page shows the keys the desktop assigned, a switch per shortcut and "Change in system settings". Without the portal the same keys work while Wino Mail is in front. The microphone needs PulseAudio or PipeWire (libpulse).
  - iPhone, iPad, Android: not available.
- **Needs:** Wino Intelligence. 200 requests a month, 50 spoken. When the spoken requests are used up, or an organization's monthly allowance is used up, the bubble keeps what was typed and heard and switches to typing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/VoiceControlSettingsPage.xaml`, `src/Wino.Mail.MacOS/AppDelegate.Voice.cs`, `src/Wino.Mail.Linux/Infrastructure/Voice/`, `src/Wino.Mail.Linux/Views/Settings/Intelligence/VoiceControlSettingsPage.cs`

### What Wino remembers
- **What:** The assistant's memory of people, accounts, folders and defaults. You can review it, "Forget" items, "Delete everything", and turn on "Sync across devices" (password protected).
- **Where:** Windows, macOS and Linux: Settings > Wino Intelligence > Wino Assistant > "What Wino remembers".
- **Needs:** Wino Intelligence.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/VoiceBrainPage.xaml`, `src/Wino.Mail.Linux/Views/Settings/Intelligence/VoiceBrainPage.cs`

---

## Local AI

### AI Features
- **What:** One switch, "AI Features" ("Wino's own small language model ran on your machine to provide better user experience across the app"), on by default. It turns Wino's on-device models on or off; today it covers the attachment content check, the dates found in messages and the checks when you send. The text model is built into the app and reads all seven supported languages (English, Turkish, German, Russian, Spanish, French and Italian) at once, so there is no language choice and nothing is downloaded. Nothing is sent to a server and there is no consent dialog. When the device cannot run the models the card shows "AI Features aren't supported on this device." (warning) or "AI Features couldn't start on this device." (error), and the switch is disabled. Without the plan entitlement, Windows, macOS and Linux show a notice with "See plans", which opens Settings > Wino Account.
- **Where:**
  - Windows: Settings > General > General > "AI Features".
  - Linux (x64): Settings > General > "AI Features".
  - macOS (Apple silicon): Settings > General > "AI Features". Intel Macs have no card.
  - iPhone and iPad: no switch; the device runs the attachment content check when the plan entitlement allows it.
  - Android: no.
- **Needs:** The plan entitlement (`ILocalAiEntitlement`), and a device that can run ONNX Runtime: Windows x64 or ARM64, macOS on Apple silicon, Linux x64, iPhone and iPad. The models ship inside the app (`Models/Nlu` for the text model, about 37 MB, and `Models/Magika`); Android ships neither. Opening the page starts the runtime once, so a device that cannot run it shows the message right away. Turning the switch off unloads the models; Windows also unloads them when it reports high memory use, and macOS when the system reports memory pressure.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/AppPreferencesPage.xaml`, `src/Wino.Mail.MacOS/Views/Settings/AppPreferencesPageViewController.cs`, `src/Wino.Mail.Linux/Views/Settings/AppPreferencesPage.cs`, `src/Wino.Mail.Rendering.Apple/MailEngineMemoryPressure.cs`, `src/Wino.Mail.ViewModels/AppPreferencesPageViewModel.cs`, `src/Wino.Services/LocalAi/WinoAiServices.cs`, `src/Wino.Services/LocalAi/LocalAiAvailability.cs`, `src/Wino.Services/LocalAi/WinoAiRuntimeState.cs`, `src/Wino.Services/LocalAi/LocalAiService.cs`, `src/Wino.Mail.WinUI/App.LocalAi.cs`, the Wino.AI packages (repository Wino-AI)

### Smart labels on this device
- **What:** Wino's local model reads every mail whose content is downloaded, once, and stores what it found: the smart labels Finance, Newsletter, Receipt, Security, Shipping, Social and Travel, and the dates, times, people and places in the current message. The mail list shows the labels as the same chips Wino Intelligence uses; when Intelligence later processes a message, its labels replace the local ones. Mail Wino Intelligence is going to classify gets no local labels, only its dates, people and places: that is mail in a folder under "What gets indexed" of an account with Smart Labels indexing on and "New mail" set to "Automatic", while the subscription is active and its monthly allowance is not used up. On-demand accounts, other folders and users without Intelligence keep local labels; when indexing is turned off, a folder leaves the selection or the subscription or allowance ends, the next catch-up pass gives that mail its local labels. Mail already on the device is read by a catch-up pass a few minutes after the app starts (and once more after an app update brings a new model); new mail is read about 10 seconds after it is downloaded, in batches. The model is loaded only while a batch runs and is dropped when the batch ends; opening a mail that was read never loads it again. Important, Action, priority and the daily briefing stay with Wino Intelligence. A local "potential junk" score is stored but not shown.
- **Where:**
  - Windows: the mail list rows.
  - macOS (Apple silicon) and Linux: the mail list rows (pending check).
  - iPhone and iPad: only mail that is opened; pending check.
  - Android: no.
- **Needs:** AI Features on and available, and the local model on the device; no Wino Intelligence. IMAP, Gmail and Outlook accounts (Exchange and POP3 mail has no message identity for the store). Turning AI Features off hides the local chips without deleting them.
- **Code:** `src/Wino.Services/LocalAi/LocalMailAnalysisService.cs`, `src/Wino.Services/MailIntelligenceStore.cs`, `src/Wino.Services/MailService.cs` (`HydrateIntelligenceMetadataAsync`), `src/Wino.Mail.ViewModels/MailListPageViewModel.cs`, `src/Wino.Mail.ViewModels/Helpers/StoredInsightPlacement.cs`, `src/Wino.Mail.Rendering/EngineMailMessageReader.Insights.cs`

### Dates found in messages
- **What:** After a message is drawn, Wino shows the dates its local model found in the message, with the time the message was sent as "now" ("Friday" is the Friday after it was sent). A downloaded mail is read once and its dates are stored (see [Smart labels on this device](#smart-labels-on-this-device)); only the current message is read, so dates in quoted history are not underlined. A message opened from a file is read when it is shown. Dates, times and ranges it is fairly sure of (50% or more) are underlined (Settings > Mail > Rendering > "Dates in messages"). A time written next to a day belongs to it and is underlined with it as one date ("Friday at 3pm"); a time written alone falls on the day the message was sent; "in 10 minutes" is not underlined. Clicking or right-clicking one shows the date ("Friday, December 11, 2026, 3:00 PM", a range "… – …") with "Add to calendar", "Create task" and "Copy". Add to calendar opens a new event: the whole days of a date or range, or the time with the written end, else one hour.
- **Where:**
  - Windows: the reading pane and pop-out reader.
  - macOS (Apple silicon): the reading pane and pop-out reader.
  - Linux: the reading pane and pop-out reader.
  - iPhone, iPad and Android: no (no local model; there is no rule-based fallback).
- **Needs:** AI Features on and available, the local model on the device, and "Dates in messages" on.
- **Code:** `src/Wino.Mail.Rendering/EngineMailMessageReader.Insights.cs`, `src/Wino.Mail.ViewModels/Helpers/DetectedDateMapping.cs`, `src/Wino.Mail.ViewModels/MailRenderingPageViewModel.ActionCards.cs`, `src/Wino.Mail.WinUI/Views/Mail/MailRenderingPage.Insights.cs`, `src/Wino.Mail.MacOS/Views/Mail/MailRenderingPageViewController.ContextMenu.cs`, `src/Wino.Mail.Linux/Views/Mail/MailReaderView.ContextMenu.cs`

### Suggestion pills
- **What:** While you type, the local model reads the text and shows what it found as pills, about half a second after you stop typing. The model loads when the box gets focus (Windows) and is dropped 30 seconds after the last use. A pill is off until you click it; nothing changes on its own. A pill that is on shows a checkmark and a filled accent background; one that is off is an outline. New pills pop in as they appear; pills still found after more typing stay put.
  - To Do quick add: the due date and time, the repeat, and Important. The pills that are on set the new task's due date (with its time as the reminder), repeat and priority, and their words leave the title ("Call the bank tomorrow at 8 PM every week important" becomes "Call the bank every week", Important, due tomorrow at 8:00 PM).
  - Quick event popup: "When" (the day and time, a range or a length) and "Location". Clicking fills the popup's date, start and end time or Location; clicking again puts the earlier values back. The pill's words leave the title when you save or choose More details.
- **Where:**
  - Windows: To Do > above the "Add a task" box; Calendar > quick event popup, above "Event name". The pill colours come from the selected theme.
  - macOS (Apple silicon): the same two places, in the accent colour.
  - Linux: the same two places, in the accent colour.
  - iPhone, iPad and Android: no.
- **Needs:** AI Features on and available, and the local model on the device.
- **Code:** `src/Wino.Mail.ViewModels/Suggestions/SuggestionPillSet.cs`, `src/Wino.Mail.ViewModels/ToDoPageViewModel.QuickAddPills.cs`, `src/Wino.Mail.ViewModels/Calendar/CalendarPageViewModel.QuickEventPills.cs`, `src/Wino.Mail.WinUI/Controls/SuggestionPillBar.xaml`, `src/Wino.Mail.WinUI/Styles/WinoPill.xaml`

### Checks when you send
- **What:** In the mail composer the local model reads your own text (not the quoted message or the signature).
  - Dates and times you write get a dotted underline about half a second after you stop typing. Right-clicking one shows the date with "Add to calendar" (a new event with the subject; the draft is saved first) and "Create task".
  - At Send, when the text mentions an attachment and nothing is attached (pictures in the text do not count), "Check before sending" lists "No attachment" ("The message mentions an attachment, but nothing is attached.") with "Attach files"; "Send anyway" sends.
  - After Send, when the text promises something by a day ("I'll send the report by Monday"), an info bar "Message sent" offers "Create task due Mon, December 14". It closes after a few seconds, when you open another message or composer, or at the next Send.
- **Where:** Windows, macOS (Apple silicon) and Linux: the composer. On macOS the offer is the inline bar at the top right of the window. iPhone, iPad and Android: no.
- **Needs:** AI Features on and available, and the local model on the device. The attachment check also needs Settings > Mail > Rendering > "Check before sending"; the task offer does not.
- **Code:** `src/Wino.Mail.Rendering/EngineMailEditorSession.Analysis.cs`, `src/Wino.Mail.ViewModels/ComposePageViewModel.LocalAi.cs`, `src/Wino.Mail.ViewModels/ComposePageViewModel.DraftChecks.cs`, `src/Wino.Mail.WinUI/Rendering/EngineMailEditorView.ContextMenu.cs`, `src/Wino.Mail.WinUI/Dialogs/DraftCheckDialog.xaml`, `src/Wino.Mail.WinUI/ShellWindow.xaml.cs` (keyed info bar), `src/Wino.Mail.MacOS/Views/Mail/Compose/MacEngineEditor.ContextMenu.cs`, `src/Wino.Mail.MacOS/Infrastructure/AppKitDialogService.Rendering.cs`, `src/Wino.Mail.MacOS/Infrastructure/MacInfoBarMessageRelay.cs`, `src/Wino.Mail.MacOS/Infrastructure/InlineInfoBarPresenter.cs`

---

## Notifications

### Mail, calendar and To Do notifications
- **What:** Alerts for new mail, calendar reminders and to-do reminders. Options:
  - "Notify for", "Show in the notification".
  - "Include shared mailboxes", under "Notify for" (on by default): new mail in an Outlook shared mailbox or in an IMAP folder another user shares follows "Notify for" like your own folders (its Inbox counts as an Inbox). When off, shared mail raises no notification.
  - "First quick action", "Second quick action".
  - "Play notification sound".
  - "Default reminder", "Default snooze duration".
  - Per-account overrides ("Use defaults" / "Customise").
  - "Reset notification settings".
- **Where:**
  - All platforms: Settings > General > Notifications.
  - Per account: (account) > Mail > "Notifications".
  - Android uses one notification channel per account, plus calendar and alert channels.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/NotificationSettingsPage.xaml`, `src/Wino.Mail.ViewModels/Common/NotificationSettingsPageViewModel.cs`
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, a new-mail notification for a sender the organization flagged says so ("{organization} flagged this sender") and has no Reply, Reply all or Forward buttons. On iPhone and iPad this applies to notifications the app creates itself; alerts the notification extension builds from WinoRelay pushes do not have the line yet.

### Snooze notifications and quiet hours
- **What:** "Snooze all notifications" for 30 minutes, 1 hour, 2 hours, "Rest of the day", "Until tomorrow, 8:00" or "Until I turn it back on". "Quiet hours" set a daily window ("Quiet from", "to", "Repeat on"). "Snooze automatically while presenting" waits while you share your screen (Windows and macOS).
- **Where:**
  - All platforms: Settings > General > Notifications.
  - macOS: also the menu bar companion > "Snooze notifications".
  - Android: "Snooze" is one menu under Pause (Off, then the presets). "Quiet hours" opens its own page, where the switch turns the window on and off.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/NotificationSettingsPage.xaml`

### Hide notification content
- **What:** Notifications for an account show only how many new messages arrived. Sender, subject, preview and event details stay hidden.
- **Where:** (account) > Mail > "Hide notification content" (Account details on mobile).
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountMailSettingsPage.xaml`
- **Business:** on Windows, macOS, iPhone, iPad, Android and Linux, an organization can limit notifications to the sender's name, also for accounts with their own notification settings; the content choice offers only the allowed levels, is locked when one level is left, and says the organization manages it. On iPhone and iPad the WinoRelay alerts follow the same limit.

### Live notifications (push relay)
- **What:** Get updates as soon as mail reaches your server, instead of waiting for the next sync ("Realtime Push Notifications"). If live updates drop, the page shows "Live updates are disconnected" with "Reconnect now".
- **Where:**
  - Windows: Settings > General > Notifications > "Realtime Push Notifications".
  - iPhone, iPad: always on. "Send test notification" is on the Notifications page, and new-mail alerts show the real sender and subject, as far as the notification content setting allows: when the account or the user's organization shows the sender only, the alert has no subject or preview, and when it shows nothing the alert stays the generic "New mail".
  - macOS: live updates over a socket while the app runs (no push).
  - Android: Firebase push is built but not yet relied on (unverified).
  - Linux: not available yet.
- **Needs:** Nothing. No Wino Account is needed (the owner confirmed it was dropped; the "Sign in to your Wino Account to use live notifications." string and `PushRelayAvailability.SignInRequired` are leftovers).
- **Code:** `src/Wino.Core.Domain/Enums/PushRelayEnums.cs`, `docs/push-relay-design.md`, `src/Wino.Mail.iOS.NotificationService/NotificationService.cs`
- **Business:** on Windows, an organization can turn WinoRelay off: mail then syncs on your intervals, the switch is locked, and this device's relay registration is removed. macOS, iPhone, iPad, Android and Linux show the same note on Settings > Notifications; Linux, which has no relay connection yet, also locks the switch. Your own choice comes back when the policy lifts.

---

## Desktop integration

### Companion (system tray / menu bar)
- **What:** A small "Wino at a glance" window. It shows calendar events, unread messages (with Mark read and Archive), tasks ("My Day" or "Based on due date") and favorite contacts, and has a "Global companion shortcut".
- **Where:**
  - Windows: Settings > General > Companion; open it from the tray icon.
  - macOS: same page; open it from the menu bar icon. Right-click the icon to open Wino Mail or Wino Calendar.
  - Other platforms: not available.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/CompanionSettingsPage.xaml`, `src/Wino.Mail.MacOS/Infrastructure/MacStatusItemController.cs`

### Widgets and Live Tiles (Windows)
- **What:** Four Windows widgets ("Wino Mail", "Wino Calendar", "Wino To Do", "Wino People") on the Widgets Board, and Live Tiles on the Wino Mail, Wino Calendar and Wino To Do Start entries, each showing its own mode ("Show on the tile": Mail, Calendar, To Do; "Pin to Start" pins Wino Mail). The Mail tile shows the unread count when small or medium, the newest unread mail when wide, and the newest three with sender, subject and preview when large. The "Privacy" setting hides details for accounts that hide notification content.
- **Where:** Windows only: Settings > General > Widgets / Live Tiles.
- **Needs:** The Widgets Board needs Windows 11. Live Tiles show only on Windows 10's Start menu.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/WidgetsLiveTilesSettingsPage.xaml`, `src/Wino.WidgetHost/WinoWidgetProvider.cs`

### Startup and close behavior
- **What:** "Start minimized when you sign in" (launch at sign-in), "App close behavior" (keep running in the tray or menu bar), "Store update notifications" (Windows), and "Display Language".
- **Where:**
  - Settings > General > General on every platform.
  - Launch at sign-in: Windows, macOS, Linux.
  - Close behavior: Windows, macOS.
  - Android's General page has display language only.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/AppPreferencesPage.xaml`, `src/Wino.Core.Domain/Models/Settings/SettingAvailability.cs`

### Dock, Services and quick actions
- **What:**
  - macOS: Dock badge and Dock menu (New Mail, New Event, Quick folders). Files dropped on the Dock icon or sent from the Services menu become attachments.
  - iPhone, iPad: home-screen quick actions "New Mail", "New Event", "New Task".
- **Where:** As above.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.MacOS/AppDelegate.Dock.cs`, `src/Wino.Mail.UIKit/Infrastructure/UIKitQuickActionItems.cs`

### Updates and What's New
- **What:** "What's New" shows the highlights of each version. Windows, macOS and Linux show each highlight with a picture of their own app and leave out a highlight their platform does not have; iPhone, iPad and Android show every highlight with the Windows picture. Update options:
  - Windows: an "Update available" bar with "Update and restart" (sideload builds); the Store updates Store installs.
  - macOS: "Check for Updates…" (DMG).
  - Linux: "Check for Updates…".
- **Where:**
  - Settings > General > About > "What's New", on all platforms.
  - Linux: also the header "More" menu.
- **Needs:** Nothing.
- **Code:** `src/Wino.Services/WhatsNewService.cs` (platform filter and picture lookup), `src/Wino.Mail.WinUI/Assets/WhatsNew` (notes, Windows pictures, `macos/` and `linux/` pictures), `src/Wino.Mail.WinUI/Views/Misc/WhatsNewPage.xaml`, `src/Wino.Platform.Windows/Services/AppInstallerUpdater.cs`, `src/Wino.Mail.MacOS/AppDelegate.Updates.cs`

---

## Personalization

### Themes and appearance
- **What:**
  - "Element Theme" (light, dark, system).
  - "Accent Color" ("Use my system accent color").
  - "Application themes": a gallery, plus "Create custom theme" with a wallpaper and colors.
  - "Icon style" (colorful or monochrome).
  - "App switcher style".
  - "Window Backdrop" (Windows).
  - "Folder navigation": "One account at a time" (the default) or "All accounts as a tree". Windows and macOS (an expandable card holding the choice and "Compact account menu"), Linux (two choice cards above "Compact account menu"), Android (a "Folder navigation" row opening the two choices and "Compact account menu"), iPhone and iPad (a choice row directly above it).
  - "Compact account menu": account rows show only the name, in both folder navigation layouts. It sits with the Folder navigation choice on every platform.
  - "Hide Wino account button in title bar" (Windows).
- **Where:** All platforms: Settings > General > Personalization. Backdrop and the title bar button are Windows only.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/PersonalizationPage.xaml`, `src/Wino.Mail.WinUI/Views/Settings/ApplicationThemeGalleryPage.xaml`, `src/Wino.Mail.WinUI/Views/Settings/ApplicationThemeEditorPage.xaml`

### Settings search
- **What:** Search all settings pages by name and keyword.
- **Where:** The Settings search box on Windows, macOS, Android and Linux. iPhone and iPad are unverified.
- **Needs:** Nothing.
- **Code:** `src/Wino.Core.Domain/Models/Settings/SettingsNavigationItemInfo.cs` (`Search`)

---

## Privacy & security

### App lock
- **What:** Wino asks you to unlock each time its window opens, also from the system tray. "Unlock with" offers Windows Hello or a "Wino Mail PIN" (4 to 12 digits). If you forget the PIN, the only way back in is to reset Wino Mail's data. "Read-only notifications" can keep arriving while Wino is locked.
- **Where:**
  - Windows: Settings > General > App lock (Windows Hello or PIN).
  - Linux: Settings > General > App lock (PIN only).
  - macOS: Settings > General > App lock (PIN only, no Touch ID). The lock covers the main window, hides the toolbar and every other Wino window (Settings, pop-outs, the companion) until the PIN is entered; closing the main window to the menu bar locks it again. Read-only notifications have only Dismiss.
  - iPhone, iPad, Android: not available.
- **Needs:** Working secure storage on the device.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/AppLockPage.xaml`, `src/Wino.Mail.WinUI/Views/AppLockScreenPage.xaml`, `src/Wino.Mail.Linux/Views/AppLock/`, `src/Wino.Mail.MacOS/Views/AppLock/`, `src/Wino.Mail.MacOS/Infrastructure/MacAppLockCoordinator.cs`
- **Business:** on Windows, macOS and Linux, an organization can require the app lock: the app asks once to set it up, and the lock cannot be turned off while the policy is on (the App lock page says so). It can also keep Wino Mail closed until the lock is set: the main window shows a setup screen (new PIN, repeat, "Turn on app lock", "Sign out of Wino Account") instead of the shell; signing out of the Wino Account lifts it. On Windows a new window opens on the setup page, and until the lock is set notifications name no sender or subject and their actions do nothing; on macOS the setup screen covers the main window; on Linux it replaces the shell at start, and the prompt also shows on the Welcome page. A requirement that arrives while Wino Mail runs asks once. iPhone, iPad and Android have no app lock, so the requirement does not apply there.

### Attachment safety (Windows)
- **What:** "Check attachments with Windows Security before opening" and "Warn before opening files that can run programs".
- **Where:** Windows only: Settings > Mail > Privacy & security > "Attachments".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/PrivacySecurityPage.xaml`
- **Business:** an organization can keep both attachment checks on; the toggles are locked in Privacy & security (Windows, macOS, iPhone, iPad, Android and Linux). It can also block attachments that can run programs: opening and saving them is refused in the reader, the composer and event details. With the organization's safety tips on, web pages (.html, .svg) and documents with macros (.docm, .xlsm and similar) ask before opening.

### Attachment content check
- **What:** Wino checks what an attachment really contains (Magika, on the device). When the content does not match the file's extension, the attachment shows a warning and opening it asks first ("File type doesn't match"). When the check is not available nothing is shown.
- **Where:**
  - Windows: the reading pane, compose, and calendar event details and compose.
  - macOS: compose only, on Apple silicon.
  - iPhone and iPad: compose only.
  - Android and Linux: no.
- **Needs:** The plan entitlement, and AI Features on where the switch exists (Settings > General > General on Windows). Without the entitlement there is no check on any platform.
- **Code:** `src/Wino.Services/ContentTypeDetectionService.cs` (Magika from the Wino.AI package), `src/Wino.Services/AttachmentFileService.cs`, `src/Wino.Mail.ViewModels/Common/Attachments/AttachmentViewModelBase.cs`

### Privacy & security page
- **What:** Remote content, sender rules, links, sender address display, read receipts and attachments in one place. There are also links to "Notification content", "Signatures & encryption" and Wino Intelligence privacy.
- **Where:** All platforms: Settings > Mail > Privacy & security.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/PrivacySecurityPage.xaml`

### Credential storage
- **What:** Account passwords and tokens are stored in the system's secure storage:
  - Windows: DPAPI.
  - macOS, iPhone, iPad: Keychain.
  - Linux: the Secret Service (libsecret). If no keyring is running, Wino shows a "keyring unavailable" alert.
  - Android: unverified.
- **Where:** Not a setting.
- **Needs:** Linux needs a Secret Service keyring.
- **Code:** `src/Wino.Platform.Linux/` (`LibsecretSecureItemStore.cs`), `src/Wino.Platform.Apple/`

---

## Keyboard shortcuts

### Keyboard shortcuts
- **What:** Configurable shortcuts per mode. You can add, edit, turn off or delete them, and "Reset to Defaults". Ctrl is Cmd on the Mac.
  - **Mail defaults:**
    - Ctrl+N new mail
    - Ctrl+Shift+A archive
    - Ctrl+U read/unread
    - Ctrl+Shift+G flag
    - Ctrl+Shift+V move
    - Ctrl+R reply
    - Ctrl+Shift+R reply all
    - Ctrl+Enter send
    - Ctrl+Shift+T create task from mail
    - Delete deletes
  - **Calendar, People, To Do defaults:** Ctrl+N new event / contact / task, Delete deletes.
  - **Fixed shortcuts:**
    - Ctrl+F find in the open message.
    - Ctrl+Shift+V pastes plain text in the composer (Windows).
    - Right and Left expand and collapse a conversation in the message list; Right on an expanded conversation moves to its first message, and Left on a message moves back to its conversation (Windows).
    - Cmd+, opens Settings on macOS; Ctrl+comma on Linux.
    - Cmd+1 to Cmd+4 switch modes on macOS.
    - Opt+Cmd+F searches on macOS.
  - **Global shortcuts** (Windows, macOS): the companion shortcut and the Wino Assistant voice and typing shortcuts. On Linux the Wino Assistant shortcuts (Ctrl+Alt+P, Ctrl+Alt+A) go through the desktop's GlobalShortcuts portal and also work as fixed keys while Wino Mail is in front.
- **Where:**
  - Windows, macOS, Linux, iPad: Settings > General > Keyboard Shortcuts.
  - iPhone, Android: not available.
- **Needs:** A hardware keyboard.
- **Code:** `src/Wino.Services/KeyboardShortcutService.cs`, `src/Wino.Mail.WinUI/Views/Settings/KeyboardShortcutsPage.xaml`, `src/Wino.Mail.Linux/Infrastructure/LinuxKeymap.cs`

---

## Troubleshooting

### Logs and diagnostics
- **What:** "Enable Logs", then "Share" or "Upload Logs" to send them to support with your "Diagnostic ID". The About page also has links to Website, GitHub, Discord Channel, "Rate in Store", "Donate via PayPal" and Privacy Policy.
- **Where:** All platforms: Settings > General > About > "Diagnostics".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/AboutPage.xaml`

### Per-account protocol logs
- **What:** See "Protocol diagnostics" under Accounts.
- **Where:** (account) > Troubleshooting (Account details on mobile).
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountTroubleshootingPage.xaml`

### Sign-in problems and app passwords
- **What:**
  - An account that needs attention shows "Fix sign-in".
  - Providers that block normal passwords need an app password: iCloud, Yahoo Mail, AOL, AT&T Mail, Fastmail, Mail.ru, Yandex, Zoho.
  - Some need a setting changed at the provider first: GMX, Mail.com and WEB.DE need IMAP turned on; Comcast needs third-party access allowed.
  - NetEase 163 and QQ Mail need an authorization code; T-Online needs a separate email password; Proton Mail needs Proton Mail Bridge.
  - Setup shows the hint and a help link for the provider.
  - A server with an untrusted certificate shows a certificate trust prompt.
- **Where:** Add account and "Sign-in and servers".
- **Needs:** Nothing.
- **Code:** `src/Wino.Services/Configuration/known-imap-providers.json` (`setupHint`, `appPasswordHelpUrl`), `src/Wino.Mail.WinUI/Views/SpecialImapCredentialsPage.xaml`

### Sync problems
- **What:**
  - A folder that doesn't sync shows "Disabled Folder: This folder is disabled for synchronization."; turn it back on in "Customize folder list" / "Synchronize".
  - Live notifications show "Live updates are disconnected" with "Reconnect now".
  - "Can't find what you are looking for? Try online search." searches the server.
- **Where:** The message list, Settings > General > Notifications, and the account's Mail page.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/MailListPage.xaml`, `src/Wino.Mail.WinUI/Views/Settings/NotificationSettingsPage.xaml`

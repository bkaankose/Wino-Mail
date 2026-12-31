# Wino Mail feature guide

This is the detailed guide to every user-visible feature of Wino Mail as the code has it today: where each feature is
on every platform, its UI labels, what it needs and where its code is. The public website docs in the Wino-Account-Web
repository (`content/docs`) are written from it, so it is the source of truth for what the apps do. For a quick view
of which features exist on which platform, see the matrix in [feature-map.md](feature-map.md).
Any change that adds, moves, renames or removes a user-visible feature updates this guide and the matrix in the same
commit.

Platforms: Windows, macOS, iPhone, iPad, Android, Linux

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
  | App lock | yes | no | no | no | yes |
  | Keyboard Shortcuts | yes | yes | iPad only | no | yes |
  | Backup and restore | yes | yes | no | no | yes |
  | Signature and Encryption (S/MIME) | yes | yes | no | no | yes |
  | Wino Assistant | yes | yes | no | no | yes |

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
  - Windows: Microsoft Store, or a sideload package that updates through App Installer. A beta sideload installs next to it.
  - macOS: Mac App Store, or a notarized DMG that updates itself with Sparkle (app menu > "Check for Updates…"). A beta DMG replaces the installed app and keeps its data.
  - iPhone and iPad: App Store (release status unverified).
  - Android: Google Play is the target. Not published yet; the app is tested from local APKs.
  - Linux (amd64 only): `.deb`, an Arch Linux package and a Fedora RPM. Header "More" menu > "Check for Updates…"; on Arch it opens the download page.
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
  - The review step ("Choose what this account is used for") opens with the account name as its headline: a large field with the placeholder "Name this account" (on macOS, iOS, Android and Linux also the line "Only you see this name. It tells your accounts apart in Wino."), with the color button beside it. There is no default name. The Continue or "Sign in with …" button stays enabled; pressing it without a name (or with a name another account already has) shakes the field and shows it in red with the reason ("Enter a name for this account." or "An account with the same name already exists.") until the name is changed.
- **Needs:** More mail accounts than the free limit need a plan (see Free vs paid).
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountSetupPage.xaml`, `src/Wino.Mail.ViewModels/Data/AccountSetupNavigation.cs`, `src/Wino.Core.Domain/Constants.cs` (`FreeAccountLimit = 3`)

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

### Import mail from an Outlook data file
- **What:** Reads an Outlook data file (.pst or .ost) and uploads its mail to an account you pick. The folders of the file are created below one new folder, with the original dates, read state, flags and attachments. Contacts, calendars, tasks and notes in the file are not imported.
- **Where:**
  - Windows, macOS, Linux: Settings > General > Backup and restore > "Import mail" > "Choose file". The dialog shows "Account", "New folder for the imported mail" and "Folders to import". Progress and "Cancel" stay on the page, and the import continues when you leave it.
  - iPhone, iPad, Android: not available.
- **Needs:**
  - An Outlook, Gmail, IMAP or Exchange (EWS or MAPI) account. POP3 and Exchange ActiveSync accounts cannot receive imported mail.
  - An Outlook account asks for one more permission the first time, the same one as moving mail from another account.
  - Close Outlook first when it has the file open.
- **Good to know:**
  - The mail uses the storage of the account's server.
  - Importing the same file into the same folder again skips the mail that is already there, so a cancelled import continues.
  - Mail older than the account's synchronization range is uploaded but not shown in Wino; the dialog says so.
  - "Deleted Items" of the file is not picked at first.
- **Code:** `src/Wino.Core/Services/MailFileImport/MailFileImportService.cs`, `src/Wino.Core/Services/MailFileImport/Pst/`, `src/Wino.Mail.WinUI/Dialogs/MailFileImportDialog.xaml`, `src/Wino.Mail.MacOS/Infrastructure/AppKitDialogService.MailFileImport.cs`, `src/Wino.Mail.Linux/Views/Dialogs/MailFileImportDialog.cs`

### Restore a backup
- **What:** Restores your accounts and settings from a backup file or from your Wino Account.
- **Where:** All platforms: Welcome screen > "Your Wino Account" / "Backup file". Windows, macOS and Linux also have Settings > General > Backup and restore.
- **Needs:** Restoring from a Wino Account needs that account signed in.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/BackupRestorePage.xaml`

---

## Wino Account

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
- **What:** Wino Mail is free with Mail, Calendar, Contacts and To Do, up to the free mail account limit. Optional plans: **Wino Plus**, **Wino Pro**, the **Wino Pro Upgrade** (offered instead of Pro to Plus owners) and the **Wino Intelligence** subscription. More mail accounts need Plus or Pro; the [Wino AI features](#wino-ai-features) need Pro. The earlier Unlimited Accounts add-on is no longer sold in this version; an existing purchase counts as Pro. Plans bought with a Wino Account follow you to every device where you sign in. A store purchase works without a Wino Account and belongs to the store account until it is redeemed.
- **Where:** Settings > Wino Account > "Plan and add-ons": the plan line ("Free · 2 of 3 mail accounts", "Wino Plus" or "Wino Pro"), Wino Plus ("Get Plus" with the account usage meter, or "Unlocked"), Wino Pro ("Get Pro", "Upgrade to Pro" for Plus owners, or "Unlocked") and Wino Intelligence. A store purchase that is not in the Wino Account yet shows "Microsoft Store purchase found" or "App Store purchase found", naming what was found, with "Redeem". "Refresh purchases" ("Restore Purchases" in App Store builds) reads the plan again. Adding a mail account past the free limit opens "Add more accounts" with Wino Plus, its price and "Compare with Wino Pro". Settings > Manage Accounts shows "Upgrade" with the free account usage meter on the Free plan only; Plus and Pro owners do not see it. It opens "Upgrade Wino Mail": Wino Plus and Wino Pro as two cards with one selection (stacked on iPhone) and their prices; a Plus owner gets "Upgrade to Wino Pro" for the difference. "Get Plus", "Get Pro" and "Upgrade to Pro" on the Wino Account page open the same window with that one product. "Pay with" lists the channels when there is more than one; choosing a channel changes the price. Store prices come from the store; the Stripe price is the website's list price, with "Your local price and taxes show at checkout.". The buttons are "Buy for {price}" (without a price "Buy") and "Not now", or "Sign in to buy" when Stripe is selected and no Wino Account is signed in. After a store purchase from Manage Accounts, "The account limit is gone" offers "Add account", and Wino Pro shows "You have Wino Pro". Settings > General > "Wino AI features" says "The AI features are part of Wino Pro." with "See plans" when the plan has no Pro. Per platform:
  - Windows: Plus and Pro cards, also while signed out, above "What you get with a Wino Account" (store purchases need no Wino Account). "Pay with" offers the Microsoft Store first, then "Stripe with Wino Account". A Store purchase can be redeemed into the Wino Account. Checkout answers "already owned", "use the upgrade", "upgrade not available" (redeem the store Plus first) and "no longer sold" with their own messages.
  - macOS: Plus and Pro cards, also while signed out. App Store builds sell through the Apple App Store. "Pay with" adds "Stripe with Wino Account" only when the App Store storefront is the United States; in every other or unknown storefront the window names no other payment. The version from the website sells through Stripe only. "App Store purchase found" > "Redeem".
  - iPhone and iPad: a "Plan and add-ons" group with the plan row and Wino Plus and Wino Pro rows that open their pages, also while signed out. Apple App Store; "Stripe with Wino Account" as well only in the United States storefront. "App Store purchase found" > "Redeem".
  - Android: nothing is sold (no Google Play Billing yet). The Plan, Wino Plus and Wino Pro rows show "Unlocked" or "Not owned", with a footer that says where Plus and Pro are sold; the account limit message says the same. "Refresh purchases" works.
  - Linux: "Paid with Stripe through your Wino Account" only. "Plan and add-ons" shows the plan line, the Wino Plus and Wino Pro rows and Wino Intelligence. There is no redeem row (no store).
- **Needs:** Website purchases need a free Wino Account. Store purchases belong to the store account until redeemed.
- **Code:** `src/Wino.Core.Domain/Models/Accounts/WinoPlanRules.cs`, `src/Wino.Core.Domain/WinoLaunch.cs`, `src/Wino.Services/WinoBillingService.cs` (`GetPlanAsync`, `HasProAsync`), `src/Wino.Services/WinoStorePurchaseRedeemService.cs`, `src/Wino.Services/WinoAppStorePurchaseService.cs`, `src/Wino.Mail.ViewModels/Common/WinoPlanPurchase.cs`, `src/Wino.Core.Domain/Models/Accounts/WinoPurchaseOffer.cs`, `src/Wino.Mail.ViewModels/Common/WinoPurchaseViewModel.cs` (the purchase window on every platform), `src/Wino.Mail.ViewModels/Common/WinoAccountManagementPageViewModel.cs`, `src/Wino.Mail.ViewModels/AccountManagementViewModel.cs`, `src/Wino.Platform.Windows/Services/MicrosoftStoreService.cs`, `src/Wino.Mail.WinUI/Views/Settings/WinoAccountManagementPage.xaml`, `src/Wino.Mail.WinUI/Dialogs/PurchaseDialog.xaml`, `src/Wino.Mail.WinUI/Dialogs/PurchaseCompletedDialog.xaml`, `src/Wino.Mail.MacOS/Views/Settings/WinoAccountSettings/WinoAccountManagementPageViewController.AddOns.cs`, `src/Wino.Mail.UIKit/Views/Settings/WinoAccountSettings/WinoAccountManagementPageViewController.AddOns.cs`, `src/Wino.Mail.Android/Views/Settings/WinoAccountSettings/WinoAccountManagementPageFragment.Plan.cs`, `src/Wino.Mail.Linux/Views/Settings/WinoAccount/WinoAccountPage.AddOns.cs`, `src/Wino.Mail.Linux/Infrastructure/GtkDialogService.Purchases.cs`

### Move to a new device
- **What:** One click sends your whole Wino setup to your Wino Account; one click brings it back on the next device ("Move to a new PC in one click").
- **Where:**
  - Windows, macOS, Linux: Settings > Wino Account > "Backup and restore", or Settings > General > Backup and restore > "Wino Account".
  - iPhone, iPad, Android: restore only, from the Welcome screen > "Your Wino Account". Whether these platforms can upload a backup is unverified.
- **Needs:** Wino Account. A sync password protects the backup.
- **Code:** `src/Wino.Mail.WinUI/Dialogs/WinoAccountSyncExportDialog.xaml`, `src/Wino.Mail.WinUI/Dialogs/WinoAccountSyncSecretDialog.xaml`

---

## Accounts

### Manage Accounts
- **What:** The list of your accounts and account groups. Buttons: "Add Account", "Reorder Accounts", "Create account group", "Import from other mail clients".
- **Where:** All platforms: Settings > Manage Accounts (Import is not on iPhone, iPad or Android).
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AccountManagementPage.xaml`, `src/Wino.Mail.MacOS/Views/Settings/ManageAccountsPageViewController.cs`, `src/Wino.Mail.Android/Views/Settings/Accounts/ManageAccountsPageFragment.cs`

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

### Move folders by drag
- **What:** Drag a folder in the navigation pane onto another folder of the same account to make it a subfolder there; its mail and its own subfolders move with it. Drop it on the account's row to move it to the top level. The folder under the pointer is highlighted when the drop is allowed, and the drag shows "Move to (folder)"; a row that cannot take the drop is not highlighted. Holding the drag over a collapsed folder or account expands it, and holding it near the top or bottom edge scrolls the list. The same highlight, expanding and scrolling apply when messages are dragged onto folders. The folder list changes after the server confirms the move.
- **Where:**
  - Windows: drag a folder row in the navigation pane with the mouse or pen.
  - macOS: drag a folder row in the sidebar with the mouse or trackpad.
  - Linux: drag a folder row in the sidebar with the mouse; the drag card shows "Move to (folder)" or "Can't move here".
- **Needs:** System folders (Inbox, Sent, Drafts and the like) cannot be dragged and cannot receive a folder. Folders move only inside their own mailbox. Outlook, Gmail (labels are renamed), IMAP and Exchange accounts; not POP3.
- **Code:** `src/Wino.Core.Domain/Models/Folders/FolderMoveRules.cs`, `src/Wino.Mail.ViewModels/MailAppShellViewModel.FolderMove.cs`, `src/Wino.Core/Requests/Folder/MoveFolderRequest.cs`, `src/Wino.Mail.WinUI/Styles/ShellMenu/ShellMenuTemplates.xaml.cs`, `src/Wino.Mail.WinUI/Styles/ShellMenu/ShellDropFeedback.cs`, `src/Wino.Mail.MacOS/Views/Shell/ShellSidebarViewController.FolderDrag.cs`, `src/Wino.Mail.MacOS/Views/Shell/ShellSidebarViewController.Drop.cs`, `src/Wino.Mail.Linux/Views/Shell/ShellSidebarView.FolderDrag.cs`, `src/Wino.Mail.Linux/Views/Shell/FolderDragPayload.cs`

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

### Folders to synchronize
- **What:** "Folders to synchronize" chooses "Only system folders" or "All folders" for an account, and folders the server creates later follow it. Changing it resets the "Synchronize" choices of the account's own folders; containers, shared mailboxes and shared IMAP folders keep theirs.
- **Where:** Windows and Linux: (account) > Mail > "Folders and organization" > "Folder Configuration", a drop-down. macOS: Settings > (account) > Mail > "Folder Configuration", a pop-up on the "Folders to synchronize" row. iPhone and iPad: Settings > (account) > Mail > "Folders", the "Folders to synchronize" row at the top. Android: (account) > Mail, the "Folders to synchronize" row above "Synchronize"; it opens a choice dialog.
- **Needs:** Not for POP3, which only downloads the Inbox. Until it is changed, IMAP accounts use "Only system folders" and Outlook, Gmail and Exchange accounts "All folders". Gmail synchronizes changes for the whole mailbox, so on Gmail the choice mainly decides which folders the first download covers.
- **Code:** `src/Wino.Core.Domain/Extensions/FolderSynchronizationModeExtensions.cs`, `FolderService.InsertFolderAsync` and `ApplyFolderSynchronizationModeAsync` in `src/Wino.Services/FolderService.cs`, `src/Wino.Mail.ViewModels/AccountSettings/AccountMailSettingsPageViewModel.cs`, `src/Wino.Mail.WinUI/Views/Account/AccountMailSettingsPage.xaml`, `src/Wino.Mail.MacOS/Views/Settings/AccountPages/AccountMailPageViewController.cs`, `src/Wino.Mail.UIKit/Views/Settings/AccountDetailsPageViewController.cs`, `src/Wino.Mail.Android/Views/Settings/Accounts/AccountMailPageFragment.cs`, `src/Wino.Mail.Linux/Views/Settings/Accounts/AccountMailSettingsPage.cs`

### Virtual folders
- **What:** A virtual folder shows mail from the folders you choose that matches your conditions. Nothing is moved or copied, and nothing changes on the server. Every platform.
  - Sources: "All accounts" or chosen accounts (a wrapping set of account tiles with avatar, name and address, "All accounts" first), and the Inbox, Sent, Archive, "All folders", "Folders named…" (exact name, upper and lower case ignored, optionally with subfolders; a "?" button lists the folders found) or "Pick folders…". "Include Junk, Deleted and Drafts" is off by default; "All folders" and "Folders named…" then also leave out Gmail mail in Trash, Spam or Drafts that still has other labels.
  - Conditions: "Match" "All conditions" or "Any condition", with the mail filter fields plus unread, flagged and received (Today, Last 7, 30 or 90 days, This year). No conditions shows all mail in the sources.
  - "Start from" offers All inboxes, All unread, Flagged everywhere, From a person, Combine folders by name and Recent attachments.
  - "Icon and colors" picks one of the account group icons and an optional text and background color, each with its own "Reset".
  - In the folder list virtual folders sit above More (one account at a time) or above the accounts (tree), in one shared order. Right-click one for Edit, "Mark all as read", "Archive all", "Delete all", Move up and Move down; placing it in an account's folder list or hiding it there is done in "Customize folder list". Mail cannot be dropped on a virtual folder.
  - "Mark all as read", "Archive all" and "Delete all" act on every mail the virtual folder shows, in all of its accounts and folders. "Archive all" and "Delete all" ask first and give the number of mails; "Delete all" moves mail to the Trash of its account, and mail already in Trash is deleted permanently (the question says how many). Each account is changed on its own, so an account without an Archive or Trash folder does not stop the others. Code: `MailAppShellViewModel.VirtualFolders.cs` (`RunVirtualFolderMailOperationAsync`).
  - Opening one lists its mail like any folder, with no strip above it. Rows carry their account and real folder. Synchronize syncs the source folders. Search looks only in its results on this device. A message that stops matching stays until you leave the folder. A deleted or renamed picked folder shows "A source folder is missing.".
  - The unread count counts a Gmail mail with several labels once. The unread count on a virtual folder never counts toward the taskbar badge, tiles or notifications.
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
  - Sort "by date", "by name" or "flagged first" (in "Filter messages" on Windows). "flagged first" shows flagged conversations in a "Flagged" group under the pinned ones, then the rest by date; flagging or unflagging a message moves it. The "Flagged" filter still shows only flagged mail.
  - Drag messages onto folders (Windows, macOS, Linux).
  - Resize the list (Windows: "Resize message list").
  - Open the date jump list (Windows).
  - See where a message of an expanded conversation lives: a message from another folder (Sent, Archive, Deleted) shows that folder's name next to its time (all platforms).
  - See who sent mail and drafts went to: their rows show the recipients' names ("Anna, Ben") instead of your own name (all platforms). The To line is stored with each message (`MailCopy.ToDisplay`) when it is synchronized or its content is downloaded; older messages get it the first time they are listed, from the search index or the content on the device, never from the server.
- **Where:** All platforms: Mail.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/MailListPage.xaml`, `src/Wino.Mail.ViewModels/MailListPageViewModel.cs`

### Message list settings
- **What:** These are all on the Message List page:
  - Mail density ("Mail Spacing": Single Line Mode on Windows, macOS and Linux, then Compact, Medium, Spacious). Single Line Mode puts the sender, subject, preview and date on one line with a small sender picture; calendar mail in it leaves out the event date line (`IPlatformCapabilities.SingleLineMailList`).
  - "Show Sender Avatars", with "Gravatar" and "Domain icons (Favicons)", and "Clear cached avatars". Senders with a verified brand logo show it instead ([Brand logos (BIMI)](#brand-logos-bimi)).
  - "Show Preview Text" and "Clock format".
  - "Show account name in combined account groups".
  - "Hover Actions" (left, center, right).
  - "Swipe Actions" ("Left Swipe", "Right Swipe").
  - "Show group headers" and "Date grouping type". With group headers off, each message shows its date instead of only the time on Windows: the time for today, the weekday within the last week, then the date. macOS, iOS, Android and Linux always show it this way. With group headers on, a message of an expanded conversation from an earlier day than its header shows that date before the time (Windows). A message under a header that does not name one day (search results, Pinned, Last week, sender letters) also shows its date (Windows).
  - "Enable conversation threading" and "Thread item sorting".
  - "Other inbox notice".
  - "Mark as read when moved to Trash".
  - "Configure for" sets quick actions per account; "Use All accounts actions" uses the shared set.
- **Where:**
  - All platforms: Settings > Mail > Message List.
  - Hover actions are on Windows, macOS and Linux only. Density is on every platform, including iPhone, iPad and Android, where a phone that never chose a density starts at Medium.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/MessageListPage.xaml`, `src/Wino.Mail.ViewModels/MessageListPageViewModel.cs`

### Brand logos (BIMI)
- **What:** A sender that publishes a BIMI logo shows it as its picture in the message list, the reader header and new-mail notifications, in place of Gravatar or the favicon. An account or contact picture still comes first. The logo shows only for a message that passed DMARC: the provider's verdict for Gmail and Outlook accounts, otherwise Wino's own DKIM check of the message's MIME on the device. A row whose MIME is not on the device keeps Gravatar or the favicon. No mark certificate is required.
- **Where:** All platforms: follows "Show Sender Avatars" in Settings > Mail > Message List; "Clear cached avatars" also clears the logos and their checks.
- **Needs:** "Show Sender Avatars" on, and the domain enforcing DMARC (quarantine or reject) with a valid SVG Tiny PS logo. Domain checks are cached for a day.
- **Code:** `src/Wino.Services/BrandIndicators/BrandIndicatorService.cs`, `src/Wino.Mail.Rendering/EngineVectorLogoRasterizer.cs`, `controls/Wino.Mail.Controls.WinUI/ContactPicture/WinoContactPicture.cs`, `src/Wino.Mail.ViewModels/Data/SenderPictureMessages.cs`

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

### Mailing lists
- **What:** "Scan" reads the mail on this device and shows every sender you can unsubscribe from, with the mail count of the last 30 days. You can scan again at any time, and stop a scan. Select senders and choose "Unsubscribe": one-click lists get the request, lists that take an email get one from your account, and the others stay with "Open website". The "Unsubscribed" tab keeps the ones you left; a scan never removes them. A sender that still sends mail more than 3 days later shows "Still sending" with "Block sender" and "Unsubscribe again".
- **Where:**
  - Windows, macOS, Linux: Settings > Mail > "Mailing lists", or "See all mailing lists" after you unsubscribe from an open message.
- **Needs:** The message must have an unsubscribe header. Wino lists nothing before the first scan, and a scan finds only senders in downloaded mail. While the first synchronization or the background download of an account is not complete, the page shows "Not all mail is on this device yet" with the account names. Mail in Junk, Sent, Drafts and shared mailboxes is left out. Exchange accounts write the unsubscribe email in the composer instead of sending it.
- **Code:** `src/Wino.Services/MailingListScanner.cs`, `src/Wino.Services/MailingListService.cs`, `src/Wino.Core/Services/MailingListUnsubscriber.cs`, `src/Wino.Mail.ViewModels/MailingListsPageViewModel.cs`, `src/Wino.Mail.WinUI/Views/Settings/MailingListsPage.xaml`, `src/Wino.Mail.MacOS/Views/Settings/MailingListsPageViewController.cs`, `src/Wino.Mail.Linux/Views/Settings/MailingListsPage.cs`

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
  - "Filters": "From", "Subject", "File name" (on Android a chip that takes the typed text), "Keywords", "Date", "Read status", "Has attachments", "Flagged".
  - "File name" matches part of an attachment's name in mail whose content is on the device (`MailAttachment`). Online search sends it to Gmail (`filename:`) and Outlook (`attachment:`); other servers return mail with any attachment.
  - Local search first, then online search on the server on request ("Try online search.").
  - Closing the results also clears the search text and shows the folder again: "Close search" next to the list title (Windows) or on the answer card of Smart Search (macOS, Linux), "Done" in the search bar above the list (macOS, Linux), or Escape in the search box.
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
  - Downloaded content stays on the device. Wino never removes it on its own.
  - There is no button to delete the search data; "Rebuild index" on the Storage page deletes the index and builds it again from the downloaded mail. Mail whose downloaded content is deleted on the Storage page stays in search results, and opening it downloads it again. Removing an account removes its entries, and removing the last account deletes the search data. An app update that changes the search index keeps every entry.
- **Where:**
  - Windows: the mail list search box; the chips appear under it. There is no settings page; Settings > Mail > Storage shows the download and index state and "Rebuild index".
  - macOS: the toolbar search field; the chips appear in the search bar under it. There is no settings page.
  - Linux: the header search; the chips are removable tokens in the search scope bar at the top of the mail list. There is no settings page.
  - Not on iPhone, iPad or Android.
- **Needs:** A finished first synchronization of the account, a network connection for the download, and an account that does not need attention. Online search is not changed.
- **Code:** `src/Wino.Mail.Search`, `src/Wino.Core/Services/MimeBackfillService.cs`, `src/Wino.Core/Services/MimeDownloadFailure.cs`, `src/Wino.Core/Services/MimeDownloadCoordinator.cs`, `src/Wino.Services/MimeBackfillStore.cs`, `src/Wino.Mail.ViewModels/MailListPageViewModel.AdvancedSearch.cs`, `src/Wino.Mail.Linux/Views/Mail/MailListView.AdvancedSearch.cs`, `src/Wino.Mail.MacOS/Views/Mail/MailListPageViewController.Search.cs`

### Smart Search
- **What:** Ask a question in the search box, for example "How much was the car insurance this year?". Options:
  - A card above the mail list shows the answer in one to three sentences. Below it are only the mails the answer comes from, the most useful first, each with its reason in place of the preview text.
  - When no mail answers the question, the card says "No mail answers this question".
  - When a question names a person ("What did Anna tell me last week?"), Wino searches the mail that person sent. If several people have that name, the answer covers all of them and the card asks "Which Anna do you mean?". Your pick gives a new answer and is remembered; the card then shows "Anna: Anna Kowalska", and a click on it opens the list again. "Both" or "All of them" is for that search only. A relation such as "my dad" works when [What Wino remembers](#what-wino-remembers) knows who it is. Who has the name is found on the device.
  - A question covers all folders of the accounts on screen, without Drafts, Deleted and Junk. The scope and the search filters do not apply to it.
  - Wino Intelligence turns the question into search words, the index on the device finds the mails, and the text of the best matching mails (at most 40, without quoted replies and signatures) goes to Wino Intelligence to write the answer. The server stores nothing. Attachments never leave the device; only their names, types and sizes are sent.
- **Where:** The "Smart" pill (sparkle icon) in the mail search box on Windows, macOS and Linux, next to "Local" and "Online". It starts on Enter or the search button, never while you type. Wino Assistant also starts it: a typed or spoken question whose answer is in a mail opens Mail, selects "Smart" and asks the question.
- **Needs:** Wino Intelligence with "AI provider access" allowed ("Wino Intelligence cannot read your mail" otherwise; smart labels do not have to be set up), a network connection, and mail that is indexed on the device. While Wino still downloads mail, the card says that older mails can be missing. Each question uses a small part of the Wino Intelligence allowance.
- **Code:** `src/Wino.Services/SmartSearch`, `src/Wino.Mail.ViewModels/MailListPageViewModel.SmartSearch.cs`, `src/Wino.Mail.ViewModels/MailListPageViewModel.SmartSearchPeople.cs`, `IAdvancedSearchService.SearchWordsAsync`, `IAdvancedSearchService.FindSendersAsync`

### Reading pane and reader
- **What:** Shows the open message. It includes:
  - Sender and recipients ("You" for mail sent to any of your aliases). Clicking a name opens the person hub (see "Person hub").
  - Attachments, with "Show all attachments" and "Save all attachments". Forwarded messages show as `.eml` attachments; images used inside the message do not. "Save" and "Save all attachments" ask for a folder, or use the folder set in "Save attachments to" (Windows, macOS and Linux); then the attachment menu also has "Save as…" for another folder, and the saved info bar has "Open folder". "Copy" in the attachment menu (long-press on iPhone, iPad and Android) puts the attachment on the clipboard as a file, to paste into a folder or another app.
  - "Unsubscribe".
  - A Junk banner ("This message is in Junk.").
  - Light or dark message view ("Dark" / "Light").
  - Zoom. The message wraps again to the reading pane at the new size, so text, tables and images stay inside it instead of scrolling sideways. Windows and Linux: Ctrl+plus, Ctrl+minus, Ctrl+mouse wheel, and Ctrl+0 to reset. macOS, and iPad with a keyboard: Cmd+plus and Cmd+minus. A pinch zooms on every platform with a touch screen or trackpad.
  - Pop out into a window: Windows, macOS, Linux, and iPad (iPad unverified).
- **Where:** All platforms: open a message.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/MailRenderingPage.xaml`, `src/Wino.Mail.ViewModels/MailRenderingPageViewModel.cs`, `src/Wino.Mail.ViewModels/Common/Attachments/MailAttachmentActions.cs`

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

### Read aloud
- **What:** Speaks the open message with the operating system's default voice and speed: the subject, the sender, then the text without quoted earlier messages and the signature. It stops when another message opens, the reader closes or the app lock engages.
- **Where:**
  - Windows and macOS: the open message's More menu > "Read aloud"; the same entry is "Stop reading" while it speaks.
  - Linux: the same entry in the open message's More menu. It uses Speech Dispatcher; without the `speech-dispatcher` package the entry does not appear.
  - iPhone, iPad, Android: the same entry in the open message's More menu. On iPhone and iPad it also speaks when the ring switch is on silent, and it lowers other audio. Android uses the system's text-to-speech engine.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.ViewModels/MailRenderingPageViewModel.ReadAloud.cs`, `src/Wino.Platform.iOS/Services/IOSReadAloudService.cs`, `src/Wino.Platform.Android/Services/AndroidReadAloudService.cs`, `src/Wino.Platform.Windows/Services/WindowsReadAloudService.cs`, `src/Wino.Platform.MacOS/Services/MacReadAloudService.cs`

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
  - Windows: file associations for .eml and .ics; protocols mailto, webcal and webcals. Each .eml file opens in its own read-only window, also with no account.
  - macOS: opens .eml, .ics and .vcf from Finder, plus mailto and webcal links.
  - Linux: .eml reader window (other associations unverified).
  - iPhone, iPad: .eml reader sheet.
  - Android: unverified.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Package.appxmanifest`, `src/Wino.Mail.WinUI/App.MailFiles.cs`, `src/Wino.Mail.MacOS/AppDelegate.Activation.cs`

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
  - "Copy code" for verification codes: on Windows the "Code" suggestion of the reader card (its button reads "Copy" and the code), on the other platforms the Wino Intelligence header's Copy code button, shown when the local model is sure (90% or more) of a one-time code in the message, from the code stored with the mail's local labels or from the reader's own read of the message.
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
  - "Hide earlier messages in replies" and "Fold each earlier message separately". On Windows, macOS and Linux the second one shows each earlier message as its own bubble that opens and closes alone, with the date in the app's date and clock format, in the look of that system (macOS: a triangle on the left, a short movement when a message opens or closes unless "Reduce motion" is on, a shorter date in a narrow reader with the full date as the tooltip, "Open all" and "Close all" in the right-click menu, and an open message that follows these switches at once; Linux: a card with an arrow on the right); iPhone, iPad and Android show a row per message.
  - "Earlier message style" (Windows, macOS and Linux, visible when both switches are on): "One line", "Picture and two lines" (default, with the contact picture) or "Compact group" (names in one column as wide as the longest, at most 20 characters, and the first words of each closed message). A preview below shows the style in the reader's theme, and an open message changes at once.
  - "Save attachments to" (Windows, macOS and Linux, under Reading): "Ask every time" or "This folder" with "Browse". The folder is kept on this device only: it is not synced or backed up. A folder that is gone (a removed drive) asks again.
  - Under "Writing": "Font for new messages", "Reply style", "Composer spellchecker", "Auto-correct", "Spellchecking language", "Suggest contacts when I type @" with "Add contact to", and "Keep formatting when pasting".
  - Windows, macOS and Linux: "Spellchecking languages" is a drop-down with a check box per language the system can check (Windows lists the languages added in Settings > Time & language > Language & region; macOS and Linux list their installed dictionaries), and the composer's spell check menu checks several too. Each word is judged by the checked languages written in its alphabet (all checked languages when none is): a Hebrew word by Hebrew, a Latin word by English and Turkish together, and it is marked only when none of those languages knows it, so mail in two languages (Hebrew and English, Turkish and English) is checked in both; its suggestions come from the language that marked it. Auto-correct follows the same rule: it uses the first checked language of the word's alphabet and leaves words another of them knows. iPhone, iPad and Android pick one language; picking one there replaces the list.
  - "Check before sending".
- **Where:**
  - All platforms: Settings > Mail > Rendering.
  - Linux: the page has the sections "Reading", "Smart content", "Writing" and "Related", as on the other platforms; spell checking needs Enchant 2 and a dictionary.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ReadComposePanePage.xaml`, `src/Wino.Mail.Linux/Views/Settings/ReadComposePanePage.cs`, `src/Wino.Mail.ViewModels/ReadComposePanePageViewModel.cs`, `src/Wino.Core.Domain/Models/Settings/SpellCheckLanguageCodes.cs`, `src/Wino.Mail.Rendering/EngineSpellCheckLanguages.cs`, `src/Wino.Mail.ViewModels/Common/Attachments/MailAttachmentActions.cs`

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
  - "Format painter" (the brush in the format toolbar): select text, click the brush, then select other text to give it the same formatting. Click the brush again to cancel. The signature, template and event notes editors have it too (`EditorCommandKind.ToggleFormatPainter`).
  - "HTML source" (the code button in the format toolbar): shows the HTML of your own text beside the message, or below it in a narrow window. Edits go both ways after a short pause. The quoted original is not in it. The signature, template and event notes editors have it too (`src/Wino.Mail.Rendering/EngineMailEditorSession.Source.cs`; the pane is `EngineMailEditorView.Source.cs` on Windows, `EditorSourcePane.cs` on Linux, `EditorSourceView.cs` on macOS, iPhone and iPad, `EditorSourceLayout.cs` on Android).
  - Tables: the context menu inside a table (right-click; touch and hold on iPhone, iPad and Android) has "Add row", "Remove row", "Add column", "Remove column" and "Delete table"; Linux also has them in the Insert toolbar. A selection that covers the whole table deletes it with Backspace or Delete, and Backspace right after a table or Delete right before it selects the table first. Enter at the start of a message that begins with a table opens a line above it.
  - "Attach files", drag and drop on desktop.
  - "Importance".
  - "Request read receipt".
  - "Remind me" if nobody replies (see Follow-up reminder).
  - @mentions ("People to mention"): Windows, macOS and Linux.
  - Recipient suggestions ("Don't suggest this address").
  - Paste a list of recipients into "To", "Cc" or "Bcc": commas, semicolons, line breaks and tabs separate them, so a column or block of cells copied from a spreadsheet becomes one recipient per address, and a row of a name cell and an address cell becomes "Name <address>". Entries that are not addresses stay in the field to fix. On Windows, macOS and Linux a field shows about four rows of recipients and scrolls inside after that (`ComposeRecipientRules.ParseList`; Windows `RecipientTokenBox.RecipientListPasted`, macOS `ComposePageViewController.RecipientPaste.cs`, Linux `WinoRecipientTokenBox.ListPasted`).
  - Find and replace.
  - Spell check.
  - Drafts autosave; "Discard".
  - "Pop out" into its own window (Windows, macOS, Linux).
  - Light or dark editor.
- **Where:** All platforms: "New Mail" (Windows navigation pane, Mac File menu Cmd+N, the mobile floating button), or Reply / Forward.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/ComposePage.xaml`, `src/Wino.Mail.ViewModels/ComposePageViewModel.cs`, `src/Wino.Mail.Linux/Views/Mail/Compose/`

### Text direction
- **What:** Write a paragraph left to right or right to left, for example Arabic, Hebrew or Persian. Two toggle buttons, "Left-to-right text" and "Right-to-left text", set the direction of the paragraphs in the selection; the button that matches the paragraph at the caret is checked, like the alignment buttons. An empty paragraph takes the direction of its first letter, typed or pasted; a direction chosen with a button on an empty paragraph stays. Lists, indents and new tables follow the direction, and the Left and Right arrow keys move the caret to that side on the screen. A reply to a right-to-left message starts right to left, and its quote bar stands on the right. The direction goes out with the message. There is no default-direction setting.
- **Where:**
  - Windows: the composer's Format tab, right after the alignment buttons. Ctrl+Left Shift makes the paragraph left to right, Ctrl+Right Shift right to left; the tooltips show the shortcuts.
  - macOS: the format toolbar, right after the alignment buttons.
  - iPhone, iPad: the format bar above the keyboard, right after the alignment menu.
  - Android: the format bar above the keyboard, right after the alignment buttons.
  - Linux: the format toolbar, right after the alignment buttons, with the same Ctrl+Left Shift and Ctrl+Right Shift shortcuts as Windows.
  - Windows, macOS, iPhone, iPad and Linux: the signature, template and event notes editors share the toolbar and have the buttons too.
- **Needs:** The native mail renderer (Tuval) with paragraph direction support.
- **Code:** `controls/Wino.Editor.Abstractions/EditorCommanding.cs` (`EditorCommand.SetTextDirection`, `EditorState.TextDirection`), `src/Wino.Mail.Rendering/EngineMailEditorSession.Commands.cs`, `src/Wino.Mail.WinUI/Controls/EditorTabbedCommandBarControl.xaml`

### Drag recipients between fields
- **What:** Drag a recipient from "To", "Cc" or "Bcc" to another of these fields to move it there; hold the copy key while dropping to keep it in both. Dropping inside the same field reorders it. A field that already has the address does not get it twice (a move then only removes it from the first field). An address dragged in from another app (or text such as "Name <address>", several separated by commas, semicolons, lines or tabs) becomes recipients. To drop into "Cc" or "Bcc", open them first with "Cc & Bcc".
- **Where:**
  - Windows: drag a recipient token; hold Ctrl to copy. The field under the pointer is highlighted and the drag shows "Move here", "Copy here" or "Add as recipient". Several selected tokens move together.
  - macOS: click a token to select it, then drag it; hold Option to copy. The field shows its insertion point while dragging. Pasting addresses works the same way.
  - Linux: drag a recipient chip; hold Ctrl to copy. The field under the pointer is highlighted.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.ViewModels/ComposePageViewModel.RecipientDrag.cs` (`DropRecipient`, `DropRecipients`, `DropRecipientTextAsync`), `src/Wino.Mail.WinUI/Views/Mail/ComposePage.RecipientDrag.cs`, `src/Wino.Mail.MacOS/Views/Mail/ComposePageViewController.RecipientDrag.cs`, `controls/Wino.Mail.Controls.Linux/Compose/WinoRecipientTokenBox.cs`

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

### Check before sending
- **What:** When you select Send, Wino points out "Pictures without a description", "Text colors that are hard to read" and "Messages too large for your account". You can always send anyway.
- **Where:** All platforms: Settings > Mail > Rendering > "Check before sending".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ReadComposePanePage.xaml`

### Reply-all check
- **What:** When you select Send on a reply with more than 10 recipients (To, Cc and Bcc together), the "Before you send" dialog lists "You are replying to many people". "Send anyway" sends. Off by default.
- **Where:** Windows, macOS and Linux: Settings > Mail > Rendering > "Check before sending" > "Reply all to many people". iPhone, iPad and Android: Settings > Rendering > "Check before sending" > the same switch.
- **Needs:** "Check before sending" on.
- **Code:** `src/Wino.Mail.ViewModels/ComposePageViewModel.DraftChecks.cs`, `src/Wino.Mail.WinUI/Views/Settings/ReadComposePanePage.xaml`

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

### Email templates
- **What:** Save reusable messages ("New template") and insert one from the composer's "Template" picker. The template replaces your own text and keeps the quoted original. It can also hold "To" recipients, a "Subject" and a "Signature" (the account default, no signature, or one saved signature). To is filled only when a new message has no recipients, and the subject only when it is empty. A deleted signature, or one of another account, falls back to the account default. The Wino Account backup includes templates.
  - Placeholders in the subject and the body are filled in when the template is inserted. "Insert placeholder" on the template page lists them: `{{ accountName }}`, `{{ accountAddress }}`, `{{ senderName }}`, `{{ recipients }}`, `{{ subject }}` (body only), `{{ date }}`, `{{ weekStart }}` and `{{ weekEnd }}`. The last three take a .NET date format, for example `{{ date("dd/MM/yyyy") }}`. A template with an incorrect placeholder cannot be saved. When one cannot be filled in, its text stays and the composer shows a warning with "Try Again".
- **Where:**
  - All platforms: Settings > Mail > Email Templates.
  - The composer picker shows only when templates exist.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/EmailTemplatesPage.xaml`, `src/Wino.Mail.WinUI/Views/Settings/CreateEmailTemplatePage.xaml`, `src/Wino.Mail.ViewModels/ComposePageViewModel.Templates.cs`, `src/Wino.Core.Domain/Helpers/TemplatePlaceholders.cs`

### Aliases
- **What:** Send from other addresses of the same mailbox. You can add, sync, copy, set a primary address and delete aliases. "Sender Display Name" is set per account.
- **Where:**
  - Windows, macOS, Linux: (account) > Mail > "Sending" > "Aliases".
  - iPhone, iPad, Android: Account details > Mail > "Aliases". On Android, "Sync aliases" is in the top bar for accounts that can sync aliases, and "Add alias" is the other bar action.
- **Needs:** Outlook, Gmail and Exchange read aliases from the server. For IMAP you add them yourself.
  - The address of each shared mailbox added to an Outlook account is listed as an alias. It can't be deleted or made primary here; removing the shared mailbox removes it.
  - Windows: an alias the server sends from your main address instead shows "Sent from your main address".
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/AliasManagementPage.xaml`, `src/Wino.Mail.WinUI/Dialogs/CreateAccountAliasDialog.xaml`

### Send from a typed address
- **What:** Type any address into the composer's "From" box and press Enter to send this message from it, for example a catch-all address of your own domain. The address is not added as an alias; a draft keeps it when opened again. An invalid address shows "Invalid Address" and the previous sender stays selected.
- **Where:**
  - Windows: the composer's "From" box.
  - macOS, Linux, iPhone, iPad and Android: "Other address…" at the end of the composer's "From" menu opens "Send from another address", where you type the address and choose "OK". The "From" menu is shown for every account, also one without aliases.
- **Needs:** A server that accepts the sender. IMAP servers usually do for addresses of your own domain; Gmail replaces senders it has not verified with your main address, and Outlook refuses them ("Send As" denied).
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/ComposePage.xaml`, `src/Wino.Mail.MacOS/Views/Mail/ComposePageViewController.cs`, `src/Wino.Mail.Linux/Views/Mail/Compose/ComposeView.Fields.cs`, `src/Wino.Mail.ViewModels/ComposePageViewModel.cs` (`TrySelectFromAddress`, `PromptFromAddressAsync`)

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
- **What:** Sign and encrypt messages with certificates. In the composer: "S/MIME Signature" and "S/MIME Encryption". In settings: "Your certificates" and "Recipient certificates", each with the state of every certificate (Valid, Expires soon, Expired, Not valid yet), its details, Import, Export, Copy thumbprint and Remove. "Select" exports or removes several at once. Received messages show signed and encrypted badges.
- **Where:**
  - Windows, macOS, Linux: Settings > Mail > Signature and Encryption.
  - iPhone, iPad, Android: not available.
- **Needs:** A certificate. To encrypt, a certificate for every To and Cc person, and no Bcc people. Your own certificate lets you open the copy in Sent.
- **Code:** `src/Wino.Mail.ViewModels/SignatureAndEncryptionPageViewModel.cs`, `src/Wino.Mail.WinUI/Views/Settings/SignatureAndEncryptionPage.xaml`, `src/Wino.Mail.Linux/Views/Mail/Compose/ComposeView.Smime.cs`

### OpenPGP signing and encryption
- **What:** Read, sign and encrypt messages with OpenPGP (PGP) keys. The open message shows a signature icon and a lock. Click the signature icon for the details, and to import a key that the message carries for its sender. In the composer: "OpenPGP signature" and "OpenPGP encryption". In settings: "Your keys" and "Public keys of other people". Create, import, export and remove keys, copy a fingerprint, and back up a private key with a passphrase.
- **Where:**
  - Windows, macOS, Linux: Settings > Mail > Signature and Encryption; the open message; the composer.
  - iPhone, iPad, Android: not available.
- **Needs:** To send, a key for the sending address and a Gmail, IMAP or POP3 account. To encrypt, a public key for every recipient. Bcc and Send later do not work with encryption. The subject is not encrypted.
- **Details:** [openpgp.md](openpgp.md)
- **Code:** `src/Wino.Services/Security/OpenPgp`, `src/Wino.Mail.ViewModels/MailRenderingPageViewModel.OpenPgp.cs`, `src/Wino.Mail.ViewModels/ComposePageViewModel.OpenPgp.cs`, `src/Wino.Mail.ViewModels/SignatureAndEncryptionPageViewModel.OpenPgp.cs`, `src/Wino.Mail.MacOS/Views/Settings/SecurityItemGroupSection.cs`, `src/Wino.Mail.Linux/Views/Settings/SignatureAndEncryptionPage.cs`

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
- **What:** "Delete all MIME content" or "Delete old MIME content" (older than 1 month, 3 months, 6 months or 1 year) per account.
  - Windows, macOS and Linux also show the state of the background download and the search index, with no counts or sizes. A top card gives the overall state ("Everything is up to date", "Your mail is being downloaded and indexed", "Download is paused", "Rebuilding the search index", "Some accounts need your attention"). Each account shows a state ("Downloading", "Paused", "Sign-in needed", "Low disk space", "Waiting", "Up to date") with a short reason and a "Sign in" button when it needs one. "Search index" shows "Indexing", "Rebuilding" or "Up to date"; "Rebuild index" deletes the search index and builds it again from the downloaded mail, after a confirmation. The page updates while it is open.
  - iPhone, iPad and Android: "Scan local data folder" shows each account's downloaded size.
- **Where:** All platforms: Settings > Mail > Storage.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.ViewModels/StoragePageViewModel.cs`, `src/Wino.Mail.WinUI/Views/Settings/StoragePage.xaml`, `src/Wino.Mail.Linux/Views/Settings/StoragePage.cs`, `src/Wino.Mail.MacOS/Views/Settings/StoragePageViewController.cs`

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
  - Event dots: the mini month shows a small dot under the number of each day that has an event in a shown calendar, or an open task due that day while "Show tasks on the calendar" is on. Windows, macOS and Linux: the mini month in the sidebar. iPhone and iPad: the date selector. Android: the month grid in the tablet pane and in the phone date sheet. The dots follow event changes, synchronization and the calendar check boxes.
- **Needs:** An account with Calendar.
- **Code:** `src/Wino.Mail.WinUI/Views/Calendar/CalendarPage.xaml`, `src/Wino.Core.Domain/Enums/CalendarDisplayType.cs`, event dots `src/Wino.Mail.ViewModels/Calendar/CalendarEventDays.cs`

### Create and edit events
- **What:** A quick event popup ("Event name", "All day", "Location", "More details") or the full editor. The full editor has:
  - Calendar, "Show as", "Reminder", "Private", "Time zone".
  - "Repeat" (recurrence), "Location", an online meeting link, "Notes".
  - "Attendees" ("Invite someone") and "Attachments".
- **Where:**
  - All platforms: Calendar > New event, or click an empty slot.
  - New event starts at the next half hour on the day shown: Day view uses its day; Week and Work week use today when the week shows it, otherwise the week's first day; Month and Year use today. The shared view model decides, so every platform's New event follows it.
  - Windows: clicking an empty spot of the all-day strip in Day, Week and Work week opens the quick event popup as an all-day event (the strip shows only while the days have all-day events), like a month day. Double-clicking a day header or all-day strip day in Week and Work week opens that day in Day view, like a month day. The event editor's date pickers start the week on Calendar settings > "First day of week", like the mini month.
  - iPhone, iPad: a tap on an empty spot of the all-day strip in Day, Week and Work week opens the quick event as an all-day event.
  - Edit an existing event: event details > "Edit" ("Edit occurrence" for one occurrence of a series) or "Edit Series" on all platforms, for events you organize on a calendar you can write to. On iPhone and iPad they are in the action row at the top of the details; on Android in the details' top app bar (Edit Series moves to the overflow menu when the bar is full). The editor's title says "Edit event", "Edit occurrence" or "Edit series".
  - Drag to move or resize: Windows, macOS, Linux.
  - Android has no drag and no custom recurrence editor.
- **Needs:** The online meeting link depends on the provider (unverified which ones).
- **Code:** `src/Wino.Mail.WinUI/Views/Calendar/CalendarEventComposePage.xaml`, `src/Wino.Mail.WinUI/Controls/Calendar/CalendarPeriodControl.Input.cs`

### Fill a new event from a past one
- **What:** While you type the title of a new event, the full editor lists past events with a matching title, with their calendar, length and location. Picking one copies its title, length, time of day, all day, calendar, location, notes, reminders, "Show as", "Private" and attendees (not its repeat rule). It keeps what is already set:
  - The day never changes.
  - The start time stays when the editor was opened from a time slot, a mail or a task, or you changed it; the end still follows the past event's length unless you moved the end yourself.
  - The calendar stays when you picked it in the New event calendar picker or in the editor.
  - Location and notes are filled only while empty (or still holding an earlier pick); people you added stay.
  - Matches rank by how the title matches (whole title, start, start of a word, anywhere), then events from the selected calendar, then its account, then how often and how recently the title was used. Case, accents and width are ignored in the app's language.
  - The "Location" box suggests past event locations the same way.
- **Where:** Windows: Calendar > New event (or a time slot > "More details"), type at least two letters of the title or location. Not on editing an existing event. iPhone, iPad and Android: the same in the event editor; the suggestions open under the title and the location field.
- **Needs:** Events already synchronized on the device; nothing is sent anywhere.
- **Code:** `src/Wino.Core.Domain/Models/Calendar/CalendarEventSuggestionIndex.cs`, `src/Wino.Services/CalendarService.Suggestions.cs`, `src/Wino.Mail.ViewModels/Calendar/CalendarEventComposePageViewModel.Suggestions.cs`, `src/Wino.Mail.WinUI/Views/Calendar/CalendarEventComposePage.xaml`

### Scheduling assistant
- **What:** "Find a time" beside the start and end fields of the event editor opens a section with free times. A line below the time fields says who is busy at the chosen time, or that everyone is free, and names people without availability.
  - Up to four suggestions, "Earliest" and "Also free", with the length of the event. The event's own start date comes first, then the next days, two weeks at most. When no time suits everyone, the times with the fewest conflicts are shown. Picking one sets the start and end and keeps the list; changing the date by hand calculates it again.
  - A day timeline with a row for "Everyone" (common free time), you, each attendee and each shared calendar that is turned on. A click, or Left and Right, moves the event in steps of 15 minutes. The chosen time is red when a required person is busy.
  - Busy required people and your own busy events block a time; optional people do not, and the suggestion names them. Free and working-elsewhere events do not block. A person without data shows "No availability information" and does not block.
  - "Shared with you" in the side pane lists the calendars of other people that are already in your calendar list. A check box shows one in the timeline, for this event only. Titles show only for these calendars; everything else shows "Busy" or "Tentative".
  - Suggestions stay in the working hours and days of Calendar settings.
- **Where:** Windows, macOS and Linux: Calendar > New event (or "More details", or "Edit") > "Find a time". On macOS the button is under the time fields.
  - iPhone, iPad: the event editor > the "Find a time" row in the time card, with the busy line under it. It opens a page with the days, the suggestions, the timeline (tap to move the event, swipe sideways for other hours) and "Shared with you" with a switch per calendar.
  - Android: the event editor > "Find a time" opens the same section in the editor.
- **Needs:** Availability of other people, asked from the server each time and never stored:
  - Outlook: a work or school account. Personal Microsoft accounts have none.
  - Gmail: people whose free/busy the account may see.
  - Exchange: EWS.
  - CalDAV: a server with a scheduling outbox (RFC 6638) that answers for the person.
  - POP3 and local calendars: only the calendars on the device.
- **Code:** `src/Wino.Core.Domain/Models/Calendar/Scheduling/FreeSlotCalculator.cs`, `src/Wino.Core/Services/CalendarAvailabilityService.cs`, `src/Wino.Mail.ViewModels/Calendar/SchedulingAssistantViewModel.cs`, `src/Wino.Mail.WinUI/Controls/SchedulingAssistantView.xaml`, `src/Wino.Mail.MacOS/Views/Calendar/SchedulingAssistantView.cs`, `src/Wino.Mail.Linux/Views/Calendar/SchedulingAssistantView.cs`

### Event details and responses
- **What:** Event details show the title, date and time, location, repeat rule, description, people and attachments, with "Join Online", "Accept", "Tentative" and "Decline", "Show as", "Reminder" ("Customize reminders..."), "Edit", "Edit Series", "Add follow-up task", "Print" and "Delete".
- **Where:**
  - All platforms: open an event.
  - It opens in a separate window on Windows, macOS, Linux and iPad (iPad unverified).
- **Needs:** Nothing. A response needs a calendar that you can change; on Windows the response button is hidden on a read-only calendar.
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

### Additional calendars
- **What:** Adds a calendar to an account that exists only in Wino. Nothing is sent to the account's server.
  - "Import a calendar file": copies every event of an ICS file once. A dialog asks for the "Calendar name" and has the switch "Allow changes" (off by default, which makes the calendar read-only). With it on, events can be created, edited, moved and deleted.
  - "Public holidays": a list of countries with "Search for a country" and an "Add" or "Remove" button for each. The calendars come from Google Calendar in the app's language when Google has it, otherwise in English. The events are all-day, show as Free and have no reminder. Wino updates them about once a day.
  - An added calendar is in the account's calendar list with its color and "Remove calendar". It has no sync switch and cannot be the primary calendar. It stays when the calendar source of the account changes, and goes when Calendar is turned off or the account is removed.
- **Where:** Windows: (account) > Calendar > "Add additional calendar". macOS, Linux: Settings > the account > Calendar > "Add additional calendar"; "Remove calendar" is with the added calendar in the calendar list. iPhone, iPad, Android: Settings > the account > Calendar > "Add additional calendar"; "Remove calendar" is on the page of the added calendar.
  - On macOS, Linux, iPhone, iPad and Android an added or removed calendar shows in the open calendar at once.
  - Events of an added calendar have no Accept, Tentative or Decline on any platform, because there is nobody to answer.
- **Needs:** Calendar on for the account. An internet connection for public holidays.
- **Code:** `src/Wino.Mail.WinUI/Views/Account/AddCalendarPage.xaml`, `src/Wino.Mail.MacOS/Views/Settings/AccountPages/AddCalendarPageViewController.cs`, `src/Wino.Mail.Linux/Views/Settings/Accounts/AddCalendarPage.cs`, `src/Wino.Core/Services/AdditionalCalendarService.cs`, `scripts/release/holidayCalendars/`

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
  - Windows: the list has columns for the name, "Contact information" and "Categories", and one for the "Company" in a wide window. Click an email address or phone number to write a mail or start a call. A count such as "+1" stands for more of them; hover it to see them all. "More actions" opens the same menu as a right-click. A narrow pane shows one line below the name, and buttons to mail and call.
- **Where:**
  - Windows, macOS, Linux: People mode.
  - iPhone, iPad: the Contacts tab (Call, FaceTime and Send mail on the card).
  - Android: the Contacts tab (All and Favorites chips on phones; address books pane on tablets).
- **Needs:** An account with contacts (Outlook, Google, Exchange, CardDAV) or a local account.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/ContactsPage.xaml`, `src/Wino.Mail.MacOS/Views/Contacts/`, `src/Wino.Mail.Android/Views/Contacts/`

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
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.MacOS/AppDelegate.Activation.cs`

### Share contacts as vCard
- **What:** The "vCard" menu of a contact. Several selected contacts go into one vCard 3.0 file.
  - "Export" saves a .vcf file.
  - "Copy" puts the vCard text on the clipboard.
  - "Send" starts a new mail with the .vcf file attached.
- **Where:**
  - Windows and macOS: People mode, right-click a contact > "vCard".
  - Linux: People mode, the context menu of a contact > "vCard".
  - iPhone, iPad, Android: People, long-press a contact > "vCard" > "Share" (the system share sheet, which also saves and copies the file) or "Send". For several contacts, "Select Multiple" (iPhone, iPad: in the long-press menu; Android: in the overflow menu), then the selection bar.
- **Needs:** "Send" needs a mail account.
- **Code:** `src/Wino.Mail.WinUI/Controls/ContactCardMenuFlyout.cs`, `src/Wino.Mail.ViewModels/ContactsPageViewModel.VCard.cs`, `src/Wino.Services/CardDav/ContactVCardExporter.cs`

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

### Modes in their own windows
- **What:** Mail, Calendar, People, To Do and Settings can each have a window of their own, all in one running app. A mode has at most one window: asking for a mode that already has a window brings that window to the front instead of switching another one.
- **Where:**
  - Windows: right-click a mode in the app switcher > "Open in new window" (not offered for Settings or the window's own mode). Picking a mode in the switcher that another window shows focuses that window. Holding Ctrl while launching Mail, Calendar, People or To Do when Wino already runs opens that mode in its own window, or focuses its window, also with the setting below off. Launching a mode from the taskbar, Start or a jump list focuses its window when it has one. Closing one of several windows only closes that window. Settings > General > General > "Open each mode in its own window" (off by default) always uses separate windows: the switcher, Start entries and notifications open or focus the window of their mode. Each mode then remembers its own window position.
  - macOS, iPhone, iPad, Android, Linux: not available.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Services/ShellWindowRegistry.cs`, `src/Wino.Mail.WinUI/Models/ShellWindowState.cs`, `src/Wino.Mail.WinUI/Services/NavigationService.cs` (`IShellWindowNavigation.ActivateMode`), `src/Wino.Mail.WinUI/Controls/AppModeSwitcherControl.xaml`

### Separate taskbar entries per mode (Windows)
- **What:** Each mode can have its own taskbar icon. "Keep taskbar icon when switching modes" turns this off.
- **Where:** Windows only: Settings > General > General.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/AppPreferencesPage.xaml`

### Software rendering (Windows)
- **What:** "Draw emails without the graphics card" makes the processor draw emails, for devices whose graphics driver fails. It applies at once to open emails, is off by default and stays on this device. Without it, Wino replaces a graphics device that Windows removed, and changes to software rendering by itself until the next start after three failures in two minutes.
- **Where:** Windows only: Settings > General > General.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Rendering/WindowsMailEngineBackendFactory.cs`, `src/Wino.Mail.WinUI/Services/WindowsShellPreferences.cs`; the recovery is in Wino-Tuval (`D2DGraphicsBackend`)

---

## Wino Intelligence

### Wino Intelligence overview
- **What:** An optional monthly subscription. It covers the daily briefing, smart labels and priority, summaries, translations, rewrites, and Wino Assistant. Every feature spends one monthly allowance; the app shows it only as a percentage, never as money, tokens or per-feature counts.
  - Windows, macOS and Linux (subscribed): one header card with "Wino Intelligence", "Monthly subscription · Renews {date}", "Manage subscription" and a Refresh icon button; under it "Monthly allowance" with "38% used", one bar and "Resets on {date}". From 90% the bar takes the warning colour. When the allowance is used up the bar takes the error colour, the right text reads "Used up" and the line reads "Wino Intelligence is paused until {date}. New mail waits and is processed after that." The percentage is rounded up but never shows 100% before the allowance is really empty. Without allowance data from the server only the subscription line shows. Then "Features": "Wino Assistant" ("Ask by voice or text to find mail and get things done"), "Smart labels and daily briefing" ("Choose accounts and folders") and "Summaries, translations and rewrites" ("Languages and writing options"), and "Privacy" (see below).
  - Windows, macOS and Linux (not subscribed): a header card with "Wino Intelligence", "One monthly allowance for all features below" and "Subscribe" (signed out: "Get Wino Intelligence" and "Create account"), then "Included" with the same three features. macOS shows "Learn more" below the card, and App Store builds the StoreKit price beside "Subscribe".
  - Linux: the card is a libadwaita boxed list; in a narrow Settings window "Manage subscription" and Refresh move under the title, and "Summaries, translations and rewrites" opens inline with the two language pickers.
  - iPhone, iPad, Android (subscribed): the first group has "Monthly allowance" with "38% used", one bar in the same colours and "Resets on {date}", or the paused line when the allowance is used up, then "Manage subscription"; the subscription line is the group's footer. Refresh is a button in the navigation bar on iPhone and iPad and a row on Android. "Smart Labels and Daily Briefing", the languages and "Privacy" follow.
  - Quota messages elsewhere (Wino Assistant, a refused batch) read "This month's Wino Intelligence allowance is used up."
- **Where:** All platforms: Settings > Wino Intelligence ("Get Wino Intelligence", "Subscribe", "Manage subscription").
- **Needs:** A Wino Account and the subscription. The page also explains the subscription to signed-out users. Android offers sign-in and "Learn more" but no checkout.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/WinoIntelligencePage.xaml`, `src/Wino.Mail.MacOS/Views/Settings/WinoIntelligencePageViewController.cs`, `src/Wino.Mail.ViewModels/Common/WinoAccountManagementPageViewModel.cs`, `src/Wino.Core.Domain/Models/Intelligence/IntelligenceAllowance.cs`, `src/Wino.Core.Domain/Models/Intelligence/IntelligenceOfferCatalog.cs`, `src/Wino.Mail.Linux/Views/Settings/Intelligence/WinoIntelligencePage.Panels.cs`

### AI provider access (consent)
- **What:** Nothing is processed until you allow "AI provider access" ("Wino Intelligence can send mail to its AI provider", "Allowed" / "Not allowed"; on Windows, macOS and Linux "Review privacy policy" shows only while consent is missing or for an older policy) and set up at least one mail account ("Setup" in "Smart Labels and Daily Briefing"). You can withdraw the permission at any time ("Review privacy policy").
- **Where:**
  - All platforms: Settings > Wino Intelligence > "Privacy".
  - A consent sheet opens the first time.
- **Needs:** Wino Intelligence.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/WinoIntelligencePage.xaml`, `docs/mail-intelligence.md`

### Smart Labels
- **What:** Labels and priority on incoming mail ("Labels in the mail list", "Needs reply").
- **Where:**
  - Windows, macOS: Settings > Wino Intelligence > "Smart Labels and Daily Briefing" ("Choose the mail accounts that use Wino Intelligence.") lists the mail accounts under "Mail accounts". Each row shows its status ("Not set up", "Available when the first sync is done", "On", "Processing 120 of 640") and a "Setup" or "Disconnect" button.
  - Windows, macOS, "Setup": a two-step dialog (a sheet on macOS, with Back, Cancel and Next or Start). "Choose folders" ("Wino processes new mail in these folders.") lists the folders with a "Smart labels" and a "Briefing" box; Inbox has both on and Sent has "Briefing" on by default. Without Inbox and Sent it warns "Missing Inbox and Sent may affect the quality of the briefing." "Choose where to start" ("Wino can also process mail you already have.") offers "Only new mail", "1 week" (default), "2 weeks", "1 month", "3 months" or "Custom date", with an estimate ("About N messages", a quota bar, "Uses about X% of your monthly quota. You have Y% left."; the server's average cost of one mail and the AI pool left, from `GET api/v3/ai/flow/estimate`). When the estimate is more than the quota left, "Start" is disabled and the dialog names the longest period that fits, or says "Choose Only new mail.". "Setup" is disabled until the account's first sync is done.
  - Windows, macOS, "Disconnect": "Disconnect this account?" (an alert sheet on macOS, its check box below the message) stops Wino processing the account and takes its items out of the briefing; "Also delete its Intelligence data from this device" deletes its Wino Intelligence labels, priority and briefing items too; on-device AI results stay. The folder list leaves out Exchange system folders such as Sync Issues, Conflicts, Local Failures, Server Failures and Outbox. Pay, Track and Check in show only with a verified https link from a sender that passed DMARC; without one the card only opens the mail.
  - Windows, macOS, a set-up account (select its row): the status, "Change folders" (the folder step only; a folder added there is processed from new mail on, not its older mail), "Shown in Wino" > "Labels in the mail list", and "Data on this device" > "Intelligence data" ("Delete", confirmed by "Delete Intelligence data?").
  - Windows, macOS: each mail of a set-up account is processed once, new mail first, then the older mail from the start date, oldest to newest. The mails go to the server in batches of up to 100; related mails (one conversation, or the same people) form a chain that the server processes in order, and chains run at the same time. Each mail's labels, note and briefing items show as soon as its result arrives, and the status counts up ("Processing 40 of 169"). Its labels show only for a folder ticked for "Smart labels", sent mail included; "Action required" is shown when the server returns it. Accounts that are not set up are not processed automatically on any platform.
  - Linux: the same setup as Windows. Each account row of "Smart Labels and Daily Briefing" shows its status as the subtitle and a "Setup" or "Disconnect" button; a set-up account's row opens its details page (status, "Change folders", "Shown in Wino" > "Labels in the mail list" with a switch per label, "Data on this device" > "Intelligence data" > "Delete"). "Setup" opens a dialog with the same two steps, labels, defaults, estimate and limits as Windows ("Custom date" opens a date picker); "Disconnect" asks "Disconnect this account?" with "Also delete its Intelligence data from this device" (Cancel is the default). Mail is processed through the same mail flow as on Windows.
  - iPhone, iPad: the same setup and mail flow. Each account row shows its status under the address and "Setup" at the trailing edge; a set-up account opens its page ("Wino Intelligence" status, "Change folders", "Labels in the mail list", "Delete Intelligence data"). "Setup" is a two-step sheet ("Choose folders", "Next", then "Choose where to start" with the estimate and "Start"); "Disconnect" is at the end of the account's page and on a long press of the row, and asks in a sheet.
  - Android: the same setup and mail flow. Each account row has its status and a "Setup" or "Disconnect" button. "Setup" is a bottom sheet with the same two steps; a set-up account's row opens its page ("Status", "Change folders", "Labels in the mail list", "Data on this device" > "Delete").
  - A single message can be indexed from the reader ("Index message").
- **Needs:** Wino Intelligence and AI provider access. The website says up to 10 mailboxes; the app's limit is unverified. With Wino AI features (Pro), mail the on-device model reads that Intelligence will classify automatically keeps no local labels (see [Smart labels on this device](#smart-labels-on-this-device)); the two work together, Intelligence adding better labels and priority on top.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/MailClassificationPage.xaml`, `src/Wino.Mail.WinUI/Views/Account/WinoIntelligenceManagementPage.xaml`, `src/Wino.Mail.WinUI/Dialogs/IntelligenceSetupDialog.xaml`, `src/Wino.Mail.WinUI/Dialogs/IntelligenceDisconnectDialog.xaml`, `src/Wino.Mail.MacOS/Views/Settings/IntelligenceSubPages.cs`, `src/Wino.Mail.MacOS/Views/Settings/WinoIntelligenceManagementPageViewController.cs`, `src/Wino.Mail.MacOS/Views/Dialogs/IntelligenceSetupSheet.cs`, `src/Wino.Mail.MacOS/Infrastructure/AppKitDialogService.Intelligence.cs`, `src/Wino.Mail.Linux/Views/Dialogs/IntelligenceSetupDialog.cs`, `src/Wino.Mail.Linux/Views/Dialogs/IntelligenceDisconnectDialog.cs`, `src/Wino.Mail.Linux/Views/Settings/Intelligence/IntelligenceAccountPage.cs`, `src/Wino.Mail.UIKit/Views/Dialogs/IntelligenceSetupSheet.cs`, `src/Wino.Mail.UIKit/Views/Settings/WinoIntelligenceManagementPageViewController.cs`, `src/Wino.Mail.Android/Views/Settings/WinoAccountSettings/IntelligenceSetupSheet.cs`, `src/Wino.Services/IntelligenceSetupService.cs` (`IIntelligenceSetupService`)

### Daily briefing
- **What:** Every day Wino picks the messages that matter and sums each one up, with the next step ready (for example Pay invoice or Track shipment).
- **Where:**
  - Windows: the title bar button, in Mail, Calendar, People and Settings.
  - macOS: the toolbar, in Mail, Calendar, People and To Do.
  - iPhone, iPad: the button with the sun icon at the top of the side menu, in Mail, Calendar, People and To Do.
  - Android: the app bar action in Mail, Calendar, People and To Do; a bottom sheet on phones, a side sheet on tablets.
  - Linux: the header button, in Mail, Calendar, People and To Do.
  - All platforms: also from Settings > Wino Intelligence > "Smart Labels and Daily Briefing" > "Open daily briefing".
  - Windows, macOS, open items briefing: the categories To do, Waiting, Good to know and Done. To do, Waiting and Good to know get a dot when they have new items; Waiting shows the number of open items instead, in the accent colour while some are new. The title bar button shows its badge exactly when a category shows new items. Opening a category marks its items seen; this is kept after a restart. Narrator reads "new items" and the Waiting count with the category name. On macOS the categories are four tiles under the sign-in code card, each a radio button for VoiceOver (which reads "new items" and the Waiting count the same way), the toolbar's Daily briefing button carries the badge, each card has its action button ("Reply", "Pay", "Track shipment", "Check in", "Add to calendar") and a Done circle that is always visible, "Mark all as done" sits on each section header outside Done, and "Undo" shows in a bar at the foot of the panel. A click on a card opens the mail; right-click or Control-click a card for "Open mail", the action, "Mark as done" (or "Open again") and the values to copy.
  - Linux, open items briefing: the same categories, dots, Waiting count, time sections, sign-in code card, "Mark all as done" with "Undo" and header badge as Windows. Each card is one row: the sender picture, the title, "sender · date", the action button ("Reply", "Pay", "Track shipment", "Check in", "Add to calendar"; Pay, Track and Check in only with a verified link) and the Done circle, always visible. A click or Enter on a card opens the mail, Ctrl+D marks it done, and its right-click menu has "Open", the action, "Mark as done" and the values to copy. There is no Ignore, no swipe and no selection. Screen readers read the category with "new items" or the Waiting count.
  - iPhone, iPad, open items briefing: a sheet with the same categories, dots, Waiting count, sign-in code card, sections, "Mark all as done" and "Undo". Each card has its action button and the Done circle; a tap opens the mail and a long press has "Open mail", the action, "Mark as done" and the values to copy.
  - Android, open items briefing: the same in the bottom sheet or side sheet. A card's action is an icon button, with its name for TalkBack and on a long press of the button.
- **Needs:** Wino Intelligence, with at least one mail account set up and a folder ticked for "Briefing".
- **Code:** `src/Wino.Mail.WinUI/Controls/BriefingOpenItemsPanel.xaml`, `src/Wino.Mail.MacOS/Views/Extras/BriefingOpenItemsPanelViewController.cs`, `src/Wino.Mail.MacOS/Views/Extras/BriefingOpenItemViews.cs`, `src/Wino.Mail.ViewModels/BriefingOpenItemsPanelViewModel.cs`, `src/Wino.Mail.Linux/Views/Extras/BriefingOpenItemsPanel.cs`, `src/Wino.Mail.UIKit/Views/Extras/BriefingOpenItemsPanelViewController.cs`, `src/Wino.Mail.Android/Views/Extras/BriefingOpenItemsPanelView.cs`, `src/Wino.Mail.Android/Views/Extras/AndroidDailyBriefingPresenter.cs`

### Summaries and translations
- **What:** "Summarize" and "Translate" in the open message's Wino Intelligence header. Translate has "Source language", "Target language" and "Show original". On Windows, macOS, iPhone, iPad and Android both are icon buttons at the right of the reader's Wino Intelligence row (at the right end of the To line when the row has nothing to show) and work in place: Translate shows the two languages, "Translate" and close, then "Translating…" with "Cancel", then "Translated from" the language with "Show original" or "Show translation" and a button that removes the translation; Summarize shows "Summarizing…" with "Cancel", and the finished summary opens below the row with "Copy", "Regenerate" and close. Errors stay in the row with "Try again". "Default translation language" and "Summary language" are set on the Wino Intelligence page.
- **Where:**
  - All platforms: the reader. On iPhone, iPad and Android a tap on the Wino Intelligence card opens the full line and the other facts; the card shows only what Wino Intelligence stored.
- **Needs:** Wino Intelligence; each use counts against the monthly allowance.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/MailRenderingPage.Insights.cs`, `src/Wino.Mail.UIKit/Views/Mail/ReaderIntelligenceCard.cs`, `src/Wino.Mail.Android/Views/Mail/ReaderIntelligenceCard.cs`

### Rewrite
- **What:** "Rewrite" a draft for tone and clarity, then "Keep" or "Regenerate".
- **Where:** The composer on Windows, macOS, iPhone, iPad and Linux. Android is unverified.
- **Needs:** Wino Intelligence.
- **Code:** `src/Wino.Mail.WinUI/Views/Mail/ComposePage.xaml`, `src/Wino.Mail.Linux/Views/Mail/Compose/ComposeView.Rewrite.cs`

### Wino Assistant
- **What:** Type or speak a request ("find a message", "move mail", "add an event or task") and Wino does it from a floating bubble. A question whose answer is in a mail, such as "How much was the hotel?", goes to [Smart Search](#smart-search) without a "Yes" first and covers all accounts; "show mails from Anna" stays a normal search, and calendar and task requests work as before. A follow-up question takes its subject from the question before it. Settings:
  - "Voice shortcut", "Typing shortcut".
  - "Microphone" ("Test").
  - "Bubble position" (not on Linux: Wayland lets the compositor place the bubble).
  - "How Wino answers".
  - "Run requests without asking".
- **Where:**
  - Windows, macOS: Settings > Wino Intelligence > "Wino Assistant", plus the global shortcuts.
  - Linux: Settings > Wino Intelligence > "Wino Assistant". The desktop owns the keys (GlobalShortcuts portal): Wino proposes Ctrl+Alt+P to speak and Ctrl+Alt+A to type, the page shows the keys the desktop assigned, a switch per shortcut and "Change in system settings". Without the portal the same keys work while Wino Mail is in front. The microphone needs PulseAudio or PipeWire (libpulse).
  - iPhone, iPad, Android: not available.
- **Needs:** Wino Intelligence; each request counts against the monthly allowance.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/VoiceControlSettingsPage.xaml`, `src/Wino.Mail.MacOS/AppDelegate.Voice.cs`, `src/Wino.Mail.Linux/Infrastructure/Voice/`, `src/Wino.Mail.Linux/Views/Settings/Intelligence/VoiceControlSettingsPage.cs`

### What Wino remembers
- **What:** One memory of people, accounts, folders and defaults for [Smart Search](#smart-search) and [Wino Assistant](#wino-assistant). An answer you give to either of them ("Which Anna do you mean?") is used by both. It holds names, addresses and the words you use for them, never mail text. You can review it, "Forget" items and "Delete everything".
  - "Back up and sync" keeps an encrypted copy in the Wino Account and uses it on every device where you enter the memory password. Wino cannot read the copy or recover the password.
  - On a new device the page says "Your Wino Account has a backup", with "Restore" and "Start new". When the backup has another password, the page offers "Enter password" and "Replace backup".
- **Where:** Windows, macOS and Linux: Settings > Wino Intelligence > "What Wino remembers". The card shows how many items there are and whether they are backed up.
- **Needs:** Wino Intelligence.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/VoiceBrainPage.xaml`, `src/Wino.Mail.MacOS/Views/Settings/VoiceBrainPageViewController.cs`, `src/Wino.Mail.Linux/Views/Settings/Intelligence/VoiceBrainPage.cs`, `src/Wino.Agent.Runtime/Brain`

### MCP Server
- **What:** AI apps on the same computer (Claude Code, Claude Desktop, ChatGPT desktop, Codex and others that support MCP) use Wino: find and read mail, write drafts and mail, sort mail, and work with events and tasks. It is off until you turn it on. Settings:
  - "Let AI apps on this computer use Wino". The AI app and its provider receive what it reads.
  - "What they can do": "Read only" or "Read and make changes".
  - "Accounts": a switch for each account.
  - "Connected apps": "Connect an app" makes a key for each app and adds Wino to it: Claude Desktop opens and asks to install, Claude Code and ChatGPT/Codex get the setting directly. When Wino does not find the app, it copies the command or the setting. On macOS it always copies them for Claude Code and ChatGPT/Codex, because the system does not let Wino change the settings of other apps. "Remove" ends its access.
  - "Recent changes": what AI apps changed since Wino started.
- **Approval:** A small window (Windows: next to the system tray; macOS: under the menu bar icon or at the top right; Linux: where the desktop puts it) asks before mail or an invitation goes to another person, and before a large delete or archive and every delete of a draft. It shows the recipients, the mail and the attachments, with "Send", "Don't send" and "Edit in Wino". While Wino is locked, the same window asks for the PIN or Windows Hello, and that also unlocks Wino (macOS has no app lock). If no Wino window is open, Wino locks again 10 minutes after the last request of an AI app.
- **Checks:** A mail without a recipient, a subject or a body is refused. The "Check before sending" settings apply too. On macOS an AI app cannot name a file by its path: it gives the HTML itself, and the user attaches files.
- **Where:**
  - Windows, macOS, Linux: Settings > General > "AI Features" > "MCP Server".
  - iPhone, iPad, Android: not available.
- **Needs:** Wino must be running (in the background is enough).
- **Code:** `src/Wino.Core/Services/Mcp/`, `src/Wino.Mail.ViewModels/Mcp/`, `src/Wino.Mail.WinUI/Services/Mcp/McpApprovalService.cs`, `src/Wino.Mail.WinUI/Views/Mcp/McpApprovalView.xaml`, `src/Wino.Mail.WinUI/Views/Settings/AiFeaturesPage.xaml`, `src/Wino.Mail.MacOS/Infrastructure/Mcp/`, `src/Wino.Mail.MacOS/Views/Mcp/`, `src/Wino.Mail.Linux/Infrastructure/Mcp/`, `src/Wino.Mail.Linux/Views/Mcp/`

---

## Local AI

### On-Device AI settings
- **What:** The first part of the "AI Features" page, for the AI that runs on the device; the [MCP Server](#mcp-server) is the second part. A message at the top says why the system's model cannot run, when it cannot. "Wino AI features" is the switch for [Wino AI features](#wino-ai-features). Below it are the switch for the system's model ("Use Apple Intelligence" or "Use the Windows AI model") and one switch per feature, today "Short summary". Both are on by default and work only when the model is there. A device that cannot have the model does not show these switches. A message above the switches names the accounts where Wino Intelligence is on; when it is on for every account, the switches are disabled and keep their values.
- **Where:**
  - Windows, macOS, iPhone and iPad: Settings > General > "AI Features".
  - Linux: the same place, with only the "Wino AI features" switch.
  - Android: no.
  - Windows and macOS also show a tip at the Wino Account button, "On-device AI is available", when the model must be downloaded: "Open AI Features" and "Don't ask me again". It shows once per app start.
- **Needs:** Nothing for the page. On Windows, "Download" gets the Windows AI model; Wino never starts the download without a click. On Apple devices the system downloads the model when Apple Intelligence is on.
- **Code:** `src/Wino.Mail.ViewModels/DeviceAi/OnDeviceAiSettingsViewModel.cs`, `src/Wino.Mail.WinUI/Views/Settings/AiFeaturesPage.xaml`, `src/Wino.Mail.WinUI/ShellWindow.DeviceAiTip.cs`, `src/Wino.Mail.MacOS/Views/Settings/AiFeaturesPageViewController.cs`, `src/Wino.Mail.MacOS/Views/WinoAppShellViewController.DeviceAiTip.cs`, `src/Wino.Mail.UIKit/Views/Settings/AiFeaturesPageViewController.cs`, `src/Wino.Mail.Linux/Views/Settings/AiFeaturesPage.cs`

### Short summary
- **What:** One line about the opened message in the reader header, made on the device by the system's own AI model. The row shows "Summarizing..." while the model works. The row has only the icon and the line; a click opens the full line when it is cut. The line is in the language of the message. Wino reads the newest message without the quoted history, only when the message is opened. Drafts, junk, encrypted and very short messages get no line, and a message the model cannot summarize shows no row and no error. No mail leaves the device.
- **Where:** the row below the sender in the reader, on Windows, macOS, iPhone and iPad. Never in the mail list.
- **Needs:** Free, no Wino Account. macOS 26 or iOS 26 or later on a device with Apple Intelligence turned on, or a Copilot+ PC with the Windows AI model. "Short summary" on. An account that Wino Intelligence processes uses Wino Intelligence instead. The Windows model is not checked on a real Copilot+ PC yet.
- **Code:** `src/Wino.Services/DeviceAi/DeviceAiService.cs`, `src/Wino.Services/DeviceAi/DeviceSummaryPrompt.cs`, `src/Wino.Platform.Apple/Services/AppleDeviceTextModel.cs`, `src/Wino.Core.Apple.Bindings/DeviceAi`, `src/Wino.Platform.Windows/Services/WindowsDeviceTextModel.cs`

### Wino AI features
- **What:** One switch, "Wino AI features" ("Wino's own small language model runs on this device to read dates, times and details in what you type and read."), on by default. It turns Wino's on-device models on or off; today it covers the attachment content check, the dates found in messages and the checks when you send. The text model is built into the app and reads all seven supported languages (English, Turkish, German, Russian, Spanish, French and Italian) at once, so there is no language choice and nothing is downloaded. Nothing is sent to a server and there is no consent dialog. When the device cannot run the models the card shows "Wino AI features aren't supported on this device." (warning) or "Wino AI features couldn't start on this device." (error), and the switch is disabled. Without Pro the page shows "Wino AI features need Wino Mail Pro" with "See plans", and the switch is off and disabled.
- **Where:**
  - Windows, macOS (Apple silicon), Linux (x64), iPhone and iPad: Settings > General > "AI Features" > "Wino AI features".
  - Android: no.
- **Needs:** Wino Pro (see [Free vs paid](#free-vs-paid)), and a device that can run ONNX Runtime: Windows x64 or ARM64, macOS on Apple silicon, Linux x64, iPhone and iPad. The models ship inside the app (`Models/Nlu` for the text model, about 37 MB, and `Models/Magika`); Android ships neither. Opening the page checks the device without loading the runtime, so a device that cannot run it shows the message right away; a runtime that fails to load shows it after the first use. Turning the switch off stops a running analysis and unloads the models at once, and nothing loads them again until it is on; Windows also unloads them when it reports high memory use, and macOS when the system reports memory pressure.
- **Code:** `src/Wino.Mail.Rendering.Apple/MailEngineMemoryPressure.cs`, `src/Wino.Mail.ViewModels/DeviceAi/OnDeviceAiSettingsViewModel.cs`, `src/Wino.Services/LocalAi/WinoAiServices.cs`, `src/Wino.Services/LocalAi/LocalAiAvailability.cs`, `src/Wino.Services/LocalAi/WinoAiRuntimeState.cs`, `src/Wino.Services/LocalAi/LocalAiService.cs`, `src/Wino.Mail.WinUI/App.LocalAi.cs`, the Wino.AI packages (repository Wino-AI)

### Smart labels on this device
- **What:** Wino's local model reads every mail whose content is downloaded, once, and stores what it found: the smart labels Finance, Newsletter, Receipt, Security, Shipping, Social and Travel, and the dates, times, people and places in the current message. The mail list shows the labels as the same chips Wino Intelligence uses; when Intelligence later processes a message, its labels replace the local ones. Mail Wino Intelligence is going to classify gets no local labels, only its dates, people and places: that is mail in a folder the account reads for "Smart labels" or "Briefing" (Windows setup) or under "What gets indexed" of an account with Smart Labels indexing on and "New mail" set to "Automatic" (other platforms), while the subscription is active and its monthly allowance is not used up. On-demand accounts, other folders and users without Intelligence keep local labels; when indexing is turned off, a folder leaves the selection or the subscription or allowance ends, the next catch-up pass gives that mail its local labels. Mail already on the device is read by a catch-up pass a few minutes after the app starts (and once more after an app update brings a new model); new mail is read about 10 seconds after it is downloaded, in batches. The model is loaded only while a batch runs and is dropped when the batch ends; opening a mail that was read never loads it again. Important, priority and the daily briefing stay with Wino Intelligence. With a model that has the action heads (after pack-v13), mail the model says needs action (required, or required under a condition) gets the Action label, shown as a chip with the action as a short verb ("Sign", "Reply", "Verify"…; "Action required" when the model is unsure of the type and for pay, update details and approve, which misled on real mail; tooltip "Action required: Sign"), in warning colours when the action is required. A mail with a one-time code the model is sure of shows a "Copy code" chip (copy glyph) in place of the action chip, or first among its labels when it has no action; the chip only shows that there is a code (list chips cannot be clicked) and the reader header's Copy code button copies it. Mail the model thinks is spam, a scam or phishing shows only a "Potential junk" chip (shield glyph, warning colours) and no other chip. Both apply only to mail with local labels; Intelligence's labels show as before. Settings > (account) > Mail classification has a "Potential junk" switch beside the other indicators (on by default); turning it off hides the junk chip, and junk mail then shows no chips.
- **Where:**
  - Windows: the mail list rows.
  - macOS (Apple silicon) and Linux: the mail list rows (pending check).
  - iPhone and iPad: only mail that is opened; pending check.
  - Android: no.
- **Needs:** Wino AI features on (Pro) and the local model on the device; no Wino Intelligence. IMAP, Gmail and Outlook accounts (Exchange and POP3 mail has no message identity for the store). Turning Wino AI features off hides the local chips without deleting them.
- **Code:** `src/Wino.Services/LocalAi/LocalMailAnalysisService.cs`, `src/Wino.Services/MailIntelligenceStore.cs`, `src/Wino.Services/MailService.cs` (`HydrateIntelligenceMetadataAsync`), `src/Wino.Services/LocalAi/LocalMailLabels.cs` (`LocalMailAction`), `src/Wino.Mail.ViewModels/Data/MailIntelligenceTileFactory.cs`, `src/Wino.Mail.ViewModels/Intelligence/WinoIntelligenceHeaderPresenter.cs` (`VerificationCode`), `src/Wino.Mail.ViewModels/MailListPageViewModel.cs`, `src/Wino.Mail.ViewModels/Helpers/StoredInsightPlacement.cs`, `src/Wino.Mail.Rendering/EngineMailMessageReader.Insights.cs`

### Dates found in messages
- **What:** After a message is drawn, Wino shows the dates its local model found in the message, with the time the message was sent as "now" ("Friday" is the Friday after it was sent). A downloaded mail is read once and its dates are stored (see [Smart labels on this device](#smart-labels-on-this-device)); only the current message is read, so dates in quoted history are not underlined. A message opened from a file is read when it is shown. Dates, times and ranges it is fairly sure of (50% or more) are underlined (Settings > Mail > Rendering > "Dates in messages"). A time written next to a day belongs to it and is underlined with it as one date ("Friday at 3pm"); a time written alone falls on the day the message was sent; "in 10 minutes" is not underlined. Clicking or right-clicking one shows the date ("Friday, December 11, 2026, 3:00 PM", a range "… – …") with "Add to calendar", "Create task" and "Copy". Add to calendar opens a new event: the whole days of a date or range, or the time with the written end, else one hour.
- **Where:**
  - Windows: the reading pane and pop-out reader.
  - macOS (Apple silicon): the reading pane and pop-out reader.
  - Linux: the reading pane and pop-out reader.
  - iPhone, iPad and Android: no (no local model; there is no rule-based fallback).
- **Needs:** Wino AI features on (Pro), the local model on the device, and "Dates in messages" on.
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
- **Needs:** Wino AI features on (Pro) and the local model on the device.
- **Code:** `src/Wino.Mail.ViewModels/Suggestions/SuggestionPillSet.cs`, `src/Wino.Mail.ViewModels/ToDoPageViewModel.QuickAddPills.cs`, `src/Wino.Mail.ViewModels/Calendar/CalendarPageViewModel.QuickEventPills.cs`, `src/Wino.Mail.WinUI/Controls/SuggestionPillBar.xaml`, `src/Wino.Mail.WinUI/Styles/WinoPill.xaml`

### Suggestion chips
- **What:** One strip of chips above the body of a message or a draft, for what the local model found. The whole chip is the click target and the icon at its end says what a click does. Nothing is created, filled or set until you click.
  - Reader: "Meeting" (a meeting request with a day and a time or place), "Deadline" (a deadline, or a day with by, before or until), "Follow up" (a request with a day and nothing to attend, such as "let me know in a week") and "Flight" (a flight number with a day) end in a chevron and open a menu with "Add to calendar" and "Create task" (Flight: "Add to calendar" only), then "Dismiss". "Add to calendar" opens the new event filled in; "Create task" opens the task dialog with the lists of the message's account. "Code", "Tracking" and "Order" end in a copy icon; a click copies the value and the icon is a check for two seconds.
  - Composer: read from your own text, one sentence at a time, about a second after you stop typing. "Meeting" ("Add to calendar after sending") and "You promised" ("Create task after sending") end in a chevron; picking an item only chooses it (the chip shows a check, picking it again clears it). When the server has taken the message, Wino creates the event in the default calendar and the task in the default list of the sending account, with the subject, the day and time and a place it found, no attendees, and no message. With Send later the event and the task are created when you schedule the message. A failed or undone send creates nothing. "Remind me if no reply by" ends in a bell: one click turns on the follow-up reminder for that day, a second click turns it off. "Attachment" ("Nothing is attached yet") opens the file picker.
  - Only the account of the message or the draft counts: without a task list in that account there is no "Create task", without a calendar it can write to no "Add to calendar", and a chip with nothing left is not shown.
  - At most three chips. Messages with an unsubscribe header get codes, numbers and flights only; a message with an invitation gets no meeting chip; days in the past offer nothing. "Dismiss" is the last menu item, and a right-click (or Shift+F10) on a chip without a menu; "Dismiss all" is at the end of the strip. A dismissed chip stays away for that message.
- **Where:**
  - Windows: the reader and the pop-out reader show one Wino Intelligence row for Wino Intelligence and the suggestions: no box, no title, 32 px high, its text on the text edge of the mail header and body. From left to right: the lead action button, the summary sentence (without one, the first suggestion's kind and value, such as "Meeting  Thu, Jan 7, 3:00 PM"), the labels, then the Translate and Summarize icon buttons and the chevron at the far right. The lead action is a link with its icon (no fill at rest, accent text like a hyperlink) and runs its first action on one click ("Copy 482913", "Pay 84.20 EUR"; beside a summary a fact without a verb reads its kind and value, such as "Meeting  Thu 3:00 PM"; a reply the sender waits for reads "Reply" in accent text instead of an "Action required" label; after Create task it is the plain status "Task created"). Clicking anywhere else on the row, Enter or Space opens it; the row itself stays as it is, only its fill changes on hover and press. The opened part shows a cut summary in full, then one quiet row per fact (icon, kind, value and its actions such as "Add to calendar", "Create task" or "Copy", shown as links); the lead fact has a row only when it offers more than the lead button's action, and then shows its kind, value and those other actions. The reader card has no dismiss: no dismiss buttons, no "Dismiss all", and it shows suggestions dismissed earlier again. Right-click or Shift+F10 on a fact offers its actions. Every row of the card, opened or not, starts on the mail header's text edge, and its last button ends on the header's right edge. With nothing more to show the row has no chevron and does not open. With Wino Intelligence on and nothing found there is no row: Translate and Summarize sit at the right end of the To line. With neither, nothing is shown. Esc closes an open form first, then the row. A reader 540 px wide or narrower puts the summary (two lines at most) and the labels under the first line. Actions Wino Intelligence stored for the mail come first, with the briefing card's buttons (Copy code, Add to calendar, Reply, and Pay, Track or Check in only with a verified https link). One fact is one button: a Wino Intelligence reply and the device's follow-up are one Reply, events match by their start and due dates by their day, and a code the device verified replaces a chip that read the same digits as "Tracking". The suggestions work without Wino Intelligence and Wino Intelligence without them; Narrator calls the row "Wino Intelligence", or "Suggestions" when Wino Intelligence is off. The composer keeps the strip above the body.
  - macOS (Apple silicon): the reader and the pop-out reader show the same one Wino Intelligence card as Windows, under the sender block: a grey monochrome sparkle, the lead action as a link ("Reply", "Copy 482913", "Create task", "Process" while the message is not processed), the summary sentence or the first suggestion's kind and value, the labels as plain text with a small icon (the same labels as the mail list, without "Action required" and "Copy code" while a lead button carries them), then the Translate and Summarize icon buttons, always visible, and the chevron at the far right. A click anywhere else on the row, or Space and Return when keyboard navigation is on, opens or closes it; VoiceOver reads the row as a disclosure. The opened part shows a cut line in full, one row per further fact with its actions as links (right-click or Control-click for the same actions), and the translation form (source and target language, "Translate", "Translating…" with "Cancel", "Translated from" the language with "Show original" or "Show translation" and "Remove translation") or the summary ("Summarizing…" with "Cancel", the summary with "Copy", "Regenerate" and "Close summary"). Failures stay in the card with "Try again". Nothing in the card can be dismissed, and suggestions dismissed earlier show again. A reader 540 pt wide or narrower puts the line (two lines at most) and the labels under the first line. With Wino Intelligence on and nothing to show there is no card: Translate and Summarize sit at the end of the To line. The composer keeps the strip above the body; its chip menus are pop-up menus and a right-click or Control-click on any chip shows its menu with "Dismiss".
  - Linux: the reader shows one Wino Intelligence card like Windows: a quiet grey sparkle, the lead action as a link, the summary (without one, the first suggestion's kind and value), the same labels as the mail list, the Translate and Summarize icon buttons (always visible) and the chevron at the far right. A click anywhere on the row outside its buttons opens and closes the card; the opened card shows a cut summary in full, the deadline, the suggestions (kind, value and their actions as links) and the Translate or Summarize panel. Nothing can be dismissed. With Wino Intelligence on and nothing found there is no card and the two icon buttons sit at the end of the To line. The composer keeps the strip above the body; a right-click, a long press, the Menu key or Shift+F10 on a chip shows its menu with "Dismiss".
  - iPhone, iPad and Android: no.
- **Needs:** Wino AI features on and available, and the local model on the device. Task items need To Do on with a list, and calendar items need Calendar on with a writable calendar, in the account of the message.
- **Code:** `src/Wino.Mail.MacOS/Views/Mail/ReaderIntelligenceCard.cs`, `src/Wino.Mail.MacOS/Views/Mail/MailRenderingPageViewController.Intelligence.cs`, `src/Wino.Mail.ViewModels/Suggestions/MailSuggestion.cs`, `src/Wino.Mail.ViewModels/Suggestions/MailSuggestionBuilder.cs`, `src/Wino.Mail.ViewModels/Suggestions/SuggestionDismissals.cs`, `src/Wino.Mail.ViewModels/Suggestions/ReaderSuggestionMerger.cs`, `src/Wino.Mail.ViewModels/Suggestions/AfterSendSuggestionActions.cs`, `controls/Wino.Mail.Controls.WinUI/IntelligenceHeader/WinoIntelligenceHeader.Compact.cs`, `src/Wino.Mail.ViewModels/Links/ConnectedItemsCoordinator.Suggestions.cs`, `src/Wino.Mail.ViewModels/MailRenderingPageViewModel.Suggestions.cs`, `src/Wino.Mail.ViewModels/ComposePageViewModel.Suggestions.cs`, `src/Wino.Mail.WinUI/Controls/MailSuggestionPresenter.xaml`, `src/Wino.Mail.MacOS/Views/Mail/MailSuggestionStrip.cs`, `src/Wino.Mail.Linux/Views/Mail/MailSuggestionStrip.cs`, `controls/Wino.Mail.Controls.Linux/Intelligence/WinoIntelligenceHeader.cs`, `src/Wino.Mail.Linux/Views/Mail/MailReaderView.IntelligenceActions.cs`

### Checks when you send
- **What:** In the mail composer the local model reads your own text (not the quoted message or the signature).
  - Dates and times you write get a dotted underline about half a second after you stop typing. Right-clicking one shows the date with "Add to calendar" (a new event with the subject; the draft is saved first) and "Create task".
  - At Send, when the text mentions an attachment and nothing is attached (pictures in the text do not count), "Check before sending" lists "No attachment" ("The message mentions an attachment, but nothing is attached.") with "Attach files"; "Send anyway" sends.
- **Where:** Windows, macOS (Apple silicon) and Linux: the composer. iPhone, iPad and Android: no.
- **Needs:** Wino AI features on (Pro), and the local model on the device. The attachment check also needs Settings > Mail > Rendering > "Check before sending".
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

### Custom notification sounds
- **What:** Rules that change the sound of a new-mail notification. A rule has one condition ("Sender": an address such as `anna@company.com` or a domain such as `@company.com`; or "Subject contains") and one sound: a built-in one or your own WAV or MP3 file ("Choose a file…"), which Wino copies. The first matching rule wins; drag a rule, or press Alt+Up or Alt+Down on it, to change the order. One list applies to all accounts.
  - A rule never raises a notification on its own: quiet hours, snooze and "Notify for" work as before. A summary of several new messages keeps the normal sound, and so does a notification that shows neither sender nor subject ("Hide notification content", or "Show in the notification" set to "Nothing — “New message”").
  - "Reset notification settings" also removes all rules and the copied sound files.
  - The rules are part of the settings backup, but the sound files are not. A rule whose file is missing on a device plays the normal sound.
- **Where:** Windows and macOS: Settings > General > Notifications > "New mail" > "Custom notifications". macOS: the sounds are the Mac's alert sounds; your own file cannot be chosen, because the Mac's notification center does not play a file from the app's own storage, and a rule from another device that has one plays the normal sound. The row menu has "Move up" and "Move down".
  - Linux: the same place. Your own file is a WAV (8 or 16 bits) or Ogg Vorbis file; MP3 does not play, because the desktop's sound library cannot read it.
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/CustomNotificationSoundsPage.xaml`, `src/Wino.Mail.ViewModels/Common/CustomNotificationSoundsPageViewModel.cs`, `src/Wino.Services/CustomNotificationSoundService.cs`, `src/Wino.Core.Domain/Models/Notifications/CustomNotificationSoundMatcher.cs`, `src/Wino.Mail.MacOS/Views/Settings/CustomNotificationSoundsPageViewController.cs`, `src/Wino.Platform.Apple/Services/AppleCustomNotificationSounds.cs`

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

### Live notifications (push relay)
- **What:** Get updates as soon as mail reaches your server, instead of waiting for the next sync ("Realtime Push Notifications"). If live updates drop, the page shows "Live updates are disconnected" with "Reconnect now".
- **Where:**
  - Windows: Settings > General > Notifications > "Realtime Push Notifications".
  - iPhone, iPad: always on. "Send test notification" is on the Notifications page, and new-mail alerts show the real sender and subject.
  - macOS: live updates over a socket while the app runs (no push).
  - Android: Firebase push is built but not yet relied on (unverified).
  - Linux: not available yet.
- **Needs:** Nothing. No Wino Account is needed (the owner confirmed it was dropped; the "Sign in to your Wino Account to use live notifications." string and `PushRelayAvailability.SignInRequired` are leftovers).
- **Code:** `src/Wino.Core.Domain/Enums/PushRelayEnums.cs`, `docs/push-relay-design.md`, `src/Wino.Mail.iOS.NotificationService/NotificationService.cs`

---

## Desktop integration

### Companion (system tray / menu bar)
- **What:** A small "Wino at a glance" window. It shows calendar events, unread messages (with Mark read and Archive), tasks ("My Day" or "Based on due date") and favorite contacts, and has a "Global companion shortcut".
- **Where:**
  - Windows: Settings > General > Companion; open it from the tray icon. Right-click the icon to open Wino Mail, Wino Calendar, Wino People, or Wino To Do. A hidden mode is left off the menu. With separate mode windows on, each item opens that mode's window.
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
- **Code:** `src/Wino.Core.Domain/Models/Settings/SettingsSearchEntry.cs` (`Search`)

---

## Privacy & security

### App lock
- **What:** Wino asks you to unlock each time its window opens, also from the system tray. "Unlock with" offers Windows Hello or a "Wino Mail PIN" (4 to 12 digits). If you forget the PIN, the only way back in is to reset Wino Mail's data. "Read-only notifications" can keep arriving while Wino is locked.
- **Where:**
  - Windows: Settings > General > App lock (Windows Hello or PIN).
  - Linux: Settings > General > App lock (PIN only).
  - macOS, iPhone, iPad, Android: not available.
- **Needs:** Working secure storage on the device.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/AppLockPage.xaml`, `src/Wino.Mail.WinUI/Views/AppLockScreenPage.xaml`, `src/Wino.Mail.Linux/Views/AppLock/`

### Attachment safety (Windows)
- **What:** "Check attachments with Windows Security before opening" and "Warn before opening files that can run programs".
- **Where:** Windows only: Settings > Mail > Privacy & security > "Attachments".
- **Needs:** Nothing.
- **Code:** `src/Wino.Mail.WinUI/Views/Settings/PrivacySecurityPage.xaml`

### Attachment content check
- **What:** Wino checks what an attachment really contains (Magika, on the device). When the content does not match the file's extension, the attachment shows a warning and opening it asks first ("File type doesn't match"). When the check is not available nothing is shown.
- **Where:**
  - Windows: the reading pane, compose, and calendar event details and compose.
  - macOS: compose only, on Apple silicon.
  - iPhone and iPad: compose only.
  - Android and Linux: no.
- **Needs:** Pro, and Wino AI features on where the switch exists (Settings > General > "AI Features"). Without Pro there is no check on any platform.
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
    - F5 synchronizes the current mode, like the title bar's synchronization button (Windows).
    - Ctrl+F find in the open message; F3 and Shift+F3 find the next and previous match, Esc closes the find bar (Windows).
    - Ctrl+Shift+V pastes plain text in the composer (Windows).
    - Right and Left expand and collapse a conversation in the message list; Right on an expanded conversation moves to its first message, and Left on a message moves back to its conversation (Windows).
    - Cmd+, opens Settings on macOS (it cannot be given to a shortcut there); Ctrl+comma on Linux.
    - Cmd+1 to Cmd+4 switch modes on macOS.
    - Opt+Cmd+F searches on macOS.
  - **Global shortcuts** (Windows, macOS): the companion shortcut and the Wino Assistant voice and typing shortcuts. On Linux the Wino Assistant shortcuts (Ctrl+Alt+P, Ctrl+Alt+A) go through the desktop's GlobalShortcuts portal and also work as fixed keys while Wino Mail is in front.
  - **Shortcuts in tooltips** (Windows, macOS and Linux): the tooltips of the reader's and the message list's action buttons, "New mail", "New event", "New contact", "Send", the title bar's synchronization button and the find bar name the shortcut, for example "Synchronize mail (F5)" or "Reply (Ctrl+R)". They follow the shortcuts set in Settings. On macOS they use the menu notation ("Reply (⌘R)", "Next match (⌘G)"), the toolbar's mail action buttons name them too. On macOS ⇧⌘N (File > "Synchronize") synchronizes the current mode, as F5 does on Windows, and the synchronization button names it. On Linux the find bar names its own keys there: Return, Shift+Return and Escape.
- **Where:**
  - Windows, macOS, Linux, iPad: Settings > General > Keyboard Shortcuts.
  - iPhone, Android: not available.
- **Needs:** A hardware keyboard.
- **Code:** `src/Wino.Services/KeyboardShortcutService.cs`, `src/Wino.Mail.WinUI/Views/Settings/KeyboardShortcutsPage.xaml`, `src/Wino.Mail.Linux/Infrastructure/LinuxKeymap.cs`

### Command palette
- **What:** A search box over the app, opened with Ctrl+Shift+O (Cmd+Shift+O on the Mac) while Wino Mail is in front. The same shortcut or a click outside closes it.
  - **Empty box:** "Pinned" (up to 8, in your order), "Recent" (the 3 last used), then "Suggested": each account with up to 3 folders (Inbox, then your most used and pinned folders, in folder pane order), then "Go to", "Quick actions", "Create" and "Settings". 20 items at most.
  - **Typing:** every match. Folders are grouped under their account; typing an account's name lists its special and pinned folders first. Letters in order also match from three letters ("inbx"). Pinned and often used items rank higher.
  - **Dates:** "today", "tomorrow", a weekday, "next friday", "dec 25", "25 dec" or 2026-12-25 adds "Open …", which shows that day in Calendar.
  - **Wino Assistant:** from three letters, "Ask Wino Assistant: “…”" opens the assistant with the text, when Wino Intelligence and voice control are on.
  - **Prefixes:** `>` quick actions, modes and create items; `@` folders; `#` settings pages and settings.
  - **Quick actions:** dark or light theme, element theme, conversation threading, preview text, mail spacing, mark as read, calendar view, display language, pause notifications for 1 hour, synchronize all accounts, lock Wino now, show today in Calendar, What's new, open the logs folder. Switches flip in place and the palette stays open; a choice opens an inline list that applies at once.
  - **Keys:** Up and Down move, Enter runs, Esc clears the text and then closes, Tab on a folder limits the search to its account, Ctrl+P (Cmd+P) pins or unpins, Alt+Up and Alt+Down (Option on the Mac) reorder pins.
  - Items that cannot run now stay listed and the footer says why (the theme switch under a theme that sets its own mode, Lock Wino now without an app lock).
- **Where:**
  - Windows, macOS, Linux: Settings > General > Command palette ("Command palette" switch, "Shortcut", "Reset to default", "Clear history"). Clearing the history keeps pins.
  - iPhone, iPad, Android: not available.
- **Needs:** A hardware keyboard.
- **Code:** `src/Wino.Mail.ViewModels/CommandPalette/`, `src/Wino.Services/CommandPaletteUsageService.cs`, `src/Wino.Core.Domain/Models/Settings/SettingsSearchEntry.cs` (`GetSearchEntries`)

### Accessibility
- **What:** The Accessibility page holds the interface scale and options that adapt focus, keyboard navigation and announcements for screen readers and keyboard-only use. There is no master switch: every option works on its own and is off by default, and with every default Wino behaves as it does without them.
  - **Display:** "Interface scale" (80%, 90%, 100%, 110%, 125%, 150%) makes text and controls larger or smaller in every window, on top of the display's scale. On Windows it needs a Windows App SDK that allows it; otherwise the row is disabled and says so.
  - **Focus:** "Start in the main list", "Go to the list after choosing a folder or list", "Stay in place after delete".
  - **Navigation keys:** "Pane and item keys". Next pane F6, Previous pane Shift+F6, Switch to Mail / Calendar / Contacts / To Do Ctrl+1 to Ctrl+4, Next message Ctrl+period, Previous message Ctrl+comma; "Go to navigation pane", "Go to list" and "Go to open item" are not assigned. Each key is changed with "Change" and also appears in Keyboard Shortcuts. Pane keys work in every mode and while writing a message; in a pop-out window they move between the header and the text.
  - **Announcements:** "Announce results" speaks the result of actions, empty folders and lists, and the new calendar period.
  - **Reading mail:** "Arrow keys in the message list" ("Open the message", the default, or "Only move focus; Enter opens"; on Windows Space then opens the focused message and stays in the list), "Enter opens the message text", "Fewer Tab stops in the reading pane".
  - When a screen reader is running (Narrator or any reader that sets the system screen reader flag) and every option still has its default, Wino asks once, at the first window or after the welcome page: "Turn on the screen reader options?" with "Turn on" and "Not now". "Turn on" turns every option on, with "Only move focus; Enter opens"; either answer is final.
- **Where:** Windows, macOS and Linux: Settings > General > Accessibility. Other platforms: not available.
  - **macOS:** the same options, with Mac keys and AppKit focus:
    - Keys: Next pane F6, Previous pane ⇧F6 (sidebar, list, reading pane or composer, details), Switch to Mail / Calendar / Contacts / To Do ⌘1 to ⌘4 (the View menu keys; with "Pane and item keys" on they also put focus on the list), Next message ⌃] and Previous message ⌃[, the keys Outlook for Mac uses. ⌘, opens Settings and ⌘. cancels in dialogs, so neither is used, and ⌘, cannot be given to any shortcut. On most Mac keyboards F6 needs Fn unless "Use F1, F2, etc. keys as standard function keys" is on. The key recorder records function keys, comma, period and the other punctuation keys.
    - "Start in the main list" applies at launch, when a mode is switched, and when the window comes back from the Dock or from the background.
    - "Go to the list after choosing a folder or list" follows Return or Space on a sidebar row; arrow keys still open the row they reach and keep focus in the sidebar, and a click never moves focus.
    - "Only move focus; Enter opens": AppKit lists have no focus apart from the selection, so arrow keys move a highlight that VoiceOver reads without opening the message; Return opens it, a click opens the clicked row, and mail actions (Delete, the Message menu, the toolbar) act on the highlighted rows.
    - "Enter opens the message text" puts focus in the message text with the caret at the top; Escape goes back to the message's row.
    - "Stay in place after delete": after a delete, archive or move the list highlights the row that took the removed one's place (Auto select next item still opens it); To Do and Contacts select the next task or contact. The calendar surface keeps focus by itself.
    - "Fewer Tab stops in the reading pane" makes the reader's commands and its recipients one Tab stop each, walked with the arrow keys. Tab reaches buttons only while Full Keyboard Access (System Settings > Keyboard > Keyboard navigation) is on; without it nothing changes.
    - In a popped-out reader or composer window the pane keys move between the header and the text.
    - The one-time offer is a sheet on the main window, or on the welcome window after Get started, when VoiceOver is running.
  - **Linux:** the same page in GNOME preferences style, with a "Change" button on each key:
    - Keys: Next pane F6, Previous pane Shift+F6, Switch to Mail / Calendar / Contacts / To Do Ctrl+1 to Ctrl+4, Next message Ctrl+period. Previous message is not assigned, because Ctrl+comma opens Settings in GNOME apps and cannot be given to any shortcut; Alt+Up and Alt+Down always move to the previous and next message. A key may be changed to the fixed Linux key that already does the same thing (F6, Shift+F6, Ctrl+1 to Ctrl+4).
    - "Start in the main list" applies at launch, when a mode is switched, when the window comes back from the background and after the app lock opens.
    - "Go to the list after choosing a folder or list" follows Enter on a sidebar row: the list takes focus once it has loaded, and an empty folder is announced instead.
    - "Only move focus; Enter opens": Up, Down, Page Up, Page Down, Home and End move focus without selecting; Space opens the focused message and stays in the list; mail keys act on the focused row.
    - "Enter opens the message text" puts focus in the message text with the caret at the top; Escape goes back to the list. Next and Previous message keep focus in the text when it was there.
    - "Fewer Tab stops in the reading pane" is not shown: GTK has no single Tab stop for a group of controls.
    - The screen reader is detected through the AT-SPI status, GNOME's screen reader switch or a running Orca; announcements go to Orca through GTK. The one-time offer appears once the main window has loaded (after the app lock opens).
- **Needs:** Nothing.
- **Code:** `src/Wino.Core.Domain/Models/Accessibility/AccessibilityBehavior.cs`, `src/Wino.Mail.ViewModels/Common/AccessibilityPageViewModel.cs`, `src/Wino.Mail.ViewModels/Common/AccessibilityModeOffer.cs`, `src/Wino.Mail.WinUI/Views/Settings/AccessibilityPage.xaml`, `src/Wino.Mail.WinUI/Views/WinoAppShell.Accessibility.cs`, `src/Wino.Mail.WinUI/Views/Mail/MailListPage.AccessibilityMode.cs`, `src/Wino.Mail.WinUI/UiScale/UiScaleController.cs`, `src/Wino.Mail.MacOS/Infrastructure/MacUiScaleController.cs`, `src/Wino.Mail.Linux/Infrastructure/LinuxUiScaleController.cs`, `src/Wino.Platform.Windows/Services/WindowsScreenReaderDetector.cs`, `src/Wino.Mail.MacOS/Views/Settings/AccessibilityPageViewController.cs`, `src/Wino.Platform.MacOS/Services/MacScreenReaderAnnouncer.cs`, `src/Wino.Mail.MacOS/Views/WinoAppShellViewController.Accessibility.cs`, `src/Wino.Mail.MacOS/Views/Mail/MailListPageViewController.Accessibility.cs`, `src/Wino.Mail.MacOS/Infrastructure/AccessibilityPanes.cs`, `src/Wino.Platform.MacOS/Services/MacShortcutPlatformService.cs`, `src/Wino.Mail.Linux/Views/Settings/AccessibilityPage.cs`, `src/Wino.Mail.Linux/Views/Shell/ShellView.Accessibility.cs`, `src/Wino.Mail.Linux/Views/Mail/MailListView.Accessibility.cs`, `src/Wino.Platform.Linux/Services/LinuxScreenReader.cs`

---

## Troubleshooting

### Logs and diagnostics
- **What:** "Enable Logs", then "Share" or "Upload Logs" to send them to support with your "Diagnostic ID". The About page also has "Email support" (opens a new mail to support@winomail.app) and links to Website, GitHub, Discord Channel, "Rate in Store", "Donate via PayPal" (not on Android or in the App Store apps) and Privacy Policy.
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

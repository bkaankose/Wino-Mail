# Wino Mail for Android: design decisions

Decided on 13 and 14 October 2026; current state recorded on 15 October 2026. These decisions fix the shell, workflow, control, and background choices for the Android app in `src/Wino.Mail.Android`, its platform project `src/Wino.Platform.Android`, and the Android control libraries under `controls/`. Shared ViewModels, services, sync, storage, and the HTML reader/editor engine are unchanged by them.

Design canvases: the Material 3 canvas <https://claude.ai/artifact/NM38t5DoovdXgBR8fZAHEg> (24 boards, the current look reference) and the first canvas <https://claude.ai/artifact/NDKJ6H5EJ8FR8Qi8CqnBTc> (Decisions board A1 to A12). The owner overrides in [Material 3 pass](#material-3-pass-and-owner-overrides) win over both. Background study: [Android port investigation](android-port-investigation.md); where it differs, this document wins.

Build, emulator, and verification commands are in [Android development](harness/development-android.md). The [iOS design decisions](ios-design-decisions.md) and the [macOS design decisions](macos-design-decisions.md) apply where this document is silent; shared naming and order come from the [Wino design guideline](wino-design-guideline.md).

## Principles

1. **Native first.** C# on .NET for Android with classic Views, XML layouts, AndroidX, and Material Components. No Compose, MAUI, or Uno. Wino draws only the mail row, folder row, avatar, pills, chips, zone backdrop, info bar, and settings cards, as on Apple.
2. **Width decides the layout.** The window size class picks the layout, never the device type or orientation.
3. **Shared backend.** Views bind through explicit C# adapters to the shared ViewModels. When an Android screen needs a rule that exists only in the Mac or iOS head, move it to shared code first; never write a third copy.

## Settled decisions

| Topic | Decision |
| --- | --- |
| Package | `com.winomail.android`, minSdk 24 (Android 7.0, required by Play automatic protection), targetSdk 36. Apple uses `com.winomail.macos` for universal purchase; Play has no equivalent, and the id cannot change after the first Play upload. |
| Runtime | Mono: JIT in Debug, full AOT without LLVM and full trimming in Release (LLVM breaks async file reads, dotnet/runtime#104167), `android-arm64` only. `PublishAot=false`; shared code stays Native AOT-clean. |
| Size classes | Compact (< 600 dp): single pane with bottom navigation. Medium (600 to 1199 dp: every phone in landscape and tablets under 1200 dp): navigation rail, list, and reader. Expanded (Material 3 large, 1200 dp and wider): the Windows layout with the pinned drawer and the mode card at its foot. Under 1200 dp the 320 dp pane and 420 dp list left the reader about 250 dp wide (18 Oct 2026), so those tablets keep the rail. Expanded also needs 480 dp of height, so phones in landscape get the medium layout. Layout resources `layout`, `layout-w600dp` (and `layout-w600dp-h480dp`), `layout-w1200dp-h480dp`. |
| Modes | Mail, Calendar, Contacts, and To Do. Settings is never a mode: the avatar in the drawer header, the rail foot, or the expanded mode card opens it. |
| Look | The theme wallpaper paints behind everything, bars are translucent (blurred on API 31 and later), content sits in one rounded zone (10 dp), glyphs come from the WinoIcons fonts in the Material Rounded set (20 Oct 2026; fixed, not a setting), text uses Roboto. Material icons only for menu, back, close, and overflow. Material 3 DayNight theme with Wino tokens; no dynamic colour. |
| New mail | FAB on compact, rail button on medium, toolbar button on expanded. The drawer keeps the Windows "New mail" row. |
| Reader commands | Compact: a 64 dp top app bar with Back, Mark unread, and the overflow; a bottom app bar with Archive, Delete, Move, and Flag and Reply as the tonal FAB (Material pass, 14 Oct). Medium and expanded: the reader's top command bar, as on Windows. |
| Mail list | A 64 dp small top app bar (menu, title, search, overflow; no subtitle) and a 40 dp header row: Focused/Other as a compact 32 dp segmented button without a check, the active-filter chip, and the filter button at the row's end (owner, 18 Oct). A folder without Focused/Other keeps the filter in the search bar. The overflow holds Select only: New mail is the FAB and Settings opens from the drawer. Date groups are list subheaders. Rows follow the density preference on phones and tablets (Settings > Message List > Density); a phone that never chose one starts at Medium. Multi-select is a contextual `ActionMode`. Swipes through `ItemTouchHelper`. There is no Sync button: pull to refresh is the only way to synchronize. Undo and status messages are snackbars. |
| Sheets and dialogs | Move to folder, filters, the daily briefing (compact), and pickers are bottom sheets. On medium and expanded widths the daily briefing is a 400 dp side sheet; its app bar action shows only through the shared entitlement rule (`DailyBriefingAvailability`). Prompts are Material alert dialogs with consequence-led buttons; undo uses a snackbar. |
| Not on phones | Hover actions, reading-pane options, Companion, extra windows, tray, and global hotkeys. Keyboard shortcuts remain for hardware keyboards. |
| Settings | Settings keep the Windows groups, names, and order. Rows, groups and pages follow [Mobile settings rules](#mobile-settings-rules-1-dec-2026). |
| Gmail sign-in | Play services `AuthorizationClient` (on-device access token, silent re-authorization, no server, no refresh token on the device). Without Play services, or for an account with a stored Google token, the shared `GmailAuthenticator` loopback flow in a Custom Tab with the existing desktop client. |
| Outlook sign-in | MSAL Android in the system browser, redirect `msauth://com.winomail.android/<signature hash>`. The broker (Microsoft Authenticator) is off until its result handling can be tested. |
| Storage | Data under `NoBackupFilesDir`; Auto Backup off. Credentials are files protected by the shared AES-GCM envelope with a key wrapped by a non-exportable Android Keystore key; no plaintext fallback. |
| Attachments | Open through the system (`ACTION_VIEW` on a `FileProvider` URI). Magika content-type classification is not on Android (`WINO_ML_UNSUPPORTED`). |
| Distribution | Google Play is the target; local testing uses APKs. Play Billing and purchases are out of v1. See [Android release packages](releases-android.md). |

## Control mapping

| Screen | Views |
| --- | --- |
| Shell | One `Activity`: `DrawerLayout`, `CoordinatorLayout` with `AppBarLayout` and `MaterialToolbar`, `FragmentContainerView`, `BottomNavigationView`; `NavigationRailView` and a pinned drawer in the medium and expanded layouts |
| Drawer | `NavigationView` hosting a `RecyclerView` of account headers, folder rows, info bar, and footer rows; mode card only on expanded |
| Folder list | `RecyclerView` with the Wino list adapter (`DiffUtil`), sticky group strips, swipes, `SwipeRefreshLayout`, FAB anchored to the zone |
| Two panes | Fixed `LinearLayout` panes on medium (list 360 dp, reader fills); fixed three-zone grid on expanded (pane 320 dp, list 420 dp, reader fills) |
| Reader | Header, the native mail renderer's `MailView` (shared `EngineMailMessageReader`), print and Save as PDF through the system print dialog, attachments as outlined tiles (`AttachmentTiles`: a file-type badge on the shared accent color, the name ellipsized in the middle, "size · type"; the same tile in compose and the calendar pages, issue #1000); `BottomAppBar` on compact. The intelligence card is not built. |
| Compose | Full-screen fragment: recipient `ChipGroup`, subject field, `WebView` body, format bar above the keyboard through the IME insets |
| Search | An inline 56 dp search bar (not Material `SearchView`) with Local/Online, filter chips, and scope; results in the same list adapter |
| Calendar | Phone: week strip and agenda list with sticky day headers. Tablet: week grid over the shared calendar layout calculator, month grid in the pane, event details zone. `MaterialDatePicker` and `MaterialTimePicker`. |
| Contacts | Letter headers and a Wino fast scroller; filter chips on phones, address books in the pane on tablets; contact card with action chips |
| To Do | Round Wino check rows; smart-view chips on phones, lists pane on tablets; detail as a third zone (tablet) or full-screen fragment (phone); add-task bar above the keyboard |
| Onboarding | The shared Windows and iOS flow: Welcome, provider, credentials (IMAP basic and advanced setup), setup progress, then the inbox. No done page; the notification permission is asked once by the first shell |

Responsiveness: every screen survives rotation and dark-mode recreation (ViewModels outlive the activity); edge to edge on every API level, the wallpaper under the bars and an 8 dp zone margin; text scaling to 200 % grows rows. Status on 15 Oct is in [Accessibility and responsiveness](#accessibility-and-responsiveness); the foldable hinge split is not implemented.

## Material 3 pass and owner overrides

On 14 Oct the shell, mail list, reader, compose, search, and Move were restyled to the Material 3 canvas: 64 dp small top app bar, 48 dp chip row, plain list subheaders, tonal FABs, snackbars, and Material 3 sheets. Calendar, Contacts, and To Do follow the same boards; the Settings, theme gallery, briefing, and notification visuals were still in progress on 15 Oct. The owner overrode the canvas where it conflicts:

- **Wallpaper stays** behind every screen, with content in the Wino zone. The canvas's surfaces without wallpaper (Decisions B5) are discarded.
- **No Sync button** anywhere, including the drawer and the account long-press menu. Pull to refresh runs the shared synchronization.
- **No dynamic colour switch** (Decisions B7): the shared layer has no such setting.
- **Settings** keep the Windows groups, names, and order.
- **Onboarding** mirrors the shared Windows and iOS flow exactly. The boards' permissions and done page, briefing toggle, and sync counts are not built.
- **Daily briefing** is a Wino Account feature and appears only through the shared entitlement path.
- **Design fidelity rule:** the Windows page and the shared layer define the features, content, and structure; the boards set only the Material 3 look. A board item that is complex or impossible from the Windows page stays simple, and items without shared support are omitted.

## Mobile settings rules (1 Dec 2026)

Shared with iOS (the design in `design/` of the settings redesign: README, `tokens.json`, the eleven components and `pages.js`). Desktop settings are unchanged. The Android controls are in `controls/Wino.Mail.Controls.Android/Settings`.

- **Rows.** A row is one title. Its current value is the summary line under the title in `md-body-medium`, never a description, and a row has no chevron. A switch row toggles on a tap of the whole row. Descriptions leave the rows: one footer per group explains it (an info glyph beside 13 sp text).
- **Groups.** A group is a stack of row segments 2 dp apart: 20 dp outer corners on the first and last segment, 4 dp inside. The header is `md-label-large` in `md-primary`.
- **Choosing.** A picker of two to seven short options opens a Material radio dialog (`WinoSettingsChoiceDialog`) with Cancel, and choosing applies at once. Longer lists and options with a second line open a detail page with a radio list (Darken by in Dark mode, Remote content). The theme gallery's filter is one Show menu over All, Dark, Light, Both and Custom. Steppers, times, sliders and text fields open the generic detail page.
- **Dependents.** A switch with one or two dependents shows them under it in the same group while it is on. Three or more dependents make a page: the row shows On or Off as its summary, and the page starts with a main switch bar (`WinoSettingsMainSwitch`, `md-primary-container` when on, `md-surface-variant` when off). The dependents are hidden, not dimmed, while the switch is off.
- **Pages.** A navigation row opens a page with an optional intro (`WinoSettingsIntro`: an illustration banner on `md-primary-container` with 28 dp corners, the title and one sentence). The illustrations (push, shield, moon, badge, empty) are drawn in code in the accent colour (`WinoSettingsIllustration`), so they follow the theme and dark mode.
- **Actions.** An action row is `md-primary` text; destructive actions use `md-error`. Reset and Delete sit in the last group.
- **Bar actions.** A page has at most two actions in the top app bar: the primary one (Add, Save, Create) and, where a page has one, a secondary one, which is Sync on Aliases and shown only for accounts that can sync aliases. Add account is the bar action of Manage Accounts, New template of Email Templates, Create of the theme gallery, and Add rule of Sender rules, which opens a dialog with the address and the policy. Save sits in the bar on pages that edit a draft (signature, alias, automatic replies, filter, template, theme editor, account group, reader actions); the page does not repeat it as a row. Reader actions has no Discard row: Save applies the changes, and Back with unsaved changes asks "Discard changes?" first, where Discard drops them and leaves the page. Automatic replies shows Save only while its form is shown, so an account type without automatic replies has no Save. The title of a root list folds into the app bar once the large title scrolls away.
- **Account groups.** The group page has Name, then the Icon row (its summary is the icon name; the icon grid is on its own page), then Color as a row of 34 dp discs with a ring on the selected color. "In this group" is hidden while it has no accounts, and the "Add at least 2 accounts" caution line stays under it.
- **Summary lines.** A navigation row shows its own summary (the card's `Value`) under the title: On or Off for an app, Sign in or Active for Wino Account and Intelligence, the count of templates' descriptions. Other rows keep the value rules above.
- **Templates.** Each template is a navigation row that opens the editor (Delete lives there). With no templates the empty illustration shows the text "No templates yet". The editor groups Name, Note (placeholder "Optional") and Subject without descriptions, then a Content header over the rich text editor, then Delete in its own group.
- **Smart Labels.** Each mail account is a navigation row whose summary line is On or Off; it opens that account's Smart Labels page. "Open daily briefing" is an action row above them.
- **Sender rules.** The rules are rows with the policy as the summary line; the filters stay in a group above them and are hidden while there are no rules. The empty illustration shows "No sender rules yet" with "Add an address or a domain.".
- **Mail filters.** The editor's If and Then are sections with footers (Then's footer says Move, archive, junk and delete cannot be combined); the condition and action rows are inset inside them. Filter name, Runs on and the folder rows share one group. Runs on is a row whose summary is the chosen option; it opens a page with the two options, each with its explanation.
- **Theme editor.** Wallpaper is one group with no description. The name and palette group has "A theme has a light and a dark palette." as its footer, and Delete reads "Delete theme". Colors holds Start from, Use system accent, Accent, then the Base colors, Surfaces and Calendar hours pages (each opens its colour rows; the summary says Default or the number changed).
- **Account page.** The account page is a hub, not tabs: identity, then Apps (Mail, Calendar, Contacts, To Do; each row shows On or Off and opens its own page with a main switch), then Alerts, Server and removal. Option lists with a second line open a radio page.
- **Root list.** Title-only rows with single-colour glyphs in `md-on-surface-variant`; the fact (account count, version) is the summary line.
- **Direction.** Settings text is start-aligned explicitly (`TextAlignment.ViewStart`) and the intro and coverage margins use start and end, so an Arabic (right-to-left) layout mirrors. Checked on the phone emulator on the reader actions page: the titles, headers and switches are on the reading side.
- **Tokens.** The `md-*` colours and type roles are in `values/wino_settings_colors.xml` (light) and `values-night`. `md-primary` is the default; the application theme accent replaces it.
- **Not settings lists.** The Wino Account and Wino Intelligence promotional panels, the theme gallery, the signature, folder and template editors and the calendar and contact editors keep their bespoke content, and their rows adopt these rules.

Mail list date headers are plain labels with no background.

## Modes

| Mode | Built | Omitted or simplified |
| --- | --- | --- |
| Mail | List with load-more, Focused/Other, filter chip, swipes (Archive leading, Delete trailing), `ActionMode` multi-select, pull to refresh; reader; search; Move sheet (dialog on wider windows); compose with recipients and suggestions, attachments (SAF and photo picker), format bar, templates from More (a bottom sheet of template names and descriptions, shown only when templates exist), autosave drafts that survive process death | Intelligence card, search filter editor, recent searches, Move "New folder", drawer last-sync line. Compose: rewrite, find, template management from the sheet, S/MIME, emoji, colours and fonts, tables, image properties |
| Calendar | Compact (date picker option B, 15 Oct 2026): the toolbar title (range text with a dropdown arrow) opens a bottom sheet with Day · Week · Month · Year, the agenda toggle (hidden in Year), the calendars filter (opens the drawer), Today and the mini month with the visible range; Day view has a week strip under the toolbar; Week and Month use the shared surface with no header; month cells under 90 dp show an event count; an empty month day opens Day view. Details full screen, editor as a full-screen dialog. Medium and expanded: Day, Week, Work week, and Month surface over the shared layout calculator, details pane, calendar pane (mini month, calendars). Year (5 Dec 2026, issue #1241; the iPhone and iPad year view): the twelve months of one year as cards fitted to the content zone without scrolling (3 x 4 on a portrait phone, 4 x 3 when wide), no events, today filled with the accent; a date opens Day, a month name opens Month, a horizontal swipe (and on medium and expanded widths the header arrows) changes the year; Year is kept when the app restarts | Quick-event popover (an empty slot opens the composer), drag move and resize, long-press menu, calendar search, custom recurrence editor, attendee suggestions; notes are plain text; editing an event changes only Show as and Reminder, as in the shared layer |
| Contacts | List with letter headers and a fast scroller, All and Favorites chips, card, editor (full-screen dialog) with the Windows section switcher as chips | Category filters stay in the drawer; swipes, multi-select, Call, CardDAV "New address book"; the board's "Saved to" footer |
| To Do | Smart views and lists (chips on compact, pinned pane on expanded), add-task bar above the keyboard, round check rows, steps, due-date presets, detail full screen or in the pane | Remind me, Repeat, category, linked mail, Add file, Print, Email list, Flagged mail chip, bulk multi-select, swipes; suggestions are a choice sheet |
| Settings | All 34 iOS routes on their shared ViewModels; one page at a time on compact, list beside the page from 600 dp; form dialogs (alias, category, system folders, signature, account order, Wino Account sign-in and registration, sync secret); theme service with predefined, gradient, and custom themes and accent | Companion, keyboard shortcuts, backup and restore, S/MIME, and purchases are hidden through capabilities (`Tray`, `KeyboardShortcuts`, `FileBackup`, `Purchases`); theme editor surface previews |
| Wino Account external sign-in (16 Oct 2026) | In the sign-in dialog, under an "or" rule: Sign in with Google first, a 48 dp outlined `MaterialButton` with the colourful WinoIcons Google mark, then Sign in with Apple, a 48 dp black `MaterialButton` with white text and the WinoIcons Apple glyph (Apple's web/Android button drawing; a hairline outline in the dark theme). Android and Windows put Google first; iOS and macOS put Apple first. Apple has no Android SDK, so it runs the API browser flow as a partial-height Custom Tab on Android 13 and later (R2), full screen below, and returns through `WinoAccountAuthRedirectActivity` (`wino://auth-complete`) to the still-open dialog. Google is Credential Manager's Sign in with Google picker (`serverClientId` = the API's web client) | — |

## Background model

| Part | Decision |
| --- | --- |
| Foreground | The shared runtime (`ApplicationLifecycleCoordinator.StartAsync`) starts when the first activity starts and runs as on desktop: IMAP IDLE, sync loops, reminders. With no started activity for 10 minutes it flushes queued changes, stops, and the process ends, because the shared runtime cannot restart after a stop (`AndroidForegroundLifecycle`). |
| v1 acceptance | Initial and delta synchronization succeed through pull to refresh while the app is visible (owner decision of 14 Oct, round 3: no Sync button). |
| Pending changes | Each queued change and each move to the background enqueue the unique, expedited WorkManager work `wino-flush-queued-changes` (network constraint); `PendingChangesWorker` runs `IApplicationRuntime.FlushQueuedRequestsAsync`. The queues are in memory, so the flush helps only while the process lives. No periodic background sync worker. |
| Push relay | FCM token provider, device info, identity store, and payload handler compile and register, but are not tested or relied on. Firebase starts only in builds with `src/Wino.Mail.Android/google-services.json`; without it there is no token and `RemoteNotifications` is off. |
| Reminders | The in-process poller while the runtime runs; otherwise an `AlarmManager` wake-up for the next reminder, inexact unless `SCHEDULE_EXACT_ALARM` is granted, set again after a reboot or update. |
| Notifications | One channel per account (group "Mail accounts"), plus calendar, account alerts, and a silent background channel; mail grouped per account; the two configured shared mail actions through a `BroadcastReceiver`; taps through `INotificationResponseService`; `NotificationContentRules` for content. `POST_NOTIFICATIONS` (Android 13 and later) is asked once when the shell first appears. |

The Decisions board (A11) assumes push-triggered background sync; the owner's 14 Oct decision makes the relay compile-only for v1, as above.

## Accessibility and responsiveness

Status after the 15 Oct pass:

- **Font scale 200 %:** rows, info bars, compose captions, the reader date, and onboarding buttons grow instead of clipping; reader and editor WebViews follow the system font scale.
- **Labels:** clickable WinoIcons glyphs are buttons with descriptions, never the private-use glyph; folder disclosure and thread chevrons announce their state; bar titles are headings. Checked through the accessibility tree (`uiautomator dump`), not with TalkBack running.
- **IME:** compose on short windows moves the bar and header aside while the body has focus; bottom navigation hides while the keyboard is open in search; IMAP setup keeps the focused field and actions visible.
- **Rotation and recreation** keep the scroll position, open reader, compose draft, search query, and Settings page.
- **Not implemented:** the foldable hinge split (needs `androidx.window`).

## Deferred

Magika, S/MIME, device contacts integration, widgets, the IMAP provider catalog ("More providers"), the recurrence editor, Play Billing, and distribution scripts. Printing and PDF export stay in scope.

## Open for the owner's review

| # | Item | Recommendation |
| --- | --- | --- |
| R1 | Gmail through the system account chooser (drawn) or the Custom Tab only | Chooser when Play services exists, Custom Tab fallback |
| R2 | Outlook and Yahoo sign-in as a partial-height Custom Tab (Android 13 and later) over Wino, full-screen on older APIs | As drawn |
| R3 | Welcome copy adapts the Windows string to name the Windows PC and Mac | Confirm the wording |
| R4 | Notification permission asked at the end of setup, not at first launch | Superseded: onboarding mirrors the shared flow, so the first shell asks once |
| R5 | Decisions board items marked "Confirm" (A3, A4, A6, A8, A12) | Taken as drawn in the plan |
| R6 | Foreground runtime grace period (10 minutes, then the process ends) | Confirmed by the owner (14 Oct); implemented in T11 |

The first canvas's extra boards (T0) were not published there; the Material 3 canvas publishes all 24 boards and is the current reference.

## Project map

| Project | Target | Role |
| --- | --- | --- |
| `src/Wino.Mail.Android` | `net11.0-android` (Exe) | Head: `MainApplication`, `MainActivity`, `AndroidComposition`, navigation over the shared `NavigationCoordinator`, window size class service, fragments and XML layouts, manifest, assets linked from WinUI |
| `src/Wino.Platform.Android` | `net11.0-android` | Paths, Keystore key provider, secure item store, dispatcher, launcher, clipboard, reader runtime, presence, authentication hosts |
| `controls/Wino.Presentation.Android` | `net11.0-android` | Android twin of `Wino.Presentation.UIKit`: units, insets, WinoIcons, colours, theme surfaces, zones, backdrops, bindings |
| `controls/Wino.Mail.Controls.Android` | `net11.0-android` | Android twin of `Wino.Mail.Controls.UIKit`: mail rows and list adapter, swipes, shell rows, settings cards, avatars, pills, chips, info bar, calendar surfaces, contact and task rows |

`Wino.Platform.Android` never references presentation projects. Control logic both Apple and Android need goes to `controls/Wino.Mail.Controls.Core` or `Wino.Presentation.Core`.

## Mail list density (2 Dec 2026)

Settings > Message List > Density is a Material segmented control under the preview, with the same options as iOS. Its segments take the width of their labels (4 dp side padding) so "Compact Mode", "Medium Mode" and "Spacious Mode" read in full on a phone; the control is not stretched to the card. Rows (`WinoMailRowSizes`, `wino_mail_row.xml`):

| Density | Avatar | Sender | Subject | Preview | Minimum height |
| --- | --- | --- | --- | --- | --- |
| Compact | 32 dp | 14 sp | 14 sp | none | 60 dp |
| Medium | 40 dp | 16 sp | 14 sp | 14 sp, one line | 76 dp |
| Spacious | 48 dp | 16 sp | 14 sp | 14 sp, two lines | 96 dp |

The density applies on phones and on tablets. A phone that never chose one starts at Medium; the start-up writes that value once (`MainApplication`). The density is not previewed on the Android settings page; the preview row keeps its fixed look.

## Verification

A compiled view does not establish parity. For each canvas board, manual acceptance on the phone and tablet emulators compares layout, row content, command order, and selected states against Windows, then checks light and dark, portrait and landscape, font scale, and TalkBack. See [Android development](harness/development-android.md#verification).

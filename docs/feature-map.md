# Wino Mail feature map

This matrix shows which user-visible features exist on each platform. Each feature links to its section in the
[feature guide](feature-guide.md), which says where it is, its labels, what it needs and its code.
`partial` means the feature exists in a reduced form; the guide says what is missing.

Values: `yes`, `partial`, `no`, and `?` when the guide does not confirm it (see [Unconfirmed](#unconfirmed)).

## Getting started

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Install](feature-guide.md#install) | Get Wino Mail from the store or a download. | yes | yes | ? | ? | no | yes |
| [Welcome screen](feature-guide.md#welcome-screen) | First screen: add an account or restore a setup. | yes | yes | yes | yes | yes | yes |
| [Add an account](feature-guide.md#add-an-account) | Type your address; Wino finds the provider and signs in. | yes | yes | yes | yes | yes | yes |
| [Supported providers](feature-guide.md#supported-providers) | Outlook, Gmail, IMAP, POP3, Exchange, local and known IMAP providers. | yes | yes | partial | partial | yes | yes |
| [Import from other mail apps](feature-guide.md#import-from-other-mail-apps) | Set up accounts found in another mail app. | yes | partial | no | no | no | yes |
| [Import mail from an Outlook data file](feature-guide.md#import-mail-from-an-outlook-data-file) | Copy the mail and folders of a .pst or .ost file to an account. | yes | yes | no | no | no | yes |
| [Restore a backup](feature-guide.md#restore-a-backup) | Restore accounts and settings from a file or Wino Account. | yes | yes | partial | partial | partial | yes |

## Wino Account

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Wino Account](feature-guide.md#wino-account-1) | Optional free account for add-ons, moving devices and Intelligence. | yes | yes | yes | yes | yes | yes |
| [Sign in and create an account](feature-guide.md#sign-in-and-create-an-account) | Email and password, or Microsoft, Google or Apple sign-in. | yes | yes | yes | yes | yes | yes |
| [Manage your Wino Account](feature-guide.md#manage-your-wino-account) | Photo, display name, password, sign out, delete, add-ons. | yes | yes | yes | yes | yes | yes |
| [Free vs paid](feature-guide.md#free-vs-paid) | Wino Plus, Wino Pro (or the upgrade for Plus owners) and Wino Intelligence on the Wino Account page; redeem a store purchase. | yes | yes | yes | yes | partial | yes |
| [Move to a new device](feature-guide.md#move-to-a-new-device) | Back up your whole setup to your Wino Account and restore it. | yes | yes | partial | partial | partial | yes |

## Accounts

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Manage Accounts](feature-guide.md#manage-accounts) | List of accounts and groups with add, reorder and group. | yes | yes | yes | yes | yes | yes |
| [Account name, picture and color](feature-guide.md#account-name-picture-and-color) | Rename an account, set its picture and color. | yes | yes | yes | yes | yes | yes |
| [Apps used by an account](feature-guide.md#apps-used-by-an-account) | Turn Mail, Calendar, People and To Do on per account. | yes | yes | yes | yes | yes | yes |
| [Sign-in and servers](feature-guide.md#sign-in-and-servers) | Connection state, sign in again, edit server settings. | yes | yes | yes | yes | ? | yes |
| [Fix sign-in](feature-guide.md#fix-sign-in) | Prompt to sign in again when an account needs it. | yes | yes | yes | yes | yes | yes |
| [Remove an account](feature-guide.md#remove-an-account) | Remove an account and its data from this device. | yes | yes | yes | yes | yes | yes |
| [Account groups](feature-guide.md#account-groups) | Group accounts, optionally with one combined inbox. | yes | yes | yes | yes | yes | yes |
| [Reorder accounts](feature-guide.md#reorder-accounts) | Change the order of accounts in the navigation pane. | yes | yes | yes | yes | yes | yes |
| [Protocol diagnostics (per account)](feature-guide.md#protocol-diagnostics-per-account) | Record and export an account's server traffic for support. | yes | yes | yes | yes | yes | yes |

## Mail

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Mail synchronization](feature-guide.md#mail-synchronization) | Scheduled and manual sync; widen the download period. | yes | yes | partial | partial | partial | yes |
| [Folders](feature-guide.md#folders) | Folder menu: pin, rename, delete, create, empty, mark read. | yes | yes | yes | yes | ? | yes |
| [Move folders by drag](feature-guide.md#move-folders-by-drag) | Drag a folder onto another folder, or onto its account, to move it with its mail and subfolders. | yes | yes | no | no | no | yes |
| [Pinned folders](feature-guide.md#pinned-folders) | Pin folders to the top of the account. | yes | yes | yes | yes | yes | yes |
| [Customize folder list and system folders](feature-guide.md#customize-folder-list-and-system-folders) | Rename, hide, reorder and color folders; map system folders. | yes | yes | yes | yes | yes | yes |
| [Folders to synchronize](feature-guide.md#folders-to-synchronize) | Sync only system folders or all folders, new folders included. | yes | yes | yes | yes | yes | yes |
| [Virtual folders](feature-guide.md#virtual-folders) | Folders that show mail from several folders and accounts, picked by conditions. | yes | yes | yes | yes | yes | yes |
| [Message list](feature-guide.md#message-list) | Conversation list with multi-select, filters, drag and undo. | yes | partial | partial | partial | partial | partial |
| [Flagged first sorting](feature-guide.md#message-list) | Sort the message list with flagged mail in a group on top. | yes | yes | yes | yes | yes | yes |
| [Message list settings](feature-guide.md#message-list-settings) | Density, avatars, preview, grouping, threading and quick actions. | yes | yes | yes | yes | yes | yes |
| [Brand logos (BIMI)](feature-guide.md#brand-logos-bimi) | Verified senders show their brand logo instead of Gravatar or favicon. | yes | yes | yes | yes | yes | yes |
| [Mail actions (context menu)](feature-guide.md#mail-actions-context-menu) | Reply, archive, move, flag, snooze, junk, category and more. | yes | yes | yes | yes | ? | partial |
| [Swipe and hover actions](feature-guide.md#swipe-and-hover-actions) | Run a chosen action by swiping or hovering a message. | yes | yes | partial | partial | partial | yes |
| [Snooze](feature-guide.md#snooze) | Hide a conversation until a chosen time. | yes | yes | yes | yes | yes | yes |
| [Follow-up reminder](feature-guide.md#follow-up-reminder) | Bring back a sent message if nobody replies. | yes | yes | yes | yes | yes | yes |
| [Ignore conversation](feature-guide.md#ignore-conversation) | Archive a conversation and keep later replies out. | yes | yes | yes | yes | yes | yes |
| [Mailing lists](feature-guide.md#mailing-lists) | Scan the mail on the device for senders with an unsubscribe link, with bulk unsubscribe. | yes | yes | no | no | no | yes |
| [Block sender](feature-guide.md#block-sender) | Move a sender's new mail to Junk. | yes | yes | yes | yes | yes | yes |
| [Focused Inbox](feature-guide.md#focused-inbox) | Split the Outlook Inbox into Focused and Other. | yes | yes | yes | yes | yes | yes |
| [Search](feature-guide.md#search) | Local and online mail search with scope and filters. | yes | yes | yes | yes | yes | yes |
| [Full-content search](feature-guide.md#full-content-search) | Automatic, with no setting: downloads synchronized mail in the background and searches its full content on the device, with people matched across their addresses and `from:`, `to:`, `cc:`, `bcc:`, `has:attachment` and `filename:` operators. | yes | yes | no | no | no | yes |
| [Smart Search](feature-guide.md#smart-search) | Ask a question about your mail in the search box and get an answer with the mails it comes from. Needs Wino Intelligence. | yes | yes | no | no | no | yes |
| [Reading pane and reader](feature-guide.md#reading-pane-and-reader) | Shows the open message, attachments and unsubscribe. | yes | yes | partial | ? | partial | yes |
| [Copy attachment](feature-guide.md#reading-pane-and-reader) | Copy a received attachment as a file and paste it into a folder or another app. | yes | yes | yes | yes | yes | yes |
| [Attachment save folder](feature-guide.md#rendering-settings) | Save attachments straight into a chosen folder instead of asking each time. | yes | yes | no | no | no | yes |
| [Person hub](feature-guide.md#person-hub) | Everything with one person: overview, messages and files. | yes | yes | yes | yes | yes | yes |
| [Reader actions](feature-guide.md#reader-actions) | Choose and reorder the buttons above an open message. | yes | yes | yes | yes | yes | yes |
| [Find in message](feature-guide.md#find-in-message) | Find text in the open message. | yes | yes | yes | yes | yes | yes |
| [Read aloud](feature-guide.md#read-aloud) | Speak the open message with the system voice. | yes | yes | yes | yes | yes | yes |
| [Print and save a message](feature-guide.md#print-and-save-a-message) | Print, save as PDF or .eml, view source. | yes | yes | yes | yes | partial | yes |
| [Open .eml files and mail links](feature-guide.md#open-eml-files-and-mail-links) | Open saved .eml files and mailto links. | yes | yes | ? | ? | ? | ? |
| [Remote content and sender rules](feature-guide.md#remote-content-and-sender-rules) | Block remote content and trackers; per-sender rules. | yes | yes | yes | yes | yes | yes |
| [Read receipts](feature-guide.md#read-receipts) | Answer read receipt requests and choose a default. | yes | yes | yes | yes | yes | yes |
| [Smart content in messages](feature-guide.md#smart-content-in-messages) | Booking cards, copy code, dates and clickable links. | partial | yes | partial | partial | partial | partial |
| [Rendering settings](feature-guide.md#rendering-settings) | Fonts, message dark mode, earlier messages (with three styles on Windows, macOS and Linux) and writing options. | yes | yes | yes | yes | yes | yes |
| [Spell check in several languages](feature-guide.md#rendering-settings) | Check spelling in more than one language at once. | yes | yes | no | no | no | yes |
| [Mail preferences](feature-guide.md#mail-preferences) | Startup item (an account or a virtual folder), sync interval, undo, mark as read, delete protection. | yes | yes | yes | yes | yes | yes |
| [Compose](feature-guide.md#compose) | Write, reply and forward with formatting and attachments. | yes | yes | partial | partial | partial | yes |
| [Text direction](feature-guide.md#text-direction) | Left-to-right or right-to-left paragraphs in the composer; Ctrl+Left Shift and Ctrl+Right Shift on Windows and Linux. | yes | yes | yes | yes | yes | yes |
| [Drag recipients between fields](feature-guide.md#drag-recipients-between-fields) | Drag a recipient between To, Cc and Bcc to move it, with a modifier to copy; reorder in a field. | yes | yes | no | no | no | yes |
| [Draft upload retry](feature-guide.md#draft-upload-retry) | Retry a draft that could not reach the server. | yes | yes | yes | yes | yes | yes |
| [Send later](feature-guide.md#send-later) | Schedule a message to send at a chosen time. | yes | yes | yes | yes | yes | yes |
| [Check before sending](feature-guide.md#check-before-sending) | Warn about missing picture text, hard colors, large messages. | yes | yes | yes | yes | yes | yes |
| [Reply-all check](feature-guide.md#reply-all-check) | Warn before a reply to all goes to more than 10 recipients. | yes | yes | yes | yes | yes | yes |
| [Reply style](feature-guide.md#reply-style) | Header block or quoted text in replies. | yes | yes | yes | yes | yes | yes |
| [Signatures](feature-guide.md#signatures) | Per-account signatures for new messages and replies. | yes | yes | yes | yes | yes | yes |
| [Email templates](feature-guide.md#email-templates) | Save reusable messages with recipients, a signature and placeholders, and insert them in the composer. | yes | yes | yes | yes | yes | yes |
| [Aliases](feature-guide.md#aliases) | Send from other addresses of the same mailbox. | yes | yes | yes | yes | yes | yes |
| [Send from a typed address](feature-guide.md#send-from-a-typed-address) | Type any address in the composer's "From" box without adding it as an alias. | yes | yes | yes | yes | yes | yes |
| [Shared mailboxes](feature-guide.md#shared-mailboxes) | Read and send from mailboxes shared with you (Outlook). | yes | yes | yes | yes | yes | yes |
| [Append sent messages to Sent folder](feature-guide.md#append-sent-messages-to-sent-folder) | Save sent copies for servers that do not. | yes | yes | yes | yes | yes | yes |
| [Automatic replies](feature-guide.md#automatic-replies) | Send automatic replies while you are away. | yes | yes | yes | yes | ? | ? |
| [Mail filters (rules)](feature-guide.md#mail-filters-rules) | Rules that act on incoming mail. | yes | yes | yes | yes | yes | yes |
| [Categories](feature-guide.md#categories) | Colored categories on messages, managed per account. | yes | yes | yes | yes | ? | yes |
| [S/MIME signing and encryption](feature-guide.md#smime-signing-and-encryption) | Sign and encrypt messages with certificates. | yes | yes | no | no | no | yes |
| [OpenPGP signing and encryption](feature-guide.md#openpgp-signing-and-encryption) | Read, sign and encrypt messages with OpenPGP (PGP) keys. | yes | yes | no | no | no | yes |
| [Meeting invitations in mail](feature-guide.md#meeting-invitations-in-mail) | Answer invitations from the message. | yes | yes | yes | yes | yes | partial |
| [Create a task or event from a message](feature-guide.md#create-a-task-or-event-from-a-message) | Turn a message into a linked task or event. | yes | yes | yes | yes | yes | yes |
| [Storage](feature-guide.md#storage) | Delete downloaded message content. | yes | yes | yes | yes | yes | yes |
| [Download and search status](feature-guide.md#storage) | Download and search index state per account, and rebuild the index. | yes | yes | no | no | no | yes |
| [Unread badges](feature-guide.md#unread-badges) | Choose what counts toward the app icon badge. | yes | yes | partial | partial | partial | partial |
| [Agenda in the title bar](feature-guide.md#agenda-in-the-title-bar) | Next 7 days of events from a title bar button. | yes | yes | no | no | no | yes |
| [Jump List (Windows)](feature-guide.md#jump-list-windows) | Folders and actions in the taskbar Jump List. | yes | no | no | no | no | no |

## Calendar

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Calendar views](feature-guide.md#calendar-views) | Day, week, work week, month and year views. | yes | yes | partial | yes | partial | yes |
| [Event dots in the mini month](feature-guide.md#calendar-views) | A dot under each day that has an event or a due task. | yes | yes | yes | yes | yes | yes |
| [Create and edit events](feature-guide.md#create-and-edit-events) | Quick event popup and full event editor. | yes | yes | partial | partial | partial | yes |
| [Event details and responses](feature-guide.md#event-details-and-responses) | Event details with join, respond, reminder, print, delete. | yes | yes | partial | ? | partial | yes |
| [Fill a new event from a past one](feature-guide.md#fill-a-new-event-from-a-past-one) | Typing an event title suggests past events; picking one fills the details you have not set. Location suggests past locations. | yes | no | yes | yes | yes | no |
| [Scheduling assistant](feature-guide.md#scheduling-assistant) | Free times for you, the attendees and calendars shared with you, in the event editor. | yes | yes | yes | yes | yes | yes |
| [Print the calendar](feature-guide.md#print-the-calendar) | Print or save the calendar as a list or month grid. | yes | yes | yes | yes | yes | yes |
| [Calendar settings](feature-guide.md#calendar-settings) | Calendar preferences, rendering and per-calendar settings. | yes | yes | yes | yes | yes | yes |
| [Additional calendars](feature-guide.md#additional-calendars) | Import a calendar file or add public holidays to an account; the calendars exist only in Wino. | yes | yes | yes | yes | yes | yes |
| [Calendar sources](feature-guide.md#calendar-sources) | Outlook, Google, Exchange, CalDAV, local and webcal calendars. | yes | yes | ? | ? | ? | ? |

## Contacts (People)

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Contacts](feature-guide.md#contacts) | Contact list with address books, lists, categories and favorites. | yes | yes | yes | yes | yes | yes |
| [Edit a contact](feature-guide.md#edit-a-contact) | Full contact editor. | yes | yes | yes | yes | yes | yes |
| [People settings](feature-guide.md#people-settings) | Save location, name display, sort order, suggestions. | yes | yes | yes | yes | yes | yes |
| [vCard files](feature-guide.md#vcard-files) | Open .vcf contact files. | no | yes | ? | ? | ? | yes |
| [Share contacts as vCard](feature-guide.md#share-contacts-as-vcard) | Export, copy or send contacts as a .vcf file. | yes | yes | yes | yes | yes | yes |

## To Do

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Tasks and lists](feature-guide.md#tasks-and-lists) | Smart views, your lists, add, filter and sort tasks. | yes | yes | yes | yes | yes | yes |
| [Task details](feature-guide.md#task-details) | Steps, My Day, due date, reminder, repeat and notes. | yes | yes | yes | yes | ? | yes |
| [Flagged mail view](feature-guide.md#flagged-mail-view) | Flagged messages shown as tasks. | yes | yes | no | no | no | yes |
| [List options](feature-guide.md#list-options) | Rename, copy, import, export, print, email and delete lists. | yes | yes | ? | ? | ? | yes |
| [To Do settings](feature-guide.md#to-do-settings) | Default list, start view, completed tasks, sounds. | yes | yes | yes | yes | yes | yes |

## App modes

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Switching apps](feature-guide.md#switching-apps) | Move between Mail, Calendar, People and To Do. | yes | yes | yes | yes | yes | yes |
| [Show or hide app modes](feature-guide.md#show-or-hide-app-modes) | Choose which modes the app switcher shows. | yes | yes | ? | ? | ? | yes |
| [Modes in their own windows](feature-guide.md#modes-in-their-own-windows) | Open Mail, Calendar, People or To Do in a window of its own, one window per mode. | yes | no | no | no | no | no |
| [Separate taskbar entries per mode (Windows)](feature-guide.md#separate-taskbar-entries-per-mode-windows) | A taskbar icon for each mode. | yes | no | no | no | no | no |
| [Software rendering (Windows)](feature-guide.md#software-rendering-windows) | Draw emails without the graphics card when its driver fails. | yes | no | no | no | no | no |

## Wino Intelligence

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Wino Intelligence overview](feature-guide.md#wino-intelligence-overview) | Optional AI subscription with one monthly allowance for every feature, shown as a percentage. | yes | yes | yes | yes | partial | yes |
| [AI provider access (consent)](feature-guide.md#ai-provider-access-consent) | Permission needed before any AI processing. | yes | yes | yes | yes | yes | yes |
| [Smart Labels](feature-guide.md#smart-labels) | AI labels and priority on incoming mail. | yes | yes | yes | yes | yes | yes |
| [Daily briefing](feature-guide.md#daily-briefing) | Daily summary of the messages that matter. | yes | yes | yes | yes | yes | yes |
| [Summaries and translations](feature-guide.md#summaries-and-translations) | Summarize or translate the open message. | yes | yes | yes | yes | yes | yes |
| [Rewrite](feature-guide.md#rewrite) | Rewrite a draft for tone and clarity. | yes | yes | yes | yes | ? | yes |
| [Wino Assistant](feature-guide.md#wino-assistant) | Type or speak requests that Wino carries out, and questions that Smart Search answers. | yes | yes | no | no | no | partial |
| [What Wino remembers](feature-guide.md#what-wino-remembers) | Review, forget and back up what Smart Search and Wino Assistant remember about people, accounts and folders. | yes | yes | no | no | no | yes |
| [MCP Server](feature-guide.md#mcp-server) | Let AI apps on this computer, such as Claude, read and change mail, calendar and tasks. | yes | yes | no | no | no | yes |

## Local AI

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [On-Device AI settings](feature-guide.md#on-device-ai-settings) | The switches for the AI that runs on the device, on the AI Features page: Wino's own models and the system's model. | yes | yes | yes | yes | no | partial |
| [Short summary](feature-guide.md#short-summary) | Free: one line about an opened mail, made by Apple Intelligence or by the Windows AI model on a Copilot+ PC. | yes | yes | yes | yes | no | no |
| [Wino AI features](feature-guide.md#wino-ai-features) | Pro: one switch for Wino's own small models, built into the app, that run on the device and read all seven languages. | yes | yes | yes | yes | no | yes |
| [Smart labels on this device](feature-guide.md#smart-labels-on-this-device) | Pro: the local model reads every downloaded mail once and shows smart label chips in the mail list, without Wino Intelligence: categories, the action to take ("Sign", "Reply"), a one-time code to copy and potential junk. | yes | yes | ? | ? | no | yes |
| [Dates found in messages](feature-guide.md#dates-found-in-messages) | Dates the local model finds in a message are underlined, with Add to calendar, Create task and Copy. | yes | yes | no | no | no | yes |
| [Checks when you send](feature-guide.md#checks-when-you-send) | Marked dates in your own text and a missing attachment. | yes | yes | no | no | no | yes |
| [Suggestion chips](feature-guide.md#suggestion-chips) | A strip of chips for what the local model found in a message and a draft: add a meeting to the calendar, make a task for a deadline, copy a code. | yes | yes | no | no | no | yes |
| [Suggestion pills](feature-guide.md#suggestion-pills) | Pills above To Do quick add and the quick event name show what the local model read; a clicked pill fills that detail. | yes | yes | no | no | no | yes |

## Notifications

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Mail, calendar and To Do notifications](feature-guide.md#mail-calendar-and-to-do-notifications) | Alerts for new mail, events and task reminders. | yes | yes | yes | yes | yes | yes |
| [Custom notification sounds](feature-guide.md#custom-notification-sounds) | Your own sound for new mail from a sender or with a word in the subject. | yes | partial | no | no | no | partial |
| [Snooze notifications and quiet hours](feature-guide.md#snooze-notifications-and-quiet-hours) | Pause notifications or set a daily quiet window. | yes | yes | partial | partial | partial | partial |
| [Hide notification content](feature-guide.md#hide-notification-content) | Show only a message count for an account. | yes | yes | yes | yes | yes | yes |
| [Live notifications (push relay)](feature-guide.md#live-notifications-push-relay) | Instant updates when mail reaches your server. | yes | partial | yes | yes | ? | no |

## Desktop integration

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Companion (system tray / menu bar)](feature-guide.md#companion-system-tray--menu-bar) | Small at-a-glance window from the tray or menu bar. | yes | yes | no | no | no | no |
| [Widgets and Live Tiles (Windows)](feature-guide.md#widgets-and-live-tiles-windows) | Windows widgets and Start menu Live Tiles. | yes | no | no | no | no | no |
| [Startup and close behavior](feature-guide.md#startup-and-close-behavior) | Launch at sign-in, close behavior, display language. | yes | partial | partial | partial | partial | partial |
| [Dock, Services and quick actions](feature-guide.md#dock-services-and-quick-actions) | Dock menu, Services and home-screen quick actions. | ? | yes | yes | yes | ? | ? |
| [Updates and What's New](feature-guide.md#updates-and-whats-new) | Version highlights and in-app updates. | yes | yes | partial | partial | partial | yes |

## Personalization

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Themes and appearance](feature-guide.md#themes-and-appearance) | Theme, accent color, custom themes, icons and backdrop. | yes | partial | partial | partial | partial | partial |
| [Settings search](feature-guide.md#settings-search) | Search all settings pages. | yes | yes | ? | ? | yes | yes |

## Privacy & security

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [App lock](feature-guide.md#app-lock) | Unlock Wino with Windows Hello or a PIN. | yes | no | no | no | no | partial |
| [Attachment safety (Windows)](feature-guide.md#attachment-safety-windows) | Scan attachments and warn about runnable files. | yes | no | no | no | no | no |
| [Attachment content check](feature-guide.md#attachment-content-check) | Pro: warn when an attachment's content does not match its file type. | yes | partial | partial | partial | no | no |
| [Privacy & security page](feature-guide.md#privacy--security-page) | Privacy and security settings in one page. | yes | yes | yes | yes | yes | yes |
| [Credential storage](feature-guide.md#credential-storage) | Passwords and tokens kept in the system's secure storage. | yes | yes | yes | yes | ? | yes |

## Keyboard shortcuts

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Keyboard shortcuts](feature-guide.md#keyboard-shortcuts-1) | Configurable shortcuts per mode. | yes | yes | no | yes | no | yes |
| [Command palette](feature-guide.md#command-palette) | Open folders, settings, modes and quick actions from one search box. | yes | yes | no | no | no | yes |
| [Accessibility](feature-guide.md#accessibility) | Interface scale, screen reader focus, pane keys and spoken results, each on its own. | yes | yes | no | no | no | yes |

## Troubleshooting

| Feature | What it is | Windows | macOS | iPhone | iPad | Android | Linux |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [Logs and diagnostics](feature-guide.md#logs-and-diagnostics) | Turn on logs and send them to support. | yes | yes | yes | yes | yes | yes |
| [Per-account protocol logs](feature-guide.md#per-account-protocol-logs) | Points to protocol diagnostics under Accounts. | yes | yes | yes | yes | yes | yes |
| [Sign-in problems and app passwords](feature-guide.md#sign-in-problems-and-app-passwords) | App passwords, provider setup hints and certificate prompts. | yes | yes | yes | yes | yes | yes |
| [Sync problems](feature-guide.md#sync-problems) | Disabled folders, disconnected live updates, online search. | yes | yes | yes | yes | yes | yes |
## Unconfirmed

The guide does not confirm these cells, or marks them unverified:

- Install: iPhone and iPad (App Store release status).
- Sign-in and servers: Android (where it sits in Account details is inferred).
- Folders: Android (which long-press items show).
- Mail actions (context menu): Android (assigning a category from the list).
- Reading pane and reader: iPad (pop out into a window).
- Open .eml files and mail links: Linux (associations other than .eml), iPhone and iPad (mailto links), Android.
- Automatic replies: Android and Linux (turning them off from the message list).
- Categories: Android (assigning a category from the list).
- Event details and responses: iPad (opening in a separate window).
- Calendar sources: iPhone, iPad, Android and Linux (webcal links and .ics files).
- vCard files: iPhone, iPad and Android (not stated).
- Task details: Android (repeat and reminder).
- List options: iPhone and iPad (import and export), Android.
- Show or hide app modes: iPhone, iPad and Android.
- Rewrite: Android.
- Live notifications (push relay): Android (push is built but not relied on).
- Dock, Services and quick actions: Windows, Android and Linux (the guide names only macOS, iPhone and iPad).
- Settings search: iPhone and iPad.
- Credential storage: Android.

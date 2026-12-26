# Mail intelligence

Intelligence results are **device-local derived data**. The server analyzes mail the app sends
it and hands back artifacts; it stores no mail content and keeps no index. A second device
reprocesses its own mail rather than inheriting results from this one.

## The two phases

Every selected message goes through **Classification**, which returns smart labels, a priority
and a single decision about whether the message belongs in the daily briefing. Only the included
messages go on to **Enrichment**, which writes a headline and a one-line summary. Classification
runs on the Jev model and Enrichment on Luna; the model names appear only where a model is
configured, never in phase, stage or type names.

Jev cannot generate text, cannot order dates and cannot do arithmetic. Nothing in the app may
ask it for a due date, a count or a multi-step conclusion — that is why the briefing shows
labels, priority, headline and summary and nothing else. If a feature needs more than that,
it needs application code, not a better question.

## Runs and streamed batches

The server stores nothing for intelligence, not even encrypted. `MailIntelligenceCoordinator` sends
work on the streamed route (`POST /api/v3/ai/intelligence/mailboxes/{mailboxId}/messages:stream`,
contracts in `MailIntelligenceStreamContracts`) and keeps a run's state in memory only:

1. Select messages, skip those that already have a **server** artifact at their current hash (rows only the
   on-device model wrote do not count), and resolve their bodies, preferring the local MIME cache.
2. Split the selection into batches of at most `MailIntelligenceStreamLimits.MaxMessagesPerBatch`
   (50) messages and `MaxRequestBytes` (24 MiB of request JSON, base64 envelopes included).
3. Encrypt a batch only once one of the **two app-wide stream slots** is free (the server allows two
   streams per user and answers a third with 429, which the client waits out per `Retry-After`).
   Envelopes are bound to the request route and must be at most five minutes old.
4. Read the NDJSON response as it arrives. Every `result` frame must carry the next sequence number
   and decrypt with the device result key under its frame route; each item is imported in its own
   transaction the moment it arrives, classification first, enrichment later. `done` ends the batch
   and must count the result frames received; `error` ends it early.
5. A failure item with `AI_QUOTA_EXCEEDED` means the batch was only partly paid: the run sends no
   further batches and shows the quota pause.

Cancelling a run closes its requests, which stops the model calls on the server and refunds what was
not delivered. A batch that ends early, drops its connection or is refused leaves the rest of its
messages without artifacts, so the next run selects them again. There is nothing to poll,
acknowledge, resume or expire.

Builds before the streamed route recorded v2 jobs in a `MailIntelligenceJob` table. On upgrade the
coordinator deletes those jobs on the server (best effort, the only remaining v2 job call) and drops
the table with its last row; their messages are selected again and go through the streamed route.

The mailbox id comes from the existing account/mailbox sync (`UserMailboxSyncEntry.Id`). Only a
backup that includes accounts writes that list, so when the mailbox is missing the first submission
adds it: the stored entries go back unchanged and the mailbox is added with its identity only
(address, provider, name, colour, order), without server settings or preferences. If the server
still has no id after that, submission fails with a clear error rather than inventing one.

## Local store

`WinoMailIntelligence.db` is a separate SQLite file from the mail database. Rows are keyed by
**account + remote message id + content hash**.

The hash is the freshness key. An arriving artifact whose hash no longer matches the local
content is **dropped, not imported** — the message changed after it was submitted. Re-importing
the same identity and hash is idempotent and keeps the original arrival time, so a duplicate
result never appears as new.

There are no embeddings and no mail bodies in this database.

The on-device model writes into the same file (`LocalMailAnalysisService`, `MailIntelligenceStore.SaveLocalAnalysisAsync`):

- A message without a row gets a **local-only** `ClassificationArtifact` row (`IsLocalOnly` true, its smart labels,
  priority "normal", never in the briefing). A server row keeps its labels and only takes `LocalScores` (the model's
  probabilities in its label order) and `LocalPackVersion`. Rows written before local analysis read `IsLocalOnly`
  NULL, which is false: they are server rows.
- A server import merges over a local-only row: the server's labels, priority, hints and briefing flag replace the
  local ones, the local columns stay, and `FirstImportedUtc` becomes the import time (a local row never makes a card
  look old or new).
- `LocalInsightArtifact` holds the model's insights (dates, people, places, signals) as Wino.AI analysis JSON, one row
  per message, and only when it found something; the mail list never reads it. `LocalAnalysisState` holds, per
  account, the model pack whose catch-up sweep finished. Mail saved while the AI Features are off or unavailable is
  not queued; the account's value is cleared instead, so the next sweep (when they are available again, or at the next
  start) analyses it.
- Mail Wino Intelligence is going to classify gets **no** local-only row (owner, 12 Dec 2026): the model's labels would
  only be replaced. "Going to" is the coordinator's automatic selection,
  `IMailIntelligenceCoordinator.GetAutomaticallyProcessedAsync`: the add-on can take work (entitlement `Active`, not
  paused for its allowance, consent active), the account has indexing on with New mail = Automatic, and a copy of the
  message sits in a folder it reads: a folder of its setup (see "Account setup" below) for an account that is set up,
  otherwise a folder of its "What gets indexed" selection (`AutomaticIndexingSelection`). The same model call
  still stores the insights: such mail always gets a `LocalInsightArtifact` row, with empty JSON when nothing was found,
  and that row marks it analysed. A server row it already has still takes the local scores. Local-only rows written
  before are left alone; the import replaces them.
- When that coverage ends (the entitlement stops being `Active`, or an account's indexing switch, New mail mode,
  folder selection or setup folders change) and the account has mail analysed without labels, its `LocalAnalysisState` value is
  cleared, so the next sweep analyses that mail again and writes its labels.
- `GetProcessedMessageIdsAsync` and the per-message "processed" state count server rows only, so local rows never stop
  mail from being sent to Intelligence. Local-only chips show while the AI Features are available, also without the
  Intelligence add-on; turning them off hides those chips without deleting anything.

## Briefing

The briefing shows only messages Classification included, grouped by the day they arrived. "New" is
first-import time. Ignoring a card keys on identity plus content hash, so a message that is
later reprocessed can resurface.

The shell's briefing badge means "today's page has a card you have not seen": it is computed from
the same facts the panel shows for today, so classifying older mail, ignored cards, hidden accounts
and removed mail never raise it.

### Mail flow (Windows, macOS and Linux)

On every platform (`IPlatformCapabilities.IntelligenceAccountSetup`, set by each head's capability registration) every mail of an account set up for Intelligence goes to
the server once, through the mail flow, and nothing else processes it automatically. Accounts that are not set up are
not processed automatically; the v3 stream still serves manual runs and the other heads.

- **Route.** `POST api/v3/ai/flow/mailboxes/{mailboxId}/batch` with `{batchId, resultKeyId, resultPublicKeyPem, mails}`,
  each mail `{chain, thread, envelope}`; the answer is NDJSON frames, one encrypted `MailFlowBatchItem` per mail as soon
  as it is ready, then `done` (`MailFlowClient`, `WinoAccountApiClient.StreamMailFlowBatchAsync`, contracts in
  `Wino.Mail.Contracts.Flow`, JSON in `MailFlowJsonContext`). Each input is encrypted to the transport key and bound to
  `MailFlowBatchRoutes.Request`; each frame to the device result key and bound to `MailFlowBatchRoutes.Result` with its
  sequence number. The app uses only this route; the single-mail route stays on the server. The server checks the pool
  once per batch and charges the mails that were done once.
- **Input.** The mail (subject, sender, the body prepared by `MailContentProcessor` like the stream, direction, whether
  the account is a direct recipient, whether a later reply was sent, the provider importance, and for sent mail up to
  10 recipients), the folder flags (`labels`, `briefing`: the union of the flags of every folder the mail is in), the
  numbered links (text and site only; `MailFlowMailReader`, safe links unwrapped), the notes of the thread's earlier
  mails (6 at most), up to 8 open items of the account (same thread, then the same people, then the newest), the app
  language and the time zone. Link addresses stay on the device.
- **Order.** `BriefingOpenItemsService` keeps one queue (`BriefingQueue`): new mail of a ticked folder first, oldest
  first; then the older mail from the setup's start date, oldest to newest (`IsBackfill`), queued once per start date
  (`BriefingState` key `backfill:{account}`). A mail sent for processing from the reader goes first
  (`IMailFlowProcessor.RequestAsync`). The setup page reads the older mail's progress from
  `IMailFlowProcessor.GetBackfillProgress`.
- **Batches.** Each step takes up to 100 queued mails of one account (`BatchSize`) in queue order and sends them in one
  request, with no wait between batches. The mails are grouped into chains (`BuildChains`): one conversation, or the
  same counterpart (the sender of a received mail, the recipients of a sent one), the relatedness the open items of a
  mail are picked by. A sender with list, bulk or auto-submitted headers or a no-reply address, or one with more than 8
  received mails in the batch whom the user did not write to (`MaxSenderChainMails`), links its mails by conversation
  only, unless an open item came from it, so one bulk sender does not make one long chain. A chain is sent
  oldest first; the server runs its mails one after another and carries the chain's open items (opened, changed,
  closed) and each thread's notes from mail to mail, and chains run at the same time. An item opened in a batch takes
  the id the server gave it (`MailFlowBatchItem.opened`), so a later mail of its chain can update or close it.
- **Results as they come.** Each mail's result is checked and saved when its frame arrives: labels, priority and note,
  the mail row, the item operations and the progress line. `notProcessed` mails stay queued; with
  `AI_QUOTA_EXCEEDED` the queue waits as on a refused batch. A `failed` mail counts as a failure. A batch that ends early
  keeps what was saved, and the rest is sent again.
- **Follow-up.** After a batch, each item it opened is checked once: newer mails already processed that are related to
  it (same conversation or the same people) but were not in its chain are sent again, at most 5 per item and 20 in all,
  in one small batch with that item first in their open items. Only their update and close operations on that item are
  used; nothing else of the answer is saved, and there is no second round. Those mails are charged again.
- **Failures and waits.** A failed mail is tried again and dropped after three failures; a batch with failed or
  `notProcessed` mails waits 30 seconds before the next one, so a busy provider does not use up their tries at once. The
  server itself slows a batch down when the provider answers 429 (see `docs/briefing.md` in Wino-Mail-API). Without a
  network, after a 429 from our API (its `Retry-After`, else 30 seconds) or after `AI_QUOTA_EXCEEDED` the queue waits. A
  rejected answer is not sent again: the server already charged it. The log has one line per batch (mails, chains, longest chain, done, not
  processed, failed, rejected, resent, opened, time) and the dropped parts of each mail by code.
- **Checking the answer.** `MailFlowResultValidator` checks every answer before anything of it is used. The whole answer
  is rejected (logged as `shape.*` or `json`) when it is not an object with known `route`, `labels`, `priority`,
  `actions` and `items`, or has another property. Otherwise each invalid part is dropped and logged by code only: an
  unknown label, an action with an unknown type or property, a duplicate or empty id, a quote of more than 120
  characters, a link that was not sent (0 is no link), a missing or malformed field (code 4-12 characters without
  spaces, `expiresInMinutes` 0-2880, texts 1-200 characters, dates `yyyy-MM-dd`, date-times without offset, end not
  before start, amount a positive JSON number, currency three capitals, booking kind and security event from their
  enums), `replyExpected` on sent mail or `waitingForAnswer` on received mail; an `open` that names no kept action or
  repeats one, an `update` or `close` of an item that was not sent, an `update` with no field, a second operation on one
  item, an unknown `op`. Actions are dropped when the route is `stop`, item operations when it is not `full` or the
  folder has no briefing flag, labels when it has no labels flag. At most 8 actions and 16 operations. Nothing dropped is
  shown, repaired or guessed, and no text of the mail or the answer is logged.
- **Results.** Labels (only for a folder with the labels flag; `action` as the server returns it) and the priority go to
  `ClassificationArtifact`, the note to `EnrichmentArtifact.Headline` (the reader's line), both under the message's
  remote id and content hash; then `IntelligenceMetadataChanged` refreshes the list and the reader. The mail's typed
  actions are kept in `BriefingMail.ActionsJson`, and the verified https link of each action that names one in
  `BriefingMail.ActionLinksJson` (action id to address and site; empty when none has one). Each opened item keeps its
  action in `BriefingLine.ActionType` and `ActionJson` and its link in `ActionUrl` and `ActionSite`; both links come
  from one function (`VerifiedLinkOf`: the link the action numbers, https, sender passed DMARC), so the panel and the
  reader parse no text and offer the same link.
- **Reader.** The Windows, macOS and Linux reader card reads the stored result of the shown mail with
  `IBriefingOpenItemsService.GetMailActionsAsync(account, fileId)`: no request and no new model call. Each action gets
  its button from `MailFlowActionMap.ButtonOf` (Copy code, Add to calendar, Reply, Pay, Track, Check in), so a type
  without a button, or Pay, Track and Check in without a verified link, adds nothing. These suggestions come first in
  `ReaderSuggestionMerger` and replace a device chip with the same typed value (code, tracking or booking number, event
  time); the tooltip names Wino Intelligence. They show while Wino Intelligence is on for the message, also with the
  panel switch off and without on-device AI; Junk and drafts get none. Mail processed before `ActionLinksJson` existed
  (the column reads null) takes the link of the briefing line its action opened, with the line's own check, or gets no
  link button; nothing is processed again.
- **Reader row.** The card is one borderless row (`WinoIntelligenceHeader` with `IsCompact`): lead button, summary,
  labels, Translate and Summarize, chevron; the opened part lists one row per fact (`MailSuggestionPresenter` with
  `IsEmbedded`). `ReaderSuggestionMerger` keeps one control per fact by typed action (copy value, reply, event start,
  due day), so "Reply" and "Reply expected" never show together, and the reader drops the "Action required" and copy
  labels while a lead button carries them (`MailIntelligenceTileFactory.IsActionTile`); the mail list keeps them.
  Translate, Summarize and their errors work inside the row (`WinoIntelligenceHeaderPresenter.ReportsErrorsInline`,
  set by the Windows, macOS and Linux readers); with nothing to show the row is not drawn and both buttons move to the To
  line (`CornerHost`). On Linux the card is `WinoIntelligenceHeader` in `Wino.Mail.Controls.Linux`: a click anywhere on
  the row outside its buttons opens and closes it, and the reader gives it the lead and the fact rows
  (`MailReaderView.IntelligenceActions.cs`) and puts its `CornerRoot` at the end of the To line.
- **Reader row (macOS).** `ReaderIntelligenceCard` (`src/Wino.Mail.MacOS/Views/Mail`) is the same card in AppKit, fed by
  `MailRenderingPageViewController.Intelligence.cs` from the presenter (`OffersLocalCode` and `ReportsErrorsInline` on)
  and the ViewModel (`IgnoresSuggestionDismissals`, `SetIntelligenceVisible`, `SetVerifiedCode`, `IsLeadBesideSummary`
  as on Windows). The row is one disclosure for VoiceOver and the keyboard; its buttons are their own controls, so
  nothing needs hover. The suggestion strip stays in the composer only. Debug builds offer the bridge's `intel-card
  demo|empty` for invented Wino Intelligence state.
- **Mapping.** One table, `MailFlowActionMap` (`Wino.Core.Domain`):

  | Action | Category | Button |
  | --- | --- | --- |
  | `replyExpected` | To do | Reply |
  | `paymentDue` | To do | Pay (opens the action's link, else the mail) |
  | `task` | To do | none |
  | `waitingForAnswer` | Waiting | none |
  | `shipment` | Good to know | Track, only with the action's link |
  | `booking` | Good to know | Check in, only with the action's link |
  | `order`, `securityNotice` | Good to know | none |
  | `calendarEvent` | Good to know | Add to calendar (its title, start, end and place) |
  | `oneTimeCode` | the code card above the list, not an item | Copy code |

  A card without a button opens the mail. There is no Visit button. A link is used only over https and when the sender
  passed DMARC (`IBrandIndicatorService.IsSenderAuthenticatedAsync`). The copy menu offers the tracking, order or
  booking number of the action.

### Open items panel

The open items panel is the daily briefing of every app; it replaced the day pages.
- **iPhone and iPad.** `BriefingOpenItemsPanelViewController` (`src/Wino.Mail.UIKit/Views/Extras`) in a sheet.
- **Android.** `BriefingOpenItemsPanelView` (`src/Wino.Mail.Android/Views/Extras`) in a bottom sheet, or a side sheet in wide windows.
- **Linux.** On Linux the panel is `Views/Extras/BriefingOpenItemsPanel.cs` over the same `BriefingOpenItemsPanelViewModel`: the
categories are four grouped toggle buttons, each section a `Gtk.ListBox` of one-row cards (Enter opens the mail,
Ctrl+D marks it done), and the Undo bar stays while the pointer or focus is on it.
- **macOS.** `BriefingOpenItemsPanelViewController` (`src/Wino.Mail.MacOS/Views/Extras`) draws the same
  `BriefingOpenItemsPanelViewModel` in the toolbar's right-edge panel: four category tiles in a radio group (the same
  tints, a dot for new items, the Waiting count instead of its dot, the selected one ringed with the accent underline),
  the sign-in code card with Copy and hide, untitled or titled time sections with Mark all as done (the Older section is
  a disclosure button) and one-row cards (`BriefingOpenItemCardView`: picture, title, "sender · date", the mapped action
  button, the Done circle). A click on a card opens the mail; its context menu has Open mail, the action, Mark as done
  and the values to copy. The Undo bar sits at the foot of the panel for the VM's eight seconds; nothing depends on
  hover. `DailyBriefingPresenter` shows the toolbar button while the Wino account can use Intelligence surfaces and
  badges it with `IBriefingOpenItemsService.HasUnseenAsync` for eligible accounts, like the Windows title bar.
- **Local API.** A Debug build talks to an API on this machine when the user environment variable `WINO_API_URL` names
  one, for example `http://localhost:5000` (`WinoAccountApiClient.ResolveApiUrl`). Only a loopback address is
  accepted and Release builds never read it; no build has a local address as its default.
- **Device state.** `WinoMailIntelligence.db` holds `BriefingLine`, `BriefingLineHistory`, `BriefingMail` (who, when,
  the note, the typed actions and their verified links, no body), `BriefingQueue` and `BriefingState`
  (`MailIntelligenceStore.Briefing.cs`), created the first time the mail flow uses them. `CreateTableAsync` adds a new
  column to an existing table (`ActionLinksJson` came that way), so older rows keep their data and read null there. Good to know items end on the device by time (3 days after their date,
  or 14 days without news). Removing an account deletes its data; deleting every mail of an item closes it.
- **Panel.** `BriefingOpenItemsPanel` shows one category at a time. A `SelectorBar` holds four items, To do, Waiting,
  Good to know and Done, each an icon on a tinted circle (terracotta, ochre, slate, sage) with its label below, a dot
  for new items (not on Done; Waiting shows its open count instead, accent while some are new) and the selected one with
  a stronger tint and the accent underline. `BriefingLineRow.IsNew` is the one unseen state:
  `BriefingOpenItemsSnapshot.HasUnseen` drives the dots and `HasAnyUnseen` the title bar badge, and opening a category
  clears it for that category (`MarkGroupSeenAsync`). The sign-in code of the newest
  `oneTimeCode` action sits in a fixed card above the categories until it expires (`expiresInMinutes`, else 15
  minutes); its X hides the code. Items are grouped in time sections (Overdue, Today, This week, Later, No date; Good to
  know and Done untitled) with a closed Older section. Each section header outside Done has **Mark all as done**, and
  one Undo opens the whole section again.
- **Cards.** Each item is a `BriefingOpenItemRow` card of one row: the sender picture, the title, "sender · date", the
  button of the mapping above when it has one, and the Done button at the right end. A click on the card opens the mail.
  The card's menu has Open mail, the action, Mark as done and the values to copy.

## Account setup

Windows, macOS and Linux set an account up for Intelligence through `IIntelligenceSetupService` (`Wino.Core.Domain`,
implemented by `IntelligenceSetupService` in `Wino.Services`); the other heads still use the per-account indexing
settings. On Linux the wizard is `Views/Dialogs/IntelligenceSetupDialog.cs` (an `Adw.Dialog` over
`IntelligenceSetupWizard`) and the details page `Views/Settings/Intelligence/IntelligenceAccountPage.cs`. The Mac asks through the same `IMailDialogService` calls as Windows: `IntelligenceSetupSheet` (a window sheet over the shared
`IntelligenceSetupWizard`) and an alert sheet for Disconnect.

- Stored in `MailAccountPreferences`, device-local: `IsIntelligenceSetUp`, `IntelligenceFolderChoicesStorage` (one
  line per folder, flags `L` for smart labels and `B` for briefing, a tab, the remote folder id) and
  `IntelligenceStartDateUtc` (null for "Only new mail"). Accounts configured with the earlier settings are not set up.
- Processing rules: each folder has its own flags (smart labels, briefing); older mail is processed from the start
  date, oldest to newest; new mail goes before older mail. A folder added with "Change folders" is processed from new
  mail on.
- Setup is offered only after the account's first synchronization (`IMailSynchronizationRangeService`).
- The estimate counts the distinct messages on the device in the ticked folders since the start date (a message in
  two folders once) and compares count × the server's average cost of one mail with the AI pool left, in micro-USD
  (`GET api/v3/ai/flow/estimate`: `approximateMicroUsdPerMail`, `poolLimitMicroUsd`, `poolRemainingMicroUsd`; read at
  most once a minute).
- Saving the setup, changing its folders and disconnecting tell the mail flow (`IMailFlowProcessor.SetupChangedAsync`),
  which queues the older mail from the start date or drops the account's queue. `IsDailyBriefingEnabled` follows
  whether any folder is ticked for the briefing. On the heads without the mail flow, saving still sends the older mail
  once through `StartProcessingAsync`.

## Monthly allowance

Every feature (the mail flow and the v3 stream, summaries, translations, rewrites and Wino Assistant) spends one AI
pool per period. `GET api/v1/ai/usage` (`AiUsageStatusDto`) carries it as `poolLimitMicroUsd`, `poolUsedMicroUsd`,
`poolRemainingMicroUsd`, `isExhausted`, `resetsAtUtc` and `subscriptionRenewsAtUtc`; the cached snapshot keeps the DTO
as it came. `IntelligenceAllowance.From` (`Wino.Core.Domain`) turns it into the one thing the app shows: the percent
used (`poolUsed / poolLimit`, rounded up, at most 99 while anything is left; 100 once `isExhausted` or nothing is
left), the state (normal, almost used from 90%, used up) and the reset date. A pool limit of 0 means the server sent no
pool: no bar and no allowance line. Money, tokens and per-feature counts are never shown. The settings page binds
`WinoAccountManagementPageViewModel` (`HasAllowance`, `AllowanceUsedPercent`, `AllowanceState`,
`AllowanceRightText`, `AllowanceDetailText`); quota errors read "This month's Wino Intelligence allowance is used up."

When the pool is empty (`AI_QUOTA_EXCEEDED`, or the snapshot's `isExhausted`):

- New mail of a set-up account is still queued (`BriefingOpenItemsService.EnqueueAsync` does not look at the
  entitlement) and stays in the persisted `BriefingQueue`; `notProcessed` mails stay queued and do not count as
  failures.
- After `AI_QUOTA_EXCEEDED` the mail flow waits one hour (`QuotaWait`) and tries again, so it resumes within an hour of
  the reset while the app runs.
- When a usage refresh has moved the entitlement to `QuotaExhausted`, `CanSubmitAsync` stops the flow until the
  entitlement is refreshed again: at app start, when the Mail window opens, on the Settings pages that refresh it, after
  sign-in, or after a purchase. Nothing refreshes it on a timer, so an app that stays open across the reset without any
  of these resumes only at the next one. A `WinoIntelligenceEntitlementChanged` message clears the wait at once.

## Wiring

Every DTO crossing the API boundary must be registered in `WinoAccountApiJsonContext`, or for the
streamed route in `MailIntelligenceStreamJsonContext`, or for the mail flow in `MailFlowJsonContext` (web defaults, like
the server).
`Wino.Services` is trimmable with the analyzer on, and the Windows Release gate publishes it with
Native AOT, so an unregistered type fails the build rather than failing at runtime.

Automatic-sync triggers swallow their exceptions on purpose. Intelligence must never break mail
synchronization.

## Removed

Semantic search, suggested replies and find-similar are gone. All three depended on embeddings
or server-side retrieval and have no replacement in this design.

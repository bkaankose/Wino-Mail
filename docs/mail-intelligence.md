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

### Open items briefing (experimental, hidden switch)

An open items list replaces the day pages while the hidden switch is on. It is off by default and has no settings UI.

- **Switch.** Set the user environment variable `WINO_BRIEFING_OPEN_ITEMS=1` and start the app again
  (`BriefingOpenItemsSwitch`, read once per process). Off, nothing of it runs: its tables are not created, the service
  is not started and the shell shows the day pages as before.
- **Local API.** A Debug build talks to an API on this machine when the user environment variable `WINO_API_URL` names
  one, for example `http://localhost:5000` (`WinoAccountApiClient.ResolveApiUrl`). Only a loopback address is
  accepted and Release builds never read it; no build has a local address as its default.
- **What is sent.** Inbox and Sent mail of the accounts with automatic Intelligence, one mail per request to
  `POST api/v3/ai/briefing/mailboxes/{mailboxId}/mail` (contracts in `Wino.Mail.Contracts.Briefing`), in send order. The
  request envelope is encrypted to the transport key and the result to the device result key, like the v3 stream. The
  device sends the mail (text cut to 1,500 characters with links as "[link N]", attachment names and types only, the
  List-Unsubscribe flag), the notes of the thread's earlier mails, the candidate subjects and the open lines, the own
  addresses, the app language and the time zone. Link addresses stay on the device: the server sees the link text and
  site and answers with a link number.
- **First start.** The last 30 days of each account are queued and sent oldest first, one request about every three
  seconds. Mail older than what the server already saw for that account (late mail) joins its thread's subject on the
  device and changes no line. A failed mail is tried again and skipped after three failures. Without a network, or after
  `AI_QUOTA_EXCEEDED`, the queue waits and the list stays visible.
- **Device state.** `WinoMailIntelligence.db` holds `BriefingSubject`, `BriefingLine`, `BriefingLineHistory`,
  `BriefingMail` (who, when, the short note and hashed shortlist words, no body), `BriefingQueue` and `BriefingState`
  (`MailIntelligenceStore.Briefing.cs`). The subject shortlist (`BriefingTrackIndex`) and the state rules are ported from
  the Wino Brain Lab's track state (commit 816551e). Lines also end on the device by time. Removing an account or
  withdrawing consent deletes that account's briefing data; deleting the only mails of a line closes it.
- **Panel (Windows).** `BriefingOpenItemsPanel` shows one category at a time. A `SelectorBar` holds four items, To do,
  Waiting, Good to know and Done, each an icon on a tinted circle (terracotta, ochre, slate, sage) with its label below,
  a dot for new lines and the selected one with a stronger tint and the accent underline (`SelectedGroup` is the one
  selection). A sign-in code sits in a fixed card above the categories; its X hides the code. Lines are grouped in time
  sections (Overdue, Today, This week, Later, No date; Good to know and Done untitled) with a closed Older section for
  lines past 7 (dated) or 14 (undated) days. Each section header outside Done has **Mark all as done**, and one Undo
  opens the whole section again.
- **Cards.** Each line is a `BriefingOpenItemRow` card of one row: the sender picture (`WinoContactPicture`, initials
  without an address), the title (two lines at most, full text in a tooltip when trimmed), "sender · date" below it
  (an overdue date in red), the action button when the line has one, and the Done button at the right end, at the same
  place on every card. A click, tap or Enter on the card opens the mail; the list has no selection. Done fills its ring
  with a check, then the line closes and the Undo bar shows; in the Done category the filled check opens the line again.
  Ctrl+D does the same from the keyboard. The card's menu has Open mail, the action, Mark as done and the values to
  copy. There is no Dismiss: a Good to know line the user wants gone is marked as done.
- **Actions.** A web action (Pay, Track, Check in, a link) comes from the sender's schema.org data first, else from the
  link the server chose; it shows only over https and when the sender passed DMARC
  (`IBrandIndicatorService.IsSenderAuthenticatedAsync`), with its site shown before the click. Otherwise a line offers
  Copy code, Reply, Add to calendar or only Open mail. The card's button shows the action's name (a plain link says
  Visit, with the site in its tooltip), runs the action and never opens the mail.
- **Panel.** Windows only (`BriefingOpenItemsPanel`, `BriefingOpenItemsPanelViewModel`). The daily briefing headline is
  still produced by the v3 stream on the server; the client only stops showing the day pages.

## Account setup

Windows sets an account up for Intelligence through `IIntelligenceSetupService` (`Wino.Core.Domain`, implemented
by `IntelligenceSetupService` in `Wino.Services`); the other heads still use the per-account indexing settings.

- Stored in `MailAccountPreferences`, device-local: `IsIntelligenceSetUp`, `IntelligenceFolderChoicesStorage` (one
  line per folder, flags `L` for smart labels and `B` for briefing, a tab, the remote folder id) and
  `IntelligenceStartDateUtc` (null for "Only new mail"). Accounts configured with the earlier settings are not set up.
- Processing rules: each folder has its own flags (smart labels, briefing); older mail is read from the start date,
  oldest to newest; new mail goes before older mail. A folder added with "Change folders" is read from new mail on.
- Setup is offered only after the account's first synchronization (`IMailSynchronizationRangeService`).
- The estimate counts the distinct messages on the device in the ticked folders since the start date (a message in
  two folders once) and compares count × cost per mail with the monthly quota left. The cost per mail is
  `IntelligenceSetupService.ApproximateCostPerMail` (1) and the quota comes from `GetAiUsageAsync` until a server
  estimate replaces both.
- Until the new processing route reads the setup: saving it turns indexing on with New mail = Automatic, new mail in a
  ticked folder goes through `AutomaticIndexingSelection`, and the older mail from the start date is sent once through
  `StartProcessingAsync`, oldest first. A run already going for the account makes new mail wait for it.
  `IsDailyBriefingEnabled` follows whether any folder is ticked for the briefing. Disconnect turns indexing and the
  briefing off and clears the setup; the folder flags are not yet applied per artifact.

## Wiring

Every DTO crossing the API boundary must be registered in `WinoAccountApiJsonContext`, or for the
streamed route in `MailIntelligenceStreamJsonContext` (web defaults, like the server).
`Wino.Services` is trimmable with the analyzer on, and the Windows Release gate publishes it with
Native AOT, so an unregistered type fails the build rather than failing at runtime.

Automatic-sync triggers swallow their exceptions on purpose. Intelligence must never break mail
synchronization.

## Removed

Semantic search, suggested replies and find-similar are gone. All three depended on embeddings
or server-side retrieval and have no replacement in this design.

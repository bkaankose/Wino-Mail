# Wino.Mail.Search agent guidance

Advanced Search: a local full-text index and mail graph built from MIME already on the device. No AI, no embeddings, no server. Experimental; only the Windows and macOS Debug builds register it (`CoreUWPContainerSetup` and the Mac `Composition`, `#if DEBUG`), and the settings page is gated by `IPlatformCapabilities.AdvancedSearch`.

## Hard stops

- The index lives in its own SQLite file, `WinoAdvancedSearch.db`, next to `WinoMailIntelligence.db`. Never write to the main database. Folders, accounts and mail identity are read at query time through `IMainDatabaseMailReader` (`Wino.Core.Domain`, implemented by `MainDatabaseMailReader` in `Wino.Services` on read-only connections); its `DatabasePath` is also the file the search connection attaches. This project never names the main database file.
- An entry is identified by account id + MIME file id. Nothing from the main database (folder, read state, flags) is copied into the index.
- Tuval is the only extraction layer: `Wino.Tuval.Extraction` (`MailExtractor.Extract`) through `build/Wino.Tuval.Extraction.props`. Do not parse HTML, MIME structure, JSON-LD or dates here, and do not grow `Wino.Tuval.Mime`. Attachment contents are not indexed.
- Index only MIME already on disk. `Wino.Mail.Search` never downloads; filling the device with MIME is the job of the backfill downloader in `Wino.Core`, whose saves reach the index through `MimeFileService` like every other save.
- Nothing here throws to the app. `IAdvancedSearchService` returns a status (`Disabled`, `Unavailable`, `Failed`, `Cancelled`), and the mail list then runs the keyword search alone. The notifier calls (`IAdvancedSearchIndexNotifier`) return at once.
- The switch gates only search results in the search box. Indexing is always on while the service is registered: saves, deletes, the sweep and the worker never check the switch. Only "Delete local data" deletes the index.
- `InitializeAsync` runs before the database startup step (`IStartupInitializer`): it reads the switch and subscribes, nothing more. The worker reads the main database only after a finished synchronization, a search, the settings page or `StartIndexing` has shown the database is ready, and the launch sweep waits a further minute.
- A MIME file Tuval cannot read is recorded in the `failed` table and skipped until `MailExtractor.Version` changes; a new save of the file tries again.
- Sender verification is stored only from the Authentication-Results field the account's own receiving server wrote; any other field may come from the sender. Which field that is, is a provider trait, never a provider type check: `MailProviderTraits.AuthenticationResultsTrust` with `TrustedAuthServId`. Gmail trusts the field whose authserv-id is `mx.google.com`, Outlook (Graph) the topmost field (Exchange Online writes it without an authserv-id), and IMAP, POP3 and Exchange (EWS, MAPI, ActiveSync) none, so their `auth_*` and `*_domain` columns stay NULL. The worker gets an account's traits through `IAccountTraitsResolver` (implemented in `Wino.Core`); without it, or when the lookup fails, nothing is trusted. `DocumentBuilder.TrustedResults` is the one place that applies the rule. The automation and routing headers (Auto-Submitted, Precedence, X-Auto-Response-Suppress, Feedback-ID, Return-Path) and the raw file size are stored for every provider. The facts are read through `IMailFactsReader` (`MailFacts` in `Wino.Core.Domain`, verdicts as `MailAuthenticationVerdict`, which mirrors Tuval's `MailAuthVerdict` value for value); no UI uses them yet.
- The query parser uses no word lists in any language: a run of words that names someone in the index graph becomes a person chip, and every other word is searched as text. The only fixed syntax is Gmail's operators, `key:value` or `key:"quoted value"` with case-insensitive keys: `from:` (roles From and Sender), `to:`, `cc:`, `bcc:` (a name, address-local-part words or an address, resolved through `IPersonResolver`; unresolved, the value is matched in the `people` FTS column), `has:attachment` (`doc.attachments > 0`; other `has:` values stay text) and `filename:` (the `attachments` FTS column, plus the kind marker when the value is a kind such as `pdf`). Unknown keys stay text. Each operator is its own chip kind; `AdvancedSearchQuery.ToKeywordQuery` gives the mail list's keyword search the remaining words, with `from:` and `has:attachment` as its filters. Dates and other filters come from the search box filters, not from typed words. `SearchText.Normalize` is the single normalization for indexing and queries; change it only together with `IndexSchema.Version`, which rebuilds every index.

## Layout

| Folder | Holds |
| --- | --- |
| `Storage` | `SqliteDb` (raw SQLitePCL, no reflection), `IndexSchema` (FTS5 contentless table `doc_fts` plus graph tables), `SearchIndexStore` (the only writer) |
| `Indexing` | `DocumentBuilder`: one `MailExtract` to one `IndexDocument` (parties, attachments, keys, marker tokens, the trusted sender verification and the automation headers) |
| `Querying` | `QueryParser` (text to `ParsedQuery` and chips), `IndexSearcher` (SQL, bm25 ranking, person resolution, stem fallback) |
| `Text` | `SearchText` (normalization, word splitting) |
| `AdvancedSearchService.cs` | `IMailFactsReader`, the switch, the per-account queue drained after sync or a quiet delay (the `MailIntelligenceCoordinator` pattern), the single low-priority worker, deletes, the sweep, backfill newest first, failed extractions, and search with a timeout |

A format change of the index or of `MailExtractor.Version` changes `SearchIndexStore.Version`; the next open deletes and rebuilds the file. A damaged file is deleted the same way.

## Performance rules

- A search must answer within 2 s on the indexed mailbox (`SearchTimeout`); measured searches take under 50 ms on 5,550 messages. Keep person resolution and the FTS match in one SQL statement, and cap candidate rows (`LIMIT 5000`). A folder search applies its folders in that statement, before the cap, through the main database attached read-only to the `query_only` search connection (schema `wino`, matched on `MailCopy.FileId`).
- The worker indexes in transactions of 50 with `Pacing` (pause equal to the batch time by default) on one thread at the lowest priority, for the queue of saved MIME and for the backfill alike. The queue is drained after the account's `AccountSynchronizationCompleted` and by the quiet timer (10 s after the last save, at most 60 s after the first pending one); an entry leaves the queue only after it is written. The launch sweep reads the main database's message list once for both the sweep and the backfill plan. Searches use their own `query_only` connection in WAL mode and never wait for the writer.
- A search that runs past its timeout is interrupted through `sqlite3_interrupt`, never abandoned on a background thread. The token is checked between statements, and an interrupt or timeout returns `Cancelled`, logged without a stack.

## Checking a change

There are no tests. Run the real code from a scratchpad script (see "Running backend code without an app" in the root `AGENTS.md`): reference `Wino.Hosting` and `Wino.Mail.Search`, sync a leased lab account with `WinoHost`, download its MIME, then call `AdvancedSearchService.RebuildNow` and `SearchAsync` (or `Parse` for chips alone) and print the hits, time, file size and peak memory. Set `WINO_RENDERER_ROOT` to a Tuval checkout until `Wino.Tuval.Extraction` is published. Report the queries and what they returned.

User-visible changes also need the Windows Debug x64 build and a `winapp ui` check of Settings > Mail > Advanced Search and the search box chips, and the macOS Debug arm64 and x64 builds with the same check in the Mac app.

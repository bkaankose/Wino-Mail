# Wino.Mail.Search agent guidance

Advanced Search: a local full-text index and mail graph built from MIME already on the device. No AI, no embeddings, no server. Experimental; only the Windows Debug build registers it (`CoreUWPContainerSetup`, `#if DEBUG`), and the settings page is gated by `IPlatformCapabilities.AdvancedSearch`.

## Hard stops

- The index lives in its own SQLite file, `WinoAdvancedSearch.db`, next to `WinoMailIntelligence.db`. Never write to the main database. `MainDatabaseReader` opens `Wino210.db` read-only for folders, accounts and mail identity at query time; keep `MainDatabaseReader.MainDatabaseFileName` equal to `DatabaseService.CurrentDatabaseName` when the main database is renamed.
- An entry is identified by account id + MIME file id. Nothing from the main database (folder, read state, flags) is copied into the index.
- Tuval is the only extraction layer: `Wino.Tuval.Extraction` (`MailExtractor.Extract`) through `build/Wino.Tuval.Extraction.props`. Do not parse HTML, MIME structure, JSON-LD or dates here, and do not grow `Wino.Tuval.Mime`. Attachment contents are not indexed.
- Index only MIME already on disk. Never download to fill the index.
- Nothing here throws to the app. `IAdvancedSearchService` returns a status (`Disabled`, `Unavailable`, `Failed`), and the mail list then runs the keyword search alone. The notifier calls (`IAdvancedSearchIndexNotifier`) return at once and do nothing while the feature is off.
- Turning the feature off stops work and keeps the index; only "Delete local data" deletes it. Turning it on runs the sweep first.
- The query parser uses no word lists in any language: a run of words that names someone in the index graph becomes a person chip, and every other word is searched as text. Dates, attachment types and other filters come from the search box filters, not from typed words. `SearchText.Normalize` is the single normalization for indexing and queries; change it only together with `IndexSchema.Version`, which rebuilds every index.

## Layout

| Folder | Holds |
| --- | --- |
| `Storage` | `SqliteDb` (raw SQLitePCL, no reflection), `IndexSchema` (FTS5 contentless table `doc_fts` plus graph tables), `SearchIndexStore` (the only writer), `MainDatabaseReader` |
| `Indexing` | `DocumentBuilder`: one `MailExtract` to one `IndexDocument` (parties, attachments, keys, marker tokens) |
| `Querying` | `QueryParser` (text to `ParsedQuery` and chips), `IndexSearcher` (SQL, bm25 ranking, person resolution, stem fallback) |
| `Text` | `SearchText` (normalization, word splitting) |
| `AdvancedSearchService.cs` | The switch, the per-account queue drained after sync (the `MailIntelligenceCoordinator` pattern), the single low-priority worker, deletes, the sweep, backfill newest first, and search with a timeout |

A format change of the index or of `MailExtractor.Version` changes `SearchIndexStore.Version`; the next open deletes and rebuilds the file. A damaged file is deleted the same way.

## Performance rules

- A search must answer within 2 s on the indexed mailbox; measured searches take under 50 ms on 5,550 messages. Keep person resolution and the FTS match in one SQL statement, and cap candidate rows (`LIMIT 5000`).
- The worker indexes in transactions of 50 with `Pacing` (pause equal to the batch time by default) on one thread at the lowest priority. Searches use their own `query_only` connection in WAL mode and never wait for the writer.
- A search that runs past its timeout is interrupted through `sqlite3_interrupt`, never abandoned on a background thread.

## Checking a change

There are no tests. Run the real code from a scratchpad script (see "Running backend code without an app" in the root `AGENTS.md`): reference `Wino.Hosting` and `Wino.Mail.Search`, sync a leased lab account with `WinoHost`, download its MIME, then call `AdvancedSearchService.RebuildNow` and `SearchAsync` and print the hits, time, file size and peak memory. Set `WINO_RENDERER_ROOT` to a Tuval checkout until `Wino.Tuval.Extraction` is published. Report the queries and what they returned.

User-visible changes also need the Windows Debug x64 build and a `winapp ui` check of Settings > Mail > Advanced Search and the search box chips.

# Advanced Search: locked decisions

Owner decisions of 8 Dec 2026 for local search and the mail graph ("Advanced Search"), changed by the owner on
9 Dec 2026 into one "Search" feature (see "Product shape" below). The implementing agent works from this file; it
is not an implementation plan. A change to any decision here goes back to the owner.

## Product shape (9 Dec 2026)

The separate background download and "Advanced Search" confused users: they picked a synchronization period,
saw their mail, were told synchronization was done, and something still "downloaded". The owner replaced both
with one feature:

- Settings > Mail > Search replaces Settings > Mail > Advanced Search. The name "Advanced Search" is gone from
  the UI. The page has one switch, "Search the full content of messages", on by default for new and existing
  installs.
- On: the background MIME download and the local index run, and the search box uses the index (index results
  first, keyword results added, the operators always available). Off: the download and indexing stop and the
  search box falls back to the keyword search. Turning it off deletes nothing; turning it on again catches up
  from the MIME on disk and resumes the download. The old pause of the background download is gone.
- Under the switch a status in words only: "Preparing search" while the download or the index catches up,
  "Search is ready" when caught up, nothing while off. Never counts, disk usage or progress.
- No "Delete local data" anywhere. The search database is deleted only when the last account is removed;
  removing one account removes only its entries. Deleting downloaded content on the Storage page is the only way
  to delete mail content, and those deletions reach the index.
- Storage has no "Background download" card.
- "Default search mode" is removed on every head. Search is always local first; online search stays the
  on-demand "Try online search" in the mail list.
- Windows, macOS and Linux ship it in every build (`IPlatformCapabilities.LocalSearch`); iOS and Android do not.
  It is not a Pro feature for now.

## Goal

Answer queries such as "invoice from burak" and "last month burak pdf" with high accuracy, on the device,
with no AI inference and no server. The bar is Thunderbird's Gloda: a local full-text index plus people,
conversations and attachments, with results filtered by those facets.

## What it is

- A local intelligence layer: a full-text index and a graph built from the MIME files the app has already
  downloaded and from the main database, read-only.
- "Semantic" means the query parser knows concepts, not embeddings. "invoice" also matches "fatura",
  "receipt", "bill", schema.org Invoice and Order entities, and attachments named like invoices. There are
  no embeddings, no models and no AI calls. Embeddings were tried in Wino Intelligence and removed; do not
  bring them back here.
- Planned as a Pro feature at first; since 9 Dec 2026 it ships in every desktop build with no entitlement check.

## Architecture

- A new library owns everything: index, graph, query parser, ranking and its own background worker.
  Wino.Services and Wino.Core call it through contracts in Wino.Core.Domain and do not implement any of it.
  It needs its own `AGENTS.md` and a row in the root guidance map.
- Its data lives in its own SQLite file beside `WinoMailIntelligence.db`. Nothing is written to the main
  database: no tables, no columns, no migrations. The file is derived data: when its format changes, it is
  deleted and rebuilt.
- Folder, read state, flags and the mail item's identity are read live from the main database at query
  time, never copied into the index, so moves and flag changes need no index update.
- Identity of an index entry: account id + MIME file id.

## Extraction: Tuval

- Tuval is the only MIME and HTML extraction layer. The library does not parse MIME or HTML itself.
- Blocker: extraction (`Wino.Tuval.Extraction.dll`: plain text, dates, schema.org JSON-LD and microdata,
  unsubscribe headers, quote trimming) ships only inside the engine package `Wino.Tuval`.
  Decision: the Tuval repository publishes a new package **Wino.Tuval.Extraction** that carries extraction
  and the HTML, DOM, CSS and style assemblies it needs, without layout, paint or compose, and offers one
  "extract everything from this MimeMessage" call on top of the MIME walk in `Wino.Tuval.Mime`.
  `Wino.Tuval` then depends on it. `Wino.Tuval.Mime` stays engine-free and is not grown.
- Extract everything Tuval can give: body text without quoted parts, sender and To/Cc/Bcc addresses and
  names (the main database does not store recipients), dates, schema.org entities and their keys (order,
  booking, flight, tracking and invoice numbers), attachment names, types and sizes, List-Id and
  unsubscribe data.
- Sender verification and automation headers are stored too (9 Dec 2026), for later features; no UI uses them
  yet. SPF, DKIM and DMARC verdicts and their domains come only from the Authentication-Results field the
  receiving provider's own server wrote: any other field can be written by the sender. The rule is a provider
  trait (`MailProviderTraits.AuthenticationResultsTrust`): Gmail trusts the field whose authserv-id is
  `mx.google.com`, Outlook trusts the topmost field (Exchange Online writes no authserv-id), and IMAP, POP3 and
  Exchange trust none, so they store no verdicts. Auto-Submitted, Precedence, X-Auto-Response-Suppress,
  Feedback-ID, Return-Path and the message size are stored for every provider.
- Attachment contents (text inside PDFs and documents) are not indexed. Names and types only, as in Gloda.

## Coverage

- Only mail whose MIME file is on the device is indexed. The library itself never downloads. Missing MIME is
  filled in by the MIME backfill downloader in `Wino.Core` (9 Dec 2026, replacing "no backfill"); its saves
  reach the index through `MimeFileService` like every other save.
- The MIME already on disk is indexed newest first, resumable after a restart, throttled so it never competes
  with sync or the UI. The launch sweep waits until the main database is ready and a minute after launch, and
  reads the message list once.
- New MIME is indexed as it is stored, through a background worker modeled on
  `MailIntelligenceCoordinator`'s per-account queue drained after synchronization, and after a short quiet
  delay for MIME saved outside a synchronization. Copy the pattern; do not change the intelligence
  coordinator.
- A MIME file extraction cannot read is recorded in the index and skipped until the extraction version
  changes.

## Deletion and the switch

- Deleting a MIME file deletes its index entry and graph edges for that account and file:
  `MimeFileService.DeleteMimeMessageAsync`, `DeleteMimeStorageAsync`, `DeleteUserMimeCacheAsync`, and
  account removal.
- Deletions are applied whether the switch is on or off. Indexing runs only while it is on (9 Dec 2026,
  replacing "indexing runs whether the switch is on or off"). The launch sweep removes entries whose account,
  mail or MIME file no longer exists.
- Removing an account deletes its entries; removing the last account deletes the index file. There is no
  "Delete local data" (9 Dec 2026, replacing "only Delete local data deletes the index").

## Settings

- Settings → Mail → Search (9 Dec 2026, replacing Settings → Advanced Search). On by default.
- The switch's description says what it does and how: mail is downloaded and indexed on this device, nothing
  leaves it, and no AI is involved.
- One switch turns full-content search on or off: the index's results in the search box, indexing and the
  background download. Off, search behaves as the keyword search.
- A status in words only ("Preparing search", "Search is ready"); no disk usage and no delete button.
- English strings only in `en_US/resources.json`.

## Query

- No word lists in any language (the English and Turkish concept and date tables were removed by the owner).
  A run of words that names someone in the graph is a person; every other word is text. Dates and other
  filters come from the search box filters.
- The only fixed syntax is Gmail's operators, the same in every language: `from:`, `to:`, `cc:`, `bcc:` (a
  name, an address or address words), `has:attachment` and `filename:`, as `key:value` or
  `key:"quoted value"`, keys case-insensitive. Unknown keys and other `has:` values stay text. Each operator
  is its own chip. The keyword search runs for the remaining words, with `from:` and `has:attachment` as its
  sender and attachment filters. Operators are always available while the switch is on.
- Text is normalized in C# with one function used for both indexing and queries: case folding that handles
  Turkish İ/ı, and diacritics removed. Do not rely on the SQLite tokenizer's case folding.
- A bare person name matches mail from, to or cc that person, with mail from them ranked first.
  "from burak" and "to burak" narrow it. A name expands to every address the person uses.
- The parsed query shows as removable chips in the search box (Burak, From: Burak, Has attachment, File: pdf).

## Results

- Results appear in the existing mail list search box when the switch is on. No new search page in the
  first build.
- Index results come first, ranked. Today's search (the LIKE over subject, sender and preview) still runs
  for the same words and adds mail the index does not have, below the ranked results. **No mail appears
  twice**: the two lists are merged on the mail item identity the list uses. Online search is unchanged.

## Platforms

- Windows, macOS and Linux (9 Dec 2026). iOS and Android stay off.

## To verify before building on it

- FTS5 is compiled into the SQLite that sqlite-net-pcl loads on Windows (and later on every head).
- Accuracy and cost are measured with a fixed English and Turkish query set against a lab mailbox from a
  scratchpad script, reporting the top results per query, time, disk and memory. No test projects.

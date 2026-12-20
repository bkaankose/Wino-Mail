namespace Wino.Mail.Search.Storage;

internal static class IndexSchema
{
    // When this or the extraction version changes, the index is refreshed in place: every entry whose MIME is on disk is
    // written again and the other entries are kept, because their MIME may be gone (deleted on the Storage page). Never
    // delete the file for a version change. A table change needs an additive migration in SearchIndexStore.OpenForWrite;
    // the FTS5 table options (tokenizer, prefix) cannot be changed in place, so do not change them.
    public const int Version = 5;

    public const string FileName = "WinoAdvancedSearch.db";

    // doc's auth_* and *_domain columns hold only the Authentication-Results field the account's provider is trusted to
    // have written (MailProviderTraits.AuthenticationResultsTrust); they are NULL when no field is trusted. Verdicts are
    // MailAuthenticationVerdict numbers.
    // FTS5 columns, in order: subject, people, body, attachments, entities. Contentless: the text itself is not kept,
    // only what the index needs, and rows can still be deleted (contentless_delete, SQLite 3.43+).
    public const string Create = """
        PRAGMA journal_mode = WAL;
        PRAGMA synchronous = NORMAL;
        CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS doc(
            id INTEGER PRIMARY KEY,
            account_id TEXT NOT NULL,
            file_id TEXT NOT NULL,
            date INTEGER NOT NULL,
            thread_id INTEGER NOT NULL DEFAULT 0,
            attachments INTEGER NOT NULL DEFAULT 0,
            list_id TEXT,
            extract_version INTEGER NOT NULL,
            auth_spf INTEGER,
            auth_dkim INTEGER,
            auth_dmarc INTEGER,
            auth_serv_id TEXT,
            spf_domain TEXT,
            dkim_domain TEXT,
            dmarc_domain TEXT,
            auto_submitted TEXT,
            precedence TEXT,
            auto_response_suppress TEXT,
            feedback_id TEXT,
            return_path TEXT,
            raw_size INTEGER NOT NULL DEFAULT -1,
            UNIQUE(account_id, file_id));
        CREATE INDEX IF NOT EXISTS doc_date ON doc(date);
        CREATE INDEX IF NOT EXISTS doc_thread ON doc(thread_id);
        CREATE VIRTUAL TABLE IF NOT EXISTS doc_fts USING fts5(
            subject, people, body, attachments, entities,
            content='', contentless_delete=1, tokenize='unicode61 remove_diacritics 0', prefix='3');
        CREATE TABLE IF NOT EXISTS address(
            id INTEGER PRIMARY KEY,
            address TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL DEFAULT '',
            norm_name TEXT NOT NULL DEFAULT '',
            seen INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX IF NOT EXISTS address_norm_name ON address(norm_name);
        CREATE TABLE IF NOT EXISTS address_name(
            address_id INTEGER NOT NULL,
            norm_name TEXT NOT NULL,
            seen INTEGER NOT NULL DEFAULT 1,
            PRIMARY KEY(address_id, norm_name)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS address_name_name ON address_name(norm_name);
        CREATE TABLE IF NOT EXISTS name_token(
            token TEXT NOT NULL,
            kind INTEGER NOT NULL,
            address_id INTEGER NOT NULL,
            PRIMARY KEY(token, kind, address_id)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS doc_party(
            doc_id INTEGER NOT NULL,
            address_id INTEGER NOT NULL,
            role INTEGER NOT NULL,
            PRIMARY KEY(doc_id, role, address_id)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS doc_party_address ON doc_party(address_id, role, doc_id);
        CREATE TABLE IF NOT EXISTS attachment(
            doc_id INTEGER NOT NULL,
            part INTEGER NOT NULL,
            name TEXT NOT NULL,
            kind TEXT NOT NULL,
            media_type TEXT NOT NULL,
            size INTEGER NOT NULL,
            inline INTEGER NOT NULL,
            PRIMARY KEY(doc_id, part)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS attachment_kind ON attachment(kind, doc_id);
        CREATE TABLE IF NOT EXISTS entity(
            doc_id INTEGER NOT NULL,
            kind TEXT NOT NULL,
            value TEXT NOT NULL,
            norm_value TEXT NOT NULL,
            item_type TEXT NOT NULL,
            PRIMARY KEY(doc_id, kind, norm_value)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS entity_value ON entity(norm_value);
        CREATE TABLE IF NOT EXISTS message_id(
            message_id TEXT NOT NULL,
            account_id TEXT NOT NULL,
            thread_id INTEGER NOT NULL,
            PRIMARY KEY(account_id, message_id)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS thread(id INTEGER PRIMARY KEY, subject TEXT);
        CREATE TABLE IF NOT EXISTS failed(
            account_id TEXT NOT NULL,
            file_id TEXT NOT NULL,
            extract_version INTEGER NOT NULL,
            PRIMARY KEY(account_id, file_id)) WITHOUT ROWID;
        """;
}

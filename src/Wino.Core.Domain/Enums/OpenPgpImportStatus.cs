namespace Wino.Core.Domain.Enums;

public enum OpenPgpImportStatus
{
    Imported,
    /// <summary>The data has a private key that the given passphrase does not open.</summary>
    PassphraseRequired,
    NoUsableKey
}

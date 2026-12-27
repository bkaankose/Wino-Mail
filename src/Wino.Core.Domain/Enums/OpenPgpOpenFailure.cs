namespace Wino.Core.Domain.Enums;

/// <summary>Why an OpenPGP encrypted message is not readable.</summary>
public enum OpenPgpOpenFailure
{
    None,
    NoPrivateKey,
    /// <summary>The message has no integrity protection, or its check failed. Its content is never shown.</summary>
    Damaged,
    NotSupported
}

namespace Wino.Core.Domain.Enums;

public enum OpenPgpSignatureStatus
{
    /// <summary>The content is unchanged, and the key belongs to the sender's address.</summary>
    Valid,
    /// <summary>The content or the signature was changed.</summary>
    Invalid,
    /// <summary>Wino has no public key for the signature, so nothing was checked.</summary>
    UnknownKey,
    /// <summary>The signature is correct, but the key does not name the sender's address.</summary>
    DifferentSender,
    /// <summary>The signature is correct, but its key was revoked, or had expired when the message was signed.</summary>
    KeyNotValid
}

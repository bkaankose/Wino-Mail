#nullable enable
using System.Collections.Generic;
using System.Threading;
using MimeKit;
using Wino.Core.Domain.Models.Security;
using Wino.Services.Models.MailItem;

namespace Wino.Services.Interfaces;

/// <summary>
/// The user's OpenPGP keys, and the messages read and written with them. It never contacts a key server. The calls
/// do key operations and file access, so run them off the UI thread.
/// </summary>
public interface IOpenPgpService
{
    IReadOnlyList<OpenPgpKeyInfo> GetKeys();

    /// <summary>The user's own key that signs and decrypts mail of <paramref name="address"/>, or null.</summary>
    OpenPgpKeyInfo? FindOwnKey(string? address);

    /// <summary>Adds every key in the data, or nothing when a private key needs another passphrase.</summary>
    OpenPgpImportResult Import(byte[] data, string? passphrase = null);

    /// <summary>The usable public keys in <paramref name="data"/>, without storing them.</summary>
    IReadOnlyList<OpenPgpKeyInfo> ReadPublicKeys(byte[] data);

    /// <summary>Stores one public key of <paramref name="data"/>. Any other key in it, and any private key, is ignored.</summary>
    bool ImportPublicKey(byte[] data, string fingerprint);

    OpenPgpKeyInfo CreateKey(string? name, string address);

    /// <summary>Removes the key, with its private part.</summary>
    void Remove(string fingerprint);

    /// <summary>The armored public key.</summary>
    byte[] ExportPublicKey(string fingerprint);

    /// <summary>The armored private key, locked with <paramref name="passphrase"/>.</summary>
    byte[] ExportPrivateKey(string fingerprint, string passphrase);

    /// <summary>
    /// Decrypts the message and checks its signatures. The given message is not changed. A message without OpenPGP
    /// content comes back as it is. A message that cannot be decrypted has a body that says why.
    /// </summary>
    OpenPgpMessage Open(MimeMessage message, CancellationToken cancellationToken = default);

    /// <summary>The addresses that have no usable public key.</summary>
    IReadOnlyList<string> GetAddressesWithoutKey(IEnumerable<string> addresses);

    /// <summary>
    /// Replaces the body with its signed or encrypted form, and adds the sender's public key as an Autocrypt header. An
    /// encrypted message is also readable with the sender's own key.
    /// </summary>
    void Protect(MimeMessage message, bool sign, bool encrypt, CancellationToken cancellationToken = default);

    /// <summary>Encrypts the body of a draft to the sender's own key only, so the server never stores it readable.</summary>
    MimeMessage? EncryptDraft(MimeMessage draft, CancellationToken cancellationToken = default);
}

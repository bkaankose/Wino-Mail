using System;
using System.Collections.Generic;
using System.Linq;

namespace Wino.Core.Domain.Models.Security;

/// <summary>One OpenPGP key of the key ring, with the names its owner certified.</summary>
public sealed record OpenPgpKeyInfo(
    string Fingerprint,
    IReadOnlyList<string> UserIds,
    IReadOnlyList<string> Addresses,
    DateTime CreatedUtc,
    DateTime? ExpiresUtc,
    bool IsRevoked,
    bool HasPrivateKey,
    bool CanSign,
    bool CanEncrypt)
{
    public string DisplayName => UserIds.Count > 0 ? UserIds[0] : DisplayFingerprint;

    public string DisplayFingerprint => string.Join(' ', Fingerprint.Chunk(4).Select(static group => new string(group)));

    public string ExpiresText => ExpiresUtc is { } expires
        ? expires.ToLocalTime().ToString("d")
        : Translator.OpenPgp_NeverExpires;

    public bool IsExpired => ExpiresUtc is { } expires && expires <= DateTime.UtcNow;

    public bool IsFor(string address)
        => !string.IsNullOrWhiteSpace(address) && Addresses.Contains(address.Trim(), StringComparer.OrdinalIgnoreCase);
}

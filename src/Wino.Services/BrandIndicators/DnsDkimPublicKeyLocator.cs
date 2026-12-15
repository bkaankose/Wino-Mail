#nullable enable
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using MimeKit.Cryptography;
using Org.BouncyCastle.Crypto;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Connectivity;

namespace Wino.Services.BrandIndicators;

/// <summary>
/// DKIM public keys from DNS (<c>selector._domainkey.domain</c>) through <see cref="IDnsLookupService"/>, kept for
/// the session. A missing or unreadable key fails the signature.
/// </summary>
internal sealed class DnsDkimPublicKeyLocator(IDnsLookupService dns) : DkimPublicKeyLocatorBase
{
    private readonly ConcurrentDictionary<string, AsymmetricKeyParameter> _keys = new(StringComparer.OrdinalIgnoreCase);

    public override AsymmetricKeyParameter LocatePublicKey(string methods, string domain, string selector, CancellationToken cancellationToken = default)
        => LocatePublicKeyAsync(methods, domain, selector, cancellationToken).GetAwaiter().GetResult();

    public override async Task<AsymmetricKeyParameter> LocatePublicKeyAsync(string methods, string domain, string selector, CancellationToken cancellationToken = default)
    {
        var name = $"{selector}._domainkey.{domain}";
        if (_keys.TryGetValue(name, out var cached))
            return cached;

        var answers = await dns.QueryAsync(name, DnsRecordType.TXT, cancellationToken).ConfigureAwait(false);
        foreach (var answer in answers)
        {
            var record = BimiDnsRecords.JoinTxt(answer);
            if (!record.Contains("p=", StringComparison.Ordinal))
                continue;

            var key = GetPublicKey(record);
            _keys[name] = key;
            return key;
        }

        throw new InvalidOperationException($"No DKIM key at {name}.");
    }
}

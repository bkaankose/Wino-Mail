#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using MimeKit.Cryptography;
using Serilog;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Authorization;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Core.Domain.Models.MimeStorage;
using Wino.Tuval.Extraction;

namespace Wino.Services.BrandIndicators;

/// <summary>
/// BIMI logos. The domain part (DMARC enforcement, the BIMI record, the logo) is looked up once a day per domain and
/// stored in <see cref="BrandIndicatorDomain"/>; the message part (did this message pass DMARC) is decided per message
/// and kept in memory only. A trusted provider verdict is final; Wino's own DKIM check runs only without one.
/// </summary>
public sealed class BrandIndicatorService : IBrandIndicatorService
{
    public const int LogoPixelSize = ThumbnailImageProcessor.AvatarCachePixelSize * 2;

    private const string ThumbnailCacheFolderName = "thumbnails";
    private const string Selector = "default";
    private const int MaxMessageVerdicts = 5000;
    private const int MaxDkimSignatures = 5;

    private static readonly TimeSpan DomainLifetime = TimeSpan.FromDays(1);
    private static readonly TimeSpan TransientRetryDelay = TimeSpan.FromMinutes(10);
    private static readonly ILogger Logger = Log.ForContext<BrandIndicatorService>();
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    private readonly IPreferencesService _preferences;
    private readonly IDatabaseService _database;
    private readonly IApplicationConfiguration _configuration;
    private readonly IDnsLookupService _dns;
    private readonly IAccountTraitsResolver _traits;
    private readonly IVectorLogoRasterizer? _rasterizer;
    private readonly IMailFactsReader? _factsReader;
    private readonly DnsDkimPublicKeyLocator _dkimKeys;
    private readonly string _logoFolder;

    private readonly ConcurrentDictionary<string, DomainEntry> _domains = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<DomainEntry?>>> _domainRequests = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _transientFailures = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(Guid AccountId, Guid FileId), bool> _verdicts = new();
    private readonly SemaphoreSlim _messageGate = new(2, 2);

    private sealed record DomainEntry(string? LogoFileName, bool StrictDkimAlignment, DateTime CheckedUtc);

    public BrandIndicatorService(
        IPreferencesService preferences,
        IDatabaseService database,
        IApplicationConfiguration configuration,
        IDnsLookupService dns,
        IAccountTraitsResolver traits,
        IVectorLogoRasterizer? rasterizer = null,
        IMailFactsReader? factsReader = null)
    {
        _preferences = preferences;
        _database = database;
        _configuration = configuration;
        _dns = dns;
        _traits = traits;
        _rasterizer = rasterizer;
        _factsReader = factsReader;
        _dkimKeys = new DnsDkimPublicKeyLocator(dns);
        _logoFolder = Path.Combine(configuration.ApplicationDataFolderPath, ThumbnailCacheFolderName);
    }

    public async Task<string?> GetLogoPathAsync(Guid accountId, Guid fileId, string? fromAddress, CancellationToken cancellationToken = default)
    {
        if (_rasterizer is null || !_preferences.IsShowSenderPicturesEnabled || fileId == Guid.Empty)
            return null;

        var domain = DomainOf(fromAddress);
        if (domain is null)
            return null;

        try
        {
            var entry = await GetDomainAsync(domain).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (entry?.LogoFileName is not { } logoFileName)
                return null;

            var logoPath = Path.Combine(_logoFolder, logoFileName);
            if (!File.Exists(logoPath))
            {
                _domains.TryRemove(domain, out _);
                return null;
            }

            return await PassesDmarcAsync(accountId, fileId, domain, entry.StrictDkimAlignment, cancellationToken).ConfigureAwait(false)
                ? logoPath
                : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "BIMI check failed for {Domain}", domain);
            return null;
        }
    }

    public async Task ClearCacheAsync()
    {
        _domains.Clear();
        _transientFailures.Clear();
        _verdicts.Clear();

        try
        {
            await _database.Connection.DeleteAllAsync<BrandIndicatorDomain>().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not clear the BIMI domain cache");
        }

        if (!Directory.Exists(_logoFolder))
            return;

        foreach (var file in Directory.EnumerateFiles(_logoFolder, "*-bimi.png"))
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // A visible avatar may still hold the file open; the next logo for the domain overwrites it.
            }
        }
    }

    private Task<DomainEntry?> GetDomainAsync(string domain)
    {
        if (_domains.TryGetValue(domain, out var cached) && DateTime.UtcNow - cached.CheckedUtc < DomainLifetime)
            return Task.FromResult<DomainEntry?>(cached);

        if (_transientFailures.TryGetValue(domain, out var retryAfter) && DateTime.UtcNow < retryAfter)
            return Task.FromResult(cached);

        var request = _domainRequests.GetOrAdd(domain, key => new Lazy<Task<DomainEntry?>>(
            () => LoadDomainAsync(key),
            LazyThreadSafetyMode.ExecutionAndPublication));

        return request.Value;
    }

    private async Task<DomainEntry?> LoadDomainAsync(string domain)
    {
        try
        {
            var row = await _database.Connection.Table<BrandIndicatorDomain>()
                .Where(d => d.Domain == domain)
                .FirstOrDefaultAsync()
                .ConfigureAwait(false);

            var stored = row is null ? null : new DomainEntry(row.LogoFileName, row.StrictDkimAlignment, row.CheckedUtc);
            if (stored is not null && DateTime.UtcNow - stored.CheckedUtc < DomainLifetime &&
                (stored.LogoFileName is null || File.Exists(Path.Combine(_logoFolder, stored.LogoFileName))))
            {
                _domains[domain] = stored;
                return stored;
            }

            var fresh = await CheckDomainAsync(domain).ConfigureAwait(false);
            if (fresh is null)
            {
                // The network did not answer: keep using what was known and ask again later.
                _transientFailures[domain] = DateTime.UtcNow + TransientRetryDelay;
                if (stored is not null)
                    _domains[domain] = stored;

                return stored;
            }

            _transientFailures.TryRemove(domain, out _);
            await _database.Connection.InsertOrReplaceAsync(new BrandIndicatorDomain
            {
                Domain = domain,
                LogoFileName = fresh.LogoFileName,
                StrictDkimAlignment = fresh.StrictDkimAlignment,
                CheckedUtc = fresh.CheckedUtc,
            }, typeof(BrandIndicatorDomain)).ConfigureAwait(false);

            if (fresh.LogoFileName is null && stored?.LogoFileName is { } oldLogo)
                TryDelete(Path.Combine(_logoFolder, oldLogo));

            if ((fresh.LogoFileName is not null) != (stored?.LogoFileName is not null))
                Logger.Information("BIMI logo for {Domain}: {State}", domain, fresh.LogoFileName is null ? "none" : "verified");

            _domains[domain] = fresh;
            return fresh;
        }
        finally
        {
            _domainRequests.TryRemove(domain, out _);
        }
    }

    // Null: a lookup or download failed for a reason that may pass (no network, timeout), so nothing is stored.
    private async Task<DomainEntry?> CheckDomainAsync(string domain)
    {
        var negative = new DomainEntry(null, false, DateTime.UtcNow);
        var organizational = RegistrableDomain.Get(domain);
        var hasParent = !string.Equals(organizational, domain, StringComparison.OrdinalIgnoreCase);

        var dmarc = await LookupAsync($"_dmarc.{domain}", "v=DMARC1").ConfigureAwait(false);
        var dmarcAtParent = false;
        if (dmarc.Answered && dmarc.Record is null && hasParent)
        {
            dmarc = await LookupAsync($"_dmarc.{organizational}", "v=DMARC1").ConfigureAwait(false);
            dmarcAtParent = true;
        }

        if (!dmarc.Answered)
            return null;

        if (dmarc.Record is null || BimiDnsRecords.ParseDmarc(dmarc.Record) is not { } policy || !BimiDnsRecords.IsEnforced(policy, dmarcAtParent))
            return negative;

        var bimi = await LookupAsync($"{Selector}._bimi.{domain}", "v=BIMI1").ConfigureAwait(false);
        if (bimi.Answered && bimi.Record is null && hasParent)
            bimi = await LookupAsync($"{Selector}._bimi.{organizational}", "v=BIMI1").ConfigureAwait(false);

        if (!bimi.Answered)
            return null;

        if (bimi.Record is null || BimiDnsRecords.ParseBimi(bimi.Record) is not { LogoUri: { } logoUri })
            return negative;

        var svg = await DownloadLogoAsync(logoUri).ConfigureAwait(false);
        if (svg.Failed)
            return null;

        if (svg.Data is not { } data || !BimiSvgProfile.IsValid(data))
        {
            Logger.Debug("BIMI logo of {Domain} at {Uri} is not a valid SVG Tiny PS file", domain, logoUri);
            return negative;
        }

        var png = RasterizeLogo(data);
        if (png is null)
            return negative;

        Directory.CreateDirectory(_logoFolder);
        var fileName = $"{Sha256Hex(domain)}-bimi.png";
        var temporaryPath = Path.Combine(_logoFolder, fileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
        await File.WriteAllBytesAsync(temporaryPath, png).ConfigureAwait(false);
        File.Move(temporaryPath, Path.Combine(_logoFolder, fileName), overwrite: true);

        return new DomainEntry(fileName, policy.StrictDkimAlignment, DateTime.UtcNow);
    }

    private byte[]? RasterizeLogo(byte[] svg)
    {
        try
        {
            return _rasterizer?.RasterizeSvg(svg, LogoPixelSize);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not draw a BIMI logo");
            return null;
        }
    }

    private async Task<(bool Answered, string? Record)> LookupAsync(string name, string versionTag)
    {
        var answer = await _dns.QueryAnswerAsync(name, DnsRecordType.TXT).ConfigureAwait(false);
        return answer.Answered ? (true, BimiDnsRecords.SelectSingle(answer.Values, versionTag)) : (false, null);
    }

    private static async Task<(bool Failed, byte[]? Data)> DownloadLogoAsync(Uri uri)
    {
        try
        {
            using var response = await HttpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

            // A redirect may not leave https.
            if (response.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps)
                return (false, null);

            if (!response.IsSuccessStatusCode)
                return ((int)response.StatusCode >= 500, null);

            if (response.Content.Headers.ContentLength is > BimiSvgProfile.MaxBytes)
                return (false, null);

            await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > BimiSvgProfile.MaxBytes)
                    return (false, null);

                buffer.Write(chunk, 0, read);
            }

            return (false, buffer.ToArray());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return (true, null);
        }
    }

    public async Task<bool> IsSenderAuthenticatedAsync(Guid accountId, Guid fileId, string? fromAddress, CancellationToken cancellationToken = default)
    {
        var domain = DomainOf(fromAddress);
        if (domain is null || fileId == Guid.Empty)
            return false;

        try
        {
            // Not through the verdict cache: that cache holds answers for the BIMI domain's own alignment rule.
            return await VerifyMessageAsync(accountId, fileId, domain, strictDkimAlignment: false, cancellationToken).ConfigureAwait(false) == true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "The sender check of a message failed.");
            return false;
        }
    }

    private async Task<bool> PassesDmarcAsync(Guid accountId, Guid fileId, string domain, bool strictDkimAlignment, CancellationToken cancellationToken)
    {
        if (_verdicts.TryGetValue((accountId, fileId), out var known))
            return known;

        var verdict = await VerifyMessageAsync(accountId, fileId, domain, strictDkimAlignment, cancellationToken).ConfigureAwait(false);
        if (verdict is not { } decided)
            return false;

        if (_verdicts.Count >= MaxMessageVerdicts)
            _verdicts.Clear();

        _verdicts[(accountId, fileId)] = decided;
        return decided;
    }

    // Null: nothing to decide with yet (no stored facts and no MIME on the device); asked again next time.
    private async Task<bool?> VerifyMessageAsync(Guid accountId, Guid fileId, string domain, bool strictDkimAlignment, CancellationToken cancellationToken)
    {
        var trustedFieldRead = false;
        if (_factsReader is not null)
        {
            var facts = await _factsReader.GetAsync(accountId, [fileId], cancellationToken).ConfigureAwait(false);
            if (facts.Count > 0)
            {
                if (facts[0].Dmarc is { } stored && stored != MailAuthenticationVerdict.None)
                    return stored == MailAuthenticationVerdict.Pass && SameDomain(facts[0].DmarcDomain, domain);

                trustedFieldRead = true;
            }
        }

        var emlPath = Path.Combine(MimeStoragePaths.GetMessageDirectory(_configuration, accountId, fileId), MimeStoragePaths.MessageFileName);
        if (!File.Exists(emlPath))
            return null;

        await _messageGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            MimeMessage message;
            try
            {
                message = await MimeMessage.LoadAsync(emlPath, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
            {
                return null;
            }

            var from = message.From.Mailboxes.ToList();
            if (from.Count != 1 || !string.Equals(DomainOf(from[0].Address), domain, StringComparison.OrdinalIgnoreCase))
                return false;

            if (!trustedFieldRead && await TrustedDmarcAsync(accountId, message).ConfigureAwait(false) is { } trusted)
                return trusted.Dmarc == MailAuthVerdict.Pass && SameDomain(trusted.DmarcDomain, domain);

            return await PassesAlignedDkimAsync(message, domain, strictDkimAlignment, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _messageGate.Release();
        }
    }

    private async Task<MailAuthenticationResults?> TrustedDmarcAsync(Guid accountId, MimeMessage message)
    {
        var traits = await _traits.GetTraitsAsync(accountId).ConfigureAwait(false);
        if (traits is null)
            return null;

        var fields = new List<MailAuthenticationResults>();
        foreach (var header in message.Headers)
        {
            if (header.Id == HeaderId.AuthenticationResults)
                fields.Add(AuthenticationResultsParser.Parse(header.Value));
        }

        var index = AuthenticationResultsTrustRule.SelectTrusted(traits, fields.Select(f => f.AuthServId).ToArray());
        return index >= 0 && fields[index].Dmarc != MailAuthVerdict.None ? fields[index] : null;
    }

    // DMARC passes on an aligned DKIM signature alone. SPF needs the connecting address, which a client never has.
    private async Task<bool> PassesAlignedDkimAsync(MimeMessage message, string domain, bool strictAlignment, CancellationToken cancellationToken)
    {
        var verifier = new DkimVerifier(_dkimKeys);
        var tried = 0;
        foreach (var header in message.Headers)
        {
            if (header.Id != HeaderId.DkimSignature)
                continue;

            if (++tried > MaxDkimSignatures)
                break;

            if (!BimiDnsRecords.ReadTags(header.Value).TryGetValue("d", out var signingDomain) || signingDomain.Length == 0)
                continue;

            var aligned = strictAlignment
                ? string.Equals(signingDomain, domain, StringComparison.OrdinalIgnoreCase)
                : RegistrableDomain.AreSame(signingDomain, domain);
            if (!aligned)
                continue;

            try
            {
                if (await verifier.VerifyAsync(message, header, cancellationToken).ConfigureAwait(false))
                    return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // A missing key, a malformed signature or an unsupported algorithm fails this signature only.
            }
        }

        return false;
    }

    private static bool SameDomain(string? reported, string domain)
        => reported is null || string.Equals(reported, domain, StringComparison.OrdinalIgnoreCase);

    private static string? DomainOf(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return null;

        var at = address.LastIndexOf('@');
        if (at <= 0 || at == address.Length - 1)
            return null;

        return address[(at + 1)..].Trim().TrimEnd('.').ToLowerInvariant();
    }

    private static string Sha256Hex(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}

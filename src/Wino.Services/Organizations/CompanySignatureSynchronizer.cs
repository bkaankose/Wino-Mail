#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Services.Organizations;

/// <summary>
/// Mirrors the organization's company signature into one fixed signature row per mail account. It is offered in every
/// signature picker. Before it replaces an account's own signature choices, those choices are remembered, and they come
/// back when the organization stops making it the default or the signature goes away.
/// </summary>
public sealed class CompanySignatureSynchronizer(IAccountService accountService, ISignatureService signatureService, IConfigurationService configuration)
{
    private const string PreviousChoiceKeyPrefix = "OrganizationSignaturePreviousChoice_";

    private readonly ILogger _logger = Log.ForContext<CompanySignatureSynchronizer>();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task SyncAsync(OrganizationState state, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var html = state.CompanySignatureHtml;
            var accounts = await accountService.GetAccountsAsync().ConfigureAwait(false);
            int added = 0, updated = 0, removed = 0;

            foreach (var account in accounts)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var id = CompanySignatureId.For(account.Id);
                var signatures = await signatureService.GetSignaturesAsync(account.Id).ConfigureAwait(false);
                var existing = signatures.FirstOrDefault(signature => signature.Id == id);

                if (html is not null)
                {
                    var accountHtml = ForAccount(html, account.Address);
                    if (existing is null)
                    {
                        await signatureService.CreateSignatureAsync(new AccountSignature
                        {
                            Id = id,
                            MailAccountId = account.Id,
                            Name = Translator.Business_CompanySignatureName,
                            HtmlBody = accountHtml
                        }).ConfigureAwait(false);
                        added++;
                    }
                    else if (existing.HtmlBody != accountHtml || existing.Name != Translator.Business_CompanySignatureName)
                    {
                        existing.HtmlBody = accountHtml;
                        existing.Name = Translator.Business_CompanySignatureName;
                        await signatureService.UpdateSignatureAsync(existing).ConfigureAwait(false);
                        updated++;
                    }

                }
                else if (existing is not null)
                {
                    // MailService.GetSignature throws on a pointer to a deleted row, so restore or clear the pointers first.
                    await RestorePreviousChoiceAsync(account.Id, id, signatures).ConfigureAwait(false);
                    await signatureService.DeleteSignatureAsync(existing).ConfigureAwait(false);
                    removed++;
                }
            }

            if (added + updated + removed > 0)
                _logger.Information("[Organization] Company signature synchronized: {Added} added, {Updated} updated, {Removed} removed.", added, updated, removed);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The server fills every placeholder but <c>{{email}}</c>, which differs per mail account.</summary>
    internal static string ForAccount(string html, string? address)
        => html.Replace("{{email}}", WebUtility.HtmlEncode(address ?? string.Empty), StringComparison.OrdinalIgnoreCase);

    public async Task<int> ApplyToAllAccountsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var applied = 0;
            foreach (var account in await accountService.GetAccountsAsync().ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var id = CompanySignatureId.For(account.Id);
                var hasRow = (await signatureService.GetSignaturesAsync(account.Id).ConfigureAwait(false)).Any(signature => signature.Id == id);
                var preferences = await accountService.GetAccountPreferencesAsync(account.Id).ConfigureAwait(false);
                if (!hasRow || preferences is null)
                    continue;

                if (preferences.SignatureIdForNewMessages == id && preferences.SignatureIdForFollowingMessages == id && preferences.IsSignatureEnabled)
                    continue;

                RememberPreviousChoice(account.Id, id, preferences);
                preferences.SignatureIdForNewMessages = id;
                preferences.SignatureIdForFollowingMessages = id;
                preferences.IsSignatureEnabled = true;
                await accountService.UpdateAccountPreferencesAsync(preferences).ConfigureAwait(false);
                applied++;
            }

            if (applied > 0)
                _logger.Information("[Organization] Company signature applied to {Count} accounts.", applied);

            return applied;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Called when the organization stops making the company signature the default.</summary>
    public async Task RestorePreviousChoicesAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var account in await accountService.GetAccountsAsync().ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var signatures = await signatureService.GetSignaturesAsync(account.Id).ConfigureAwait(false);
                await RestorePreviousChoiceAsync(account.Id, CompanySignatureId.For(account.Id), signatures).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Keeps the account's own choices the first time the company signature replaces them.</summary>
    private void RememberPreviousChoice(Guid accountId, Guid companyId, MailAccountPreferences preferences)
    {
        var key = PreviousChoiceKeyPrefix + accountId.ToString("N");
        if (!string.IsNullOrEmpty(configuration.Get<string>(key, string.Empty)))
            return;

        var choice = string.Join('|',
            Format(preferences.SignatureIdForNewMessages, companyId),
            Format(preferences.SignatureIdForFollowingMessages, companyId),
            preferences.IsSignatureEnabled ? "1" : "0");
        configuration.Set(key, choice);

        static string Format(Guid? id, Guid companyId) => id is { } value && value != companyId ? value.ToString("N") : string.Empty;
    }

    /// <summary>
    /// Puts back the account's own choices where the company signature is still selected. A remembered signature that
    /// was deleted since is left unselected. Without a remembered choice the company pointers are cleared.
    /// </summary>
    private async Task RestorePreviousChoiceAsync(Guid accountId, Guid companyId, IReadOnlyCollection<AccountSignature> signatures)
    {
        var key = PreviousChoiceKeyPrefix + accountId.ToString("N");
        var stored = configuration.Get<string>(key, string.Empty) ?? string.Empty;
        var preferences = await accountService.GetAccountPreferencesAsync(accountId).ConfigureAwait(false);

        if (preferences is not null
            && (preferences.SignatureIdForNewMessages == companyId || preferences.SignatureIdForFollowingMessages == companyId))
        {
            var parts = stored.Split('|');
            Guid? Parse(int index)
                => parts.Length > index && Guid.TryParseExact(parts[index], "N", out var id)
                   && id != companyId && signatures.Any(signature => signature.Id == id)
                    ? id
                    : null;

            if (preferences.SignatureIdForNewMessages == companyId) preferences.SignatureIdForNewMessages = Parse(0);
            if (preferences.SignatureIdForFollowingMessages == companyId) preferences.SignatureIdForFollowingMessages = Parse(1);
            if (parts.Length > 2) preferences.IsSignatureEnabled = parts[2] == "1";

            await accountService.UpdateAccountPreferencesAsync(preferences).ConfigureAwait(false);
        }

        if (stored.Length > 0)
            configuration.Remove(key);
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Services.Organizations;

/// <summary>
/// Mirrors the organization's shared email templates into the local template table, so the composer picker offers
/// them like the user's own. Rows are recognized by <see cref="OrganizationTemplateId"/>; the user's own templates are
/// never touched. The list is read only when the organization's template revision differs from the last one applied.
/// </summary>
public sealed class OrganizationTemplateSynchronizer(
    IEmailTemplateService templateService,
    IWinoAccountApiClient apiClient,
    IConfigurationService configuration)
{
    private const string AppliedRevisionKey = "OrganizationTemplatesRevision";

    private readonly ILogger _logger = Log.ForContext<OrganizationTemplateSynchronizer>();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task SyncAsync(OrganizationState state, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var organizationId = state.IsActive ? state.Organization?.Id : null;
            if (organizationId is null || state.TemplatesRevision == 0)
            {
                await RemoveAllAsync().ConfigureAwait(false);
                configuration.Remove(AppliedRevisionKey);
                return;
            }

            var marker = $"{organizationId.Value:D}:{state.TemplatesRevision}";
            if (configuration.Get(AppliedRevisionKey, string.Empty) == marker)
                return;

            var envelope = await apiClient.GetOrganizationTemplatesAsync(cancellationToken).ConfigureAwait(false);
            if (!envelope.IsSuccess || envelope.Result is null)
            {
                _logger.Warning("[Organization] Shared templates could not be read: {Error}.", envelope.ErrorCode ?? "no result");
                return;
            }

            var server = envelope.Result.Templates ?? [];
            var local = (await templateService.GetEmailTemplatesAsync().ConfigureAwait(false))
                .Where(template => OrganizationTemplateId.IsOrganizationTemplate(template.Id))
                .ToDictionary(template => template.Id);

            var keep = new HashSet<Guid>();
            int added = 0, updated = 0, removed = 0;
            foreach (var template in server)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var id = OrganizationTemplateId.For(template.Id);
                keep.Add(id);

                var name = template.Name ?? string.Empty;
                var description = template.Description ?? string.Empty;
                var subject = template.Subject ?? string.Empty;
                var html = template.Html ?? string.Empty;

                if (!local.TryGetValue(id, out var existing))
                {
                    await templateService.CreateEmailTemplateAsync(new EmailTemplate
                    {
                        Id = id,
                        Name = name,
                        Description = description,
                        Subject = subject,
                        HtmlContent = html
                    }).ConfigureAwait(false);
                    added++;
                }
                else if (existing.Name != name || existing.Description != description || existing.Subject != subject || existing.HtmlContent != html)
                {
                    existing.Name = name;
                    existing.Description = description;
                    existing.Subject = subject;
                    existing.HtmlContent = html;
                    await templateService.UpdateEmailTemplateAsync(existing).ConfigureAwait(false);
                    updated++;
                }
            }

            foreach (var stale in local.Values.Where(template => !keep.Contains(template.Id)))
            {
                await templateService.DeleteEmailTemplateAsync(stale).ConfigureAwait(false);
                removed++;
            }

            configuration.Set(AppliedRevisionKey, $"{organizationId.Value:D}:{envelope.Result.Revision}");

            if (added + updated + removed > 0)
                _logger.Information("[Organization] Shared templates synchronized: {Added} added, {Updated} updated, {Removed} removed.", added, updated, removed);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RemoveAllAsync()
    {
        var removed = 0;
        foreach (var template in await templateService.GetEmailTemplatesAsync().ConfigureAwait(false))
        {
            if (!OrganizationTemplateId.IsOrganizationTemplate(template.Id))
                continue;

            await templateService.DeleteEmailTemplateAsync(template).ConfigureAwait(false);
            removed++;
        }

        if (removed > 0)
            _logger.Information("[Organization] Removed {Count} shared templates.", removed);
    }
}

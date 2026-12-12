#nullable enable
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Services.Organizations;

/// <summary>
/// Keeps the last organization state in memory and in a file under the application data folder, so policies apply at
/// the next start before the API answers. Only <see cref="WinoOrganizationService"/> changes it.
/// </summary>
public sealed class OrganizationPolicyProvider : IOrganizationPolicyProvider
{
    // Batch 1 stored the payload in a setting. Windows LocalSettings values are limited to 8 KB, so a large company
    // signature failed to store; the payload now lives in a file and the old setting is read once and removed.
    private const string LegacyPayloadKey = "OrganizationStatePayload";
    private const string AccountKey = "OrganizationStateAccountId";
    private const string FileName = "organization-state.json";

    private readonly IConfigurationService _configuration;
    private readonly IApplicationConfiguration _applicationConfiguration;
    private readonly ILogger _logger = Log.ForContext<OrganizationPolicyProvider>();
    private readonly object _gate = new();
    private OrganizationState _current = OrganizationState.None;
    private string _payloadJson = string.Empty;
    private bool _loaded;

    public OrganizationPolicyProvider(IConfigurationService configuration, IApplicationConfiguration applicationConfiguration)
    {
        _configuration = configuration;
        _applicationConfiguration = applicationConfiguration;
    }

    public OrganizationState Current
    {
        get
        {
            lock (_gate)
            {
                EnsureLoaded();
                return _current;
            }
        }
    }

    public event EventHandler? Changed;

    /// <summary>Stores <paramref name="state"/>; returns false when it equals what is already held.</summary>
    public bool Update(OrganizationState state)
    {
        var json = Serialize(state.Payload);
        lock (_gate)
        {
            EnsureLoaded();
            if (json == _payloadJson && state.WinoAccountId == _current.WinoAccountId)
                return false;

            _current = state;
            _payloadJson = json;
        }

        try
        {
            if (state.Payload is null || state.WinoAccountId is null)
            {
                DeleteFile();
                _configuration.Remove(AccountKey);
            }
            else
            {
                WriteFile(json);
                _configuration.Set(AccountKey, state.WinoAccountId.Value.ToString("D"));
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[Organization] Could not store the organization state.");
            ForgetStoredState();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void EnsureLoaded()
    {
        if (_loaded)
            return;

        if (string.IsNullOrWhiteSpace(_applicationConfiguration.ApplicationDataFolderPath))
            return;

        _loaded = true;
        (_current, _payloadJson) = Load();
    }

    private (OrganizationState State, string Json) Load()
    {
        try
        {
            var accountText = _configuration.Get<string>(AccountKey, string.Empty);
            var json = ReadFile() ?? MigrateLegacyPayload();
            if (string.IsNullOrEmpty(json) || !Guid.TryParse(accountText, out var accountId))
                return (OrganizationState.None, string.Empty);

            var payload = JsonSerializer.Deserialize(json, OrganizationStateJsonContext.Default.OrganizationStateDto);
            return payload is null
                ? (OrganizationState.None, string.Empty)
                : (new OrganizationState(accountId, payload), json);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[Organization] The stored organization state could not be read and is ignored.");
            return (OrganizationState.None, string.Empty);
        }
    }

    private string? MigrateLegacyPayload()
    {
        var legacy = _configuration.Get<string>(LegacyPayloadKey, string.Empty);
        if (string.IsNullOrEmpty(legacy))
            return null;

        try
        {
            WriteFile(legacy);
            _configuration.Remove(LegacyPayloadKey);
        }
        catch (Exception ex)
        {
            // The setting stays, so the next start can still apply it and try the move again.
            _logger.Warning(ex, "[Organization] Could not move the stored organization state to a file.");
        }

        return legacy;
    }

    private string FilePath => Path.Combine(_applicationConfiguration.ApplicationDataFolderPath, FileName);

    private string? ReadFile()
        => File.Exists(FilePath) ? File.ReadAllText(FilePath) : null;

    private void WriteFile(string json)
    {
        var temporaryPath = FilePath + ".tmp";
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, FilePath, overwrite: true);
    }

    /// <summary>An older stored state must never load after a newer one failed to store.</summary>
    private void ForgetStoredState()
    {
        try
        {
            DeleteFile();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[Organization] Could not remove the stored organization state.");
        }

        try
        {
            _configuration.Remove(AccountKey);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[Organization] Could not remove the stored organization account.");
        }
    }

    private void DeleteFile()
    {
        if (File.Exists(FilePath))
            File.Delete(FilePath);
    }

    private static string Serialize(OrganizationStateDto? payload)
        => payload is null ? string.Empty : JsonSerializer.Serialize(payload, OrganizationStateJsonContext.Default.OrganizationStateDto);
}

[JsonSerializable(typeof(OrganizationStateDto))]
[JsonSerializable(typeof(OrganizationMemberIntelligenceDto))]
[JsonSerializable(typeof(OrganizationBillingNoticeDto))]
internal sealed partial class OrganizationStateJsonContext : JsonSerializerContext;

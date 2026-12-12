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
/// Keeps the offboarding notice in a file beside the organization state. A long domain list would not fit a Windows
/// LocalSettings value. A notice older than <see cref="Lifetime"/> is dropped when read.
/// </summary>
public sealed class OrganizationOffboardingStore
{
    private const string FileName = "organization-offboarding.json";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    private readonly IApplicationConfiguration _applicationConfiguration;
    private readonly ILogger _logger = Log.ForContext<OrganizationOffboardingStore>();
    private readonly object _gate = new();
    private OrganizationOffboardingNotice? _notice;
    private bool _loaded;

    public OrganizationOffboardingStore(IApplicationConfiguration applicationConfiguration)
    {
        _applicationConfiguration = applicationConfiguration;
    }

    public OrganizationOffboardingNotice? Current
    {
        get
        {
            lock (_gate)
            {
                EnsureLoaded();
                if (_notice is not null && DateTimeOffset.UtcNow - _notice.DetectedUtc > Lifetime)
                    SetCore(null);

                return _notice;
            }
        }
    }

    public void Set(OrganizationOffboardingNotice? notice)
    {
        lock (_gate)
        {
            EnsureLoaded();
            SetCore(notice);
        }
    }

    private void SetCore(OrganizationOffboardingNotice? notice)
    {
        _notice = notice;

        if (string.IsNullOrWhiteSpace(_applicationConfiguration.ApplicationDataFolderPath))
            return;

        try
        {
            if (notice is null)
            {
                if (File.Exists(FilePath))
                    File.Delete(FilePath);
                return;
            }

            var temporaryPath = FilePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(notice, OrganizationOffboardingJsonContext.Default.OrganizationOffboardingNotice));
            File.Move(temporaryPath, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[Organization] Could not store the offboarding notice.");
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded || string.IsNullOrWhiteSpace(_applicationConfiguration.ApplicationDataFolderPath))
            return;

        _loaded = true;
        try
        {
            if (File.Exists(FilePath))
                _notice = JsonSerializer.Deserialize(File.ReadAllText(FilePath), OrganizationOffboardingJsonContext.Default.OrganizationOffboardingNotice);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[Organization] The stored offboarding notice could not be read and is ignored.");
            _notice = null;
        }
    }

    private string FilePath => Path.Combine(_applicationConfiguration.ApplicationDataFolderPath, FileName);
}

[JsonSerializable(typeof(OrganizationOffboardingNotice))]
internal sealed partial class OrganizationOffboardingJsonContext : JsonSerializerContext;

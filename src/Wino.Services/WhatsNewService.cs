using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.WhatsNew;

namespace Wino.Services;

/// <summary>
/// Reads the per-version release notes bundled under Assets\WhatsNew and tracks the version the
/// What's New window was last opened for.
/// </summary>
public class WhatsNewService : IWhatsNewService
{
    /// <summary>
    /// Stored through IConfigurationService rather than IPreferencesService, so settings
    /// import/export does not carry the seen state to another machine.
    /// </summary>
    internal const string LastOpenedVersionKey = "WhatsNew_LastOpenedVersion";

    private readonly ILogger _logger = Log.ForContext<WhatsNewService>();
    private readonly IConfigurationService _configurationService;
    private readonly IAppMetadataService _appMetadataService;
    private readonly string _releaseNotesDirectory;

    private IReadOnlyList<WhatsNewRelease>? _releases;

    public WhatsNewService(IConfigurationService configurationService, IAppMetadataService appMetadataService)
        : this(configurationService, appMetadataService, Path.Combine(AppContext.BaseDirectory, "Assets", "WhatsNew"))
    {
    }

    /// <summary>For heads whose packaged files are not beside the assemblies (Android extracts them from the APK).</summary>
    public WhatsNewService(IConfigurationService configurationService,
                             IAppMetadataService appMetadataService,
                             string releaseNotesDirectory)
    {
        _configurationService = configurationService;
        _appMetadataService = appMetadataService;
        _releaseNotesDirectory = releaseNotesDirectory;
    }

    public async Task<IReadOnlyList<WhatsNewRelease>> GetReleasesAsync()
    {
        // The notes are package content and cannot change while the app runs.
        if (_releases != null)
            return _releases;

        var releases = new List<WhatsNewRelease>();

        if (Directory.Exists(_releaseNotesDirectory))
        {
            foreach (var path in Directory.EnumerateFiles(_releaseNotesDirectory, "*.json"))
            {
                var release = await ReadReleaseAsync(path).ConfigureAwait(false);
                if (release != null)
                    releases.Add(release);
            }
        }

        _releases = releases
            .OrderByDescending(release => release.ParsedVersion)
            .ToList();

        return _releases;
    }

    public async Task<bool> ShouldShowShellEntryAsync()
    {
        if (!WhatsNewRelease.TryNormalizeVersion(_appMetadataService.AppVersion, out var currentVersion))
            return false;

        var releases = await GetReleasesAsync().ConfigureAwait(false);
        if (!releases.Any(release => release.ParsedVersion == currentVersion))
            return false;

        var lastOpened = _configurationService.Get(LastOpenedVersionKey, string.Empty);
        return !WhatsNewRelease.TryNormalizeVersion(lastOpened, out var lastOpenedVersion)
               || lastOpenedVersion < currentVersion;
    }

    public void MarkOpenedForCurrentVersion()
    {
        if (!WhatsNewRelease.TryNormalizeVersion(_appMetadataService.AppVersion, out var currentVersion))
            return;

        _configurationService.Set(LastOpenedVersionKey, currentVersion.ToString());
    }

    /// <summary>
    /// The desktop platform key used by the notes' "platforms" lists and picture folders. iOS, iPadOS and Android
    /// have no pictures or platform lists of their own yet, so they show every feature with the shared picture.
    /// </summary>
    private static readonly string? CurrentPlatform =
        OperatingSystem.IsWindows() ? "windows"
        : OperatingSystem.IsMacOS() ? "macos"
        : OperatingSystem.IsLinux() ? "linux"
        : null;

    private static bool IsOnThisPlatform(WhatsNewFeature feature)
        => CurrentPlatform == null
           || feature.Platforms.Count == 0
           || feature.Platforms.Any(platform => string.Equals(platform, CurrentPlatform, StringComparison.OrdinalIgnoreCase));

    /// <summary>Windows owns the pictures beside the notes; macOS and Linux use theirs from a folder named after the platform.</summary>
    private string ResolveImage(string image)
    {
        if (string.IsNullOrWhiteSpace(image) || CurrentPlatform is null or "windows")
            return image;

        return File.Exists(Path.Combine(_releaseNotesDirectory, CurrentPlatform, image))
            ? $"{CurrentPlatform}/{image}"
            : image;
    }

    private async Task<WhatsNewRelease?> ReadReleaseAsync(string path)
    {
        try
        {
            var json = await File.ReadAllTextAsync(path).ConfigureAwait(false);
            var release = JsonSerializer.Deserialize(json, BasicTypesJsonContext.Default.WhatsNewRelease);

            if (release?.ParsedVersion == null)
            {
                _logger.Warning("Skipping What's New file {File}: the version is missing or invalid.", Path.GetFileName(path));
                return null;
            }

            release.Features = release.Features
                .Where(feature => !string.IsNullOrWhiteSpace(feature.Title) && IsOnThisPlatform(feature))
                .ToList();

            foreach (var feature in release.Features)
                feature.Image = ResolveImage(feature.Image);

            return release;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Skipping What's New file {File}: it could not be read.", Path.GetFileName(path));
            return null;
        }
    }
}

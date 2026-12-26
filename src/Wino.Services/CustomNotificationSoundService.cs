#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Notifications;

namespace Wino.Services;

public sealed class CustomNotificationSoundService(
    IPreferencesService preferencesService,
    IApplicationConfiguration applicationConfiguration,
    IApplicationResourceResolver resourceResolver) : ICustomNotificationSoundService
{
    private const string SoundFolderName = "NotificationSounds";

    private static readonly CustomNotificationSoundJsonContext JsonContext = new(new JsonSerializerOptions
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });

    private readonly IPreferencesService _preferencesService = preferencesService;
    private readonly IApplicationConfiguration _applicationConfiguration = applicationConfiguration;
    private readonly IApplicationResourceResolver _resourceResolver = resourceResolver;
    private readonly ILogger _logger = Log.ForContext<CustomNotificationSoundService>();

    private string SoundFolderPath => Path.Combine(_applicationConfiguration.ApplicationDataFolderPath, SoundFolderName);

    public IReadOnlyList<CustomNotificationSoundRule> GetRules()
    {
        var json = _preferencesService.CustomNotificationSoundRules;

        if (string.IsNullOrWhiteSpace(json))
            return Array.Empty<CustomNotificationSoundRule>();

        try
        {
            var rules = JsonSerializer.Deserialize(json, JsonContext.ListCustomNotificationSoundRule) ?? [];

            return rules.Where(IsValid).ToList();
        }
        catch (JsonException ex)
        {
            _logger.Warning(ex, "The stored custom notification sound rules could not be read.");
            return Array.Empty<CustomNotificationSoundRule>();
        }
    }

    public void SaveRules(IReadOnlyList<CustomNotificationSoundRule> rules)
    {
        _preferencesService.CustomNotificationSoundRules = rules.Count == 0
            ? string.Empty
            : JsonSerializer.Serialize(rules.ToList(), JsonContext.ListCustomNotificationSoundRule);

        DeleteUnusedSoundFiles(rules);
    }

    public async Task<string> ImportSoundFileAsync(string sourcePath, CancellationToken cancellationToken = default)
    {
        var content = await File.ReadAllBytesAsync(sourcePath, cancellationToken).ConfigureAwait(false);

        // Named after its content, so choosing the same file twice, or on another device with the same rules, gives the same name.
        var fileName = Convert.ToHexStringLower(SHA256.HashData(content).AsSpan(0, 8)) + Path.GetExtension(sourcePath).ToLowerInvariant();
        var destinationPath = Path.Combine(SoundFolderPath, fileName);

        if (File.Exists(destinationPath))
            return fileName;

        Directory.CreateDirectory(SoundFolderPath);

        var temporaryPath = destinationPath + ".tmp";
        await File.WriteAllBytesAsync(temporaryPath, content, cancellationToken).ConfigureAwait(false);
        File.Move(temporaryPath, destinationPath, overwrite: true);

        return fileName;
    }

    public string? GetSoundFilePath(string? fileName)
    {
        // Rules can come from a backup file, so a stored name never leads out of the sound folder.
        if (string.IsNullOrWhiteSpace(fileName) || Path.GetFileName(fileName) != fileName)
            return null;

        var path = Path.Combine(SoundFolderPath, fileName);

        return File.Exists(path) ? path : null;
    }

    public Uri? GetSoundFileUri(string? fileName)
        => GetSoundFilePath(fileName) == null ? null : _resourceResolver.ResolveLocalResource($"{SoundFolderName}/{fileName}");

    private static bool IsValid(CustomNotificationSoundRule? rule)
        => rule is { Value: not null }
           && Enum.IsDefined(rule.Condition)
           && (rule.Sound is not { } sound || Enum.IsDefined(sound));

    private void DeleteUnusedSoundFiles(IReadOnlyList<CustomNotificationSoundRule> rules)
    {
        try
        {
            if (!Directory.Exists(SoundFolderPath))
                return;

            var usedNames = rules.Select(rule => rule.SoundFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var path in Directory.EnumerateFiles(SoundFolderPath))
            {
                if (!usedNames.Contains(Path.GetFileName(path)))
                    File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warning(ex, "Unused custom notification sound files could not be deleted.");
        }
    }
}

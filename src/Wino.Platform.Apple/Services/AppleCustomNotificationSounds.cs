using AudioToolbox;
using AVFoundation;
using Foundation;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Notifications;

namespace Wino.Platform.Apple.Services;

/// <summary>
/// The sound of the first custom notification rule a new mail meets. The user's own files are converted for the
/// notification center, which plays only linear PCM files shorter than 30 seconds from the container's Library/Sounds.
/// </summary>
public sealed class AppleCustomNotificationSounds
{
    private const string CopyExtension = ".caf";
    private const double MaximumSeconds = 29;
    private const uint BufferFrames = 16384;

    private readonly ICustomNotificationSoundService _rules;
    private readonly AppleNotificationSounds _sounds;
    private readonly SemaphoreSlim _copyLock = new(1, 1);

    public AppleCustomNotificationSounds(ICustomNotificationSoundService rules, AppleNotificationSounds sounds, IPreferencesService preferences)
    {
        _rules = rules;
        _sounds = sounds;
        preferences.PreferenceChanged += (_, name) =>
        {
            if (name == nameof(IPreferencesService.CustomNotificationSoundRules)) _ = Task.Run(SynchronizeCopiesAsync);
        };
    }

    /// <summary>
    /// The sound for <see cref="AppleNotificationSounds.CreateNotificationSound"/>, or null when the normal sound applies:
    /// no rule matches, or the rule's own file is missing or unreadable.
    /// </summary>
    public async Task<string?> ResolveAsync(string? fromAddress, string? subject)
    {
        if (CustomNotificationSoundMatcher.Match(_rules.GetRules(), fromAddress, subject) is not { } rule) return null;
        return await PrepareAsync(rule).ConfigureAwait(false);
    }

    private async Task<string?> PrepareAsync(CustomNotificationSoundRule rule)
    {
        // A Mac sound without a Windows counterpart is stored as a file, but the Mac's notification center finds it only by
        // its name: it never looks for the converted copy in the app container.
        var sound = rule.Sound is { } soundEvent ? AppleNotificationSounds.Map(soundEvent)
            : _sounds.IsSystemSound(rule.SoundFileTitle) ? rule.SoundFileTitle
            : null;
        if (sound is not null)
        {
            await _sounds.PrepareAsync(sound).ConfigureAwait(false);
            return sound;
        }

        if (_rules.GetSoundFilePath(rule.SoundFileName) is not { } source) return null;

        var copy = CopyName(source);
        var target = Path.Combine(AppleNotificationSounds.ContainerSoundsFolder, copy);
        await _copyLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!File.Exists(target))
            {
                await Task.Run(() => Convert(source, target)).ConfigureAwait(false);
                // The first copy can replace the linked sounds folder, which already had the chosen Mac sounds.
                _sounds.PrepareConfiguredSounds();
            }
            return copy;
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "Could not prepare a custom notification sound file.");
            return null;
        }
        finally
        {
            _copyLock.Release();
        }
    }

    private async Task SynchronizeCopiesAsync()
    {
        try
        {
            var rules = _rules.GetRules();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in rules)
            {
                if (await PrepareAsync(rule).ConfigureAwait(false) is { } sound) used.Add(sound);
            }

            if (!Directory.Exists(AppleNotificationSounds.ContainerSoundsFolder)) return;
            foreach (var path in Directory.EnumerateFiles(AppleNotificationSounds.ContainerSoundsFolder, AppleNotificationSounds.CustomCopyPrefix + "*"))
            {
                if (!used.Contains(Path.GetFileName(path))) File.Delete(path);
            }
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "Could not update the custom notification sound copies.");
        }
    }

    private static string CopyName(string source)
        => AppleNotificationSounds.CustomCopyPrefix + Path.GetFileNameWithoutExtension(source) + CopyExtension;

    private static void Convert(string source, string target)
    {
        AppleNotificationSounds.EnsureContainerSoundsFolder();
        var temporary = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + CopyExtension);
        try
        {
            WritePcm(source, temporary);
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void WritePcm(string source, string target)
    {
        using var input = new AVAudioFile(NSUrl.FromFilename(source), out var error);
        ThrowIfFailed(error);
        var format = input.ProcessingFormat;
        var settings = new AudioSettings
        {
            Format = AudioFormatType.LinearPCM,
            SampleRate = (float)format.SampleRate,
            NumberChannels = (int)format.ChannelCount,
            LinearPcmBitDepth = 16,
            LinearPcmFloat = false,
            LinearPcmBigEndian = false
        };
        using var output = new AVAudioFile(NSUrl.FromFilename(target), settings, out error);
        ThrowIfFailed(error);
        using var buffer = new AVAudioPcmBuffer(format, BufferFrames);

        var remaining = Math.Min(input.Length, (long)(format.SampleRate * MaximumSeconds));
        while (remaining > 0)
        {
            input.ReadIntoBuffer(buffer, (uint)Math.Min(remaining, BufferFrames), out error);
            ThrowIfFailed(error);
            if (buffer.FrameLength == 0) break;
            output.WriteFromBuffer(buffer, out error);
            ThrowIfFailed(error);
            remaining -= buffer.FrameLength;
        }

        if (output.Length == 0) throw new InvalidDataException("The sound file has no audio.");
    }

    private static void ThrowIfFailed(NSError? error)
    {
        if (error is not null) throw new NSErrorException(error);
    }
}

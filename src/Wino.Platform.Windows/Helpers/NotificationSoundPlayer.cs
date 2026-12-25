using System;
using System.Runtime.InteropServices;
using Serilog;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Wino.Core.Domain.Enums;

namespace Wino.Platform.Windows.Helpers;

public static class NotificationSoundPlayer
{
    private const uint SoundAsync = 0x0001;
    private const uint SoundNoDefault = 0x0002;
    private const uint SoundAlias = 0x00010000;

    private static readonly Lazy<MediaPlayer> FilePlayer = new(CreateFilePlayer);

    public static void Play(NotificationSoundEvent soundEvent)
    {
        StopFile();

        if (soundEvent == NotificationSoundEvent.None)
            return;

        var soundAlias = soundEvent switch
        {
            NotificationSoundEvent.IM => "Notification.IM",
            NotificationSoundEvent.Mail => "Notification.Mail",
            NotificationSoundEvent.Reminder => "Notification.Reminder",
            NotificationSoundEvent.SMS => "Notification.SMS",
            _ => "Notification.Default"
        };

        PlaySound(soundAlias, IntPtr.Zero, SoundAsync | SoundNoDefault | SoundAlias);
    }

    /// <summary>Plays a WAV or MP3 file. A file that cannot be opened stays silent.</summary>
    public static async void PlayFile(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);

            FilePlayer.Value.Source = MediaSource.CreateFromStorageFile(file);
            FilePlayer.Value.Play();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not play a custom notification sound file.");
        }
    }

    /// <summary>
    /// Plays the sound of a toast that was shown muted. Windows hides toasts while an app is full screen or a
    /// presentation runs, and then the file stays silent too. Do not disturb is not readable here, so the file
    /// still plays while it is on.
    /// </summary>
    public static void PlayFileWithToast(string path)
    {
        if (SHQueryUserNotificationState(out var state) == 0 && state != UserNotificationStateAcceptsNotifications)
            return;

        PlayFile(path);
    }

    public static void StopFile()
    {
        if (FilePlayer.IsValueCreated)
            FilePlayer.Value.Source = null;
    }

    private static MediaPlayer CreateFilePlayer()
    {
        var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Alerts };

        // Otherwise the preview appears in the Windows media controls.
        player.CommandManager.IsEnabled = false;

        return player;
    }

    private const int UserNotificationStateAcceptsNotifications = 5;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string soundName, IntPtr moduleHandle, uint flags);
}

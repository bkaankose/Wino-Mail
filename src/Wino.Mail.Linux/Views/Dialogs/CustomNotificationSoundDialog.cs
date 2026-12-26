using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Notifications;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Platform.Linux.Notifications;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>A custom notification sound rule: one condition and one sound (Windows CustomNotificationSoundDialog).</summary>
internal static class CustomNotificationSoundDialog
{
    private sealed record SoundEntry(string Title, NotificationSoundEvent? Sound, string? FilePath);

#if DEBUG
    private static (Adw.ComboRow Condition, Adw.EntryRow Value, Adw.ComboRow Sound, Gtk.Button Play, FormDialog Form)? _open;

    internal static string DebugDescribe()
        => _open is { } open
            ? $"title={open.Form.Dialog.GetTitle()} condition={open.Condition.GetSelected()} value={open.Value.GetText()} sound={open.Sound.GetSelected()}/{open.Sound.GetModel()?.GetNItems()} "
              + $"selected={(open.Sound.GetSelectedItem() as Gtk.StringObject)?.GetString()} error={open.Form.ErrorText}"
            : "closed";

    internal static bool DebugSet(string field, string value)
    {
        if (_open is not { } open) return false;
        switch (field)
        {
            case "condition": open.Condition.SetSelected(value == "subject" ? 1u : 0u); break;
            case "value": open.Value.SetText(value); break;
            case "sound": open.Sound.SetSelected(uint.Parse(value, System.Globalization.CultureInfo.InvariantCulture)); break;
            case "play": open.Play.Activate(); break;
            case "save": open.Form.DebugConfirm(); break;
            default: return false;
        }
        return true;
    }
#endif

    /// <summary>Main thread only.</summary>
    public static async Task<CustomNotificationSoundDraft?> PresentAsync(Gtk.Window owner, CustomNotificationSoundDraft? current, LinuxNotificationSounds player)
    {
        var form = new FormDialog(current is null ? Translator.NotificationSettings_Mail_Custom_Add : Translator.NotificationSettings_Mail_Custom_Edit, null, Translator.Buttons_Save);
        form.Content.SetSizeRequest(336, -1);
        var group = form.AddGroup();

        var condition = WinoSettingsRows.Combo(Translator.NotificationSettings_Mail_Custom_Condition);
        condition.SetModel(Gtk.StringList.New([Translator.NotificationSettings_Mail_Custom_Sender, Translator.NotificationSettings_Mail_Custom_SubjectContains]));
        condition.SetSelected(current?.Condition == CustomNotificationSoundCondition.SubjectContains ? 1u : 0u);
        group.Add(condition);

        var value = WinoSettingsRows.Entry(Translator.NotificationSettings_Mail_Custom_Value);
        value.SetText(current?.Value ?? string.Empty);
        value.SetActivatesDefault(true);
        group.Add(value);

        var sounds = NotificationSoundOption.CreateAll().Select(static option => new SoundEntry(option.DisplayText, option.Value, null)).ToList();
        if (current is { Sound: null }) sounds.Add(new SoundEntry(current.SoundFileTitle ?? string.Empty, null, current.SoundFilePath));
        var selected = current is null
            ? sounds.First(static entry => entry.Sound == NotificationSoundEvent.Mail)
            : sounds.First(entry => entry.Sound == current.Sound);

        var sound = WinoSettingsRows.Combo(Translator.NotificationSound_Title);
        group.Add(sound);
        var play = WinoSettingsRows.Suffix(sound, WinoIcons.Button(WinoIconGlyph.Play, Translator.NotificationSound_Play));

        CustomNotificationSoundCondition Condition()
            => condition.GetSelected() == 1 ? CustomNotificationSoundCondition.SubjectContains : CustomNotificationSoundCondition.Sender;

        void UpdateHint() => value.SetTooltipText(Condition() == CustomNotificationSoundCondition.Sender ? Translator.NotificationSettings_Mail_Custom_SenderPlaceholder : null);

        var applying = false;
        void ShowSounds()
        {
            applying = true;
            try
            {
                sound.SetModel(Gtk.StringList.New([.. sounds.Select(static entry => entry.Title), Translator.NotificationSettings_Mail_Custom_ChooseFile]));
                sound.SetSelected((uint)sounds.IndexOf(selected));
            }
            finally { applying = false; }
        }

        async Task PlayAsync()
        {
            form.ShowError(null);
            if (selected.Sound is { } builtIn) await player.PlayAsync(LinuxNotificationSounds.Map(builtIn));
            else if (selected.FilePath is not { } path || !await player.PreviewFileAsync(path)) form.ShowError(Translator.Linux_NotificationSound_FileNotPlayable);
        }

        async Task ChooseFileAsync()
        {
            if (await FilePickers.OpenAsync(owner, false, FilePickers.Extensions(LinuxNotificationSounds.FileExtensions)) is not [var path, ..]) return;
            if (!await player.PreviewFileAsync(path))
            {
                form.ShowError(Translator.Linux_NotificationSound_FileNotPlayable);
                return;
            }
            form.ShowError(null);
            sounds.RemoveAll(static entry => entry.Sound is null);
            sounds.Add(selected = new SoundEntry(Path.GetFileName(path), null, path));
            ShowSounds();
        }

        void Observe(Task task) => _ = task.ContinueWith(static failed => Serilog.Log.Error(failed.Exception, "A notification sound could not be previewed."),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        ShowSounds();
        UpdateHint();
        form.CanConfirm = () => !string.IsNullOrWhiteSpace(value.GetText());
        form.Own(GtkSignals.OnChanged(value, form.Refresh));
        form.Own(GtkSignals.OnNotify(condition, "selected", UpdateHint));
        form.Own(GtkSignals.OnClicked(play, () => Observe(PlayAsync())));
        form.Own(GtkSignals.OnNotify(sound, "selected", () =>
        {
            var index = (int)sound.GetSelected();
            if (applying || index < 0) return;
            if (index < sounds.Count)
            {
                selected = sounds[index];
                Observe(PlayAsync());
                return;
            }
            // "Choose a file…" is a command: the row goes back to the sound in use while the picker is open.
            applying = true;
            try { sound.SetSelected((uint)sounds.IndexOf(selected)); }
            finally { applying = false; }
            Observe(ChooseFileAsync());
        }));
        form.SetInitialFocus(value);
#if DEBUG
        _open = (condition, value, sound, play, form);
#endif
        bool confirmed;
        try { confirmed = await form.PresentAsync(owner); }
        finally
        {
            player.StopPreview();
#if DEBUG
            _open = null;
#endif
        }
        return confirmed
            ? new CustomNotificationSoundDraft(Condition(), value.GetText().Trim(), selected.Sound, selected.FilePath, selected.Sound is null ? selected.Title : null)
            : null;
    }
}

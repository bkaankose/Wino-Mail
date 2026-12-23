using AppKit;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Notifications;
using Wino.Mail.MacOS.Views.Dialogs;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>The custom notification rule sheet (Windows CustomNotificationSoundDialog).</summary>
public sealed partial class AppKitDialogService
{
    private const string SystemSoundsFolder = "/System/Library/Sounds";
    private static readonly string[] SoundFileTypes = ["wav", "mp3", "aiff", "aif", "caf"];

    /// <summary>An entry of the sound list: one of the Mac's sounds (with its id) or the user's own file.</summary>
    private sealed record CustomSoundOption(string Title, NotificationSoundEvent? Sound, string? FilePath, string? SoundId);

    public Task<CustomNotificationSoundDraft?> ShowCustomNotificationSoundDialogAsync(CustomNotificationSoundDraft? current)
        => PresentAsync<CustomNotificationSoundDraft?>(async window =>
    {
        var sounds = services!.GetRequiredService<INotificationSoundProvider>();
        var form = new FormSheet(current is null ? Translator.NotificationSettings_Mail_Custom_Add : Translator.NotificationSettings_Mail_Custom_Edit,
            null, Translator.Buttons_Save, 440);

        var condition = form.AddPopUp(Translator.NotificationSettings_Mail_Custom_Condition,
            [Translator.NotificationSettings_Mail_Custom_Sender, Translator.NotificationSettings_Mail_Custom_SubjectContains],
            current?.Condition == CustomNotificationSoundCondition.SubjectContains ? 1 : 0);
        var value = form.AddTextField(Translator.NotificationSettings_Mail_Custom_Value, current?.Value);

        void UpdatePlaceholder() => value.PlaceholderString = condition.IndexOfSelectedItem == 0
            ? Translator.NotificationSettings_Mail_Custom_SenderPlaceholder
            : string.Empty;
        condition.Activated += (_, _) => UpdatePlaceholder();
        UpdatePlaceholder();

        var options = CreateSoundOptions(sounds);
        CustomSoundOption selected;
        CustomSoundOption? ownFile = null;
        if (current is null)
            selected = options.First(option => option.Sound == NotificationSoundEvent.Mail);
        else if (current.Sound is { } sound)
            selected = options.FirstOrDefault(option => option.Sound == sound) ?? options[0];
        else if (options.FirstOrDefault(option => option.Sound is null && option.Title == current.SoundFileTitle) is { } system)
        {
            // The rule keeps its imported copy while the sound is not changed.
            selected = system with { FilePath = current.SoundFilePath };
            options[options.IndexOf(system)] = selected;
        }
        else
            selected = ownFile = new CustomSoundOption(current.SoundFileTitle ?? string.Empty, null, current.SoundFilePath, null);

        var popUp = new NSPopUpButton { PullsDown = false, TranslatesAutoresizingMaskIntoConstraints = false };
        popUp.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        popUp.WidthAnchor.ConstraintGreaterThanOrEqualTo(210).Active = true;
        WinoAccessibility.Label(popUp, Translator.NotificationSound_Title);
        var entries = new List<CustomSoundOption?>();
        var chooseFileIndex = 0;

        void FillSounds()
        {
            popUp.Menu!.RemoveAllItems();
            entries.Clear();
            void Add(CustomSoundOption option)
            {
                popUp.Menu.AddItem(new NSMenuItem(option.Title));
                entries.Add(option);
            }
            void AddSeparator()
            {
                popUp.Menu.AddItem(NSMenuItem.SeparatorItem);
                entries.Add(null);
            }

            foreach (var option in options.Take(2)) Add(option);
            AddSeparator();
            foreach (var option in options.Skip(2)) Add(option);
            AddSeparator();
            if (ownFile is not null) Add(ownFile);
            chooseFileIndex = entries.Count;
            popUp.Menu.AddItem(new NSMenuItem(Translator.NotificationSettings_Mail_Custom_ChooseFile));
            popUp.SelectItem(entries.IndexOf(selected));
        }

        FillSounds();

        NSSound? preview = null;
        void StopPreview()
        {
            preview?.Stop();
            preview?.Dispose();
            preview = null;
        }
        void Play()
        {
            StopPreview();
            if (selected.SoundId is { } id)
            {
                _ = sounds.PlayAsync(id);
                return;
            }
            if (selected.FilePath is not { } path || !File.Exists(path)) return;
            preview = new NSSound(path, byRef: true);
            preview.Play();
        }

        popUp.Activated += async (_, _) =>
        {
            try
            {
                if (popUp.IndexOfSelectedItem != chooseFileIndex)
                {
                    if (entries[(int)popUp.IndexOfSelectedItem] is { } option) selected = option;
                    Play();
                    return;
                }

                if (await PickSoundFileAsync(form.Window) is { } path)
                    selected = ownFile = new CustomSoundOption(Path.GetFileName(path), null, path, null);
                FillSounds();
            }
            catch (Exception exception) { error(exception); }
        };

        var play = new NSButton
        {
            BezelStyle = NSBezelStyle.Rounded,
            Image = WinoIcons.Image(WinoIconGlyph.Play, 14, null, Translator.NotificationSound_Play),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ToolTip = Translator.NotificationSound_Play,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(play, Translator.NotificationSound_Play);
        play.Activated += (_, _) => Play();
        var soundRow = WinoLayout.HStack(WinoStyle.Space2, popUp, play);
        soundRow.Alignment = NSLayoutAttribute.CenterY;
        form.AddRow(Translator.NotificationSound_Title, soundRow);

        form.CanConfirm = () => !string.IsNullOrWhiteSpace(value.StringValue);

        var confirmed = await form.PresentAsync(window);
        StopPreview();
        if (!confirmed) return null;

        return new CustomNotificationSoundDraft(
            condition.IndexOfSelectedItem == 1 ? CustomNotificationSoundCondition.SubjectContains : CustomNotificationSoundCondition.Sender,
            value.StringValue.Trim(),
            selected.Sound,
            selected.Sound is null ? selected.FilePath : null,
            selected.Sound is null ? selected.Title : null);
    });

    /// <summary>
    /// Default, None, then the Mac's alert sounds. The four that stand for a Windows sound are stored as that sound, so
    /// the rule works on every device; the others are stored like the user's own file.
    /// </summary>
    private static List<CustomSoundOption> CreateSoundOptions(INotificationSoundProvider sounds)
    {
        var events = Enum.GetValues<NotificationSoundEvent>().ToLookup(sounds.MapSoundEvent, StringComparer.OrdinalIgnoreCase);
        return sounds.Choices
            .OrderBy(choice => choice.IsDefaultOrNone ? 0 : 1)
            .Select(choice => events[choice.Id].Any()
                ? new CustomSoundOption(choice.DisplayName, events[choice.Id].First(), null, choice.Id)
                : new CustomSoundOption(choice.DisplayName, null, Path.Combine(SystemSoundsFolder, choice.Id + ".aiff"), choice.Id))
            .ToList();
    }

    private static Task<string?> PickSoundFileAsync(NSWindow sheet)
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.CanChooseDirectories = false;
        panel.CanChooseFiles = true;
        panel.AllowsMultipleSelection = false;
#pragma warning disable CA1422 // AllowedFileTypes keeps extension filters simple; UTType mapping is not needed here.
        panel.AllowedFileTypes = SoundFileTypes;
#pragma warning restore CA1422
        var completion = new TaskCompletionSource<string?>();
        panel.BeginSheet(sheet, response =>
        {
            completion.TrySetResult((long)response == 1 ? panel.Url?.Path : null);
            panel.Dispose();
        });
        return completion.Task;
    }
}

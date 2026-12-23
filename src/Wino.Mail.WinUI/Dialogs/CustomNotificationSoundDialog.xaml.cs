using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Notifications;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Platform.Windows.Helpers;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>A sound of the dialog's list: a built-in one, the user's file, or the "Choose a file…" entry.</summary>
public sealed partial class CustomNotificationSoundDialogOption(string displayText, NotificationSoundEvent? sound, bool isFile, string? filePath)
{
    public string DisplayText { get; } = displayText;

    public NotificationSoundEvent? Sound { get; } = sound;

    public bool IsFile { get; } = isFile;

    public string? FilePath { get; } = filePath;

    public bool IsChooseFile => Sound == null && !IsFile;

    public override string ToString() => DisplayText;
}

public sealed partial class CustomNotificationSoundDialog : ContentDialog
{
    private readonly Func<Task<string?>> _pickSoundFileAsync;
    private readonly CustomNotificationSoundDialogOption _chooseFileOption =
        new(Translator.NotificationSettings_Mail_Custom_ChooseFile, null, isFile: false, filePath: null);

    private CustomNotificationSoundDialogOption _lastSound;

    public CustomNotificationSoundDialog(CustomNotificationSoundDraft? current, Func<Task<string?>> pickSoundFileAsync)
    {
        _pickSoundFileAsync = pickSoundFileAsync;

        foreach (var option in NotificationSoundOption.CreateAll())
            Sounds.Add(new CustomNotificationSoundDialogOption(option.DisplayText, option.Value, isFile: false, filePath: null));

        if (current is { Sound: null })
            Sounds.Add(new CustomNotificationSoundDialogOption(current.SoundFileTitle ?? string.Empty, null, isFile: true, current.SoundFilePath));

        Sounds.Add(_chooseFileOption);

        _lastSound = current == null
            ? Sounds.First(option => option.Sound == NotificationSoundEvent.Mail)
            : Sounds.First(option => current.Sound == null ? option.IsFile : option.Sound == current.Sound);

        InitializeComponent();

        Title = current == null ? Translator.NotificationSettings_Mail_Custom_Add : Translator.NotificationSettings_Mail_Custom_Edit;
        ConditionComboBox.SelectedIndex = current?.Condition == CustomNotificationSoundCondition.SubjectContains ? 1 : 0;
        ValueTextBox.Text = current?.Value ?? string.Empty;
        SoundComboBox.SelectedItem = _lastSound;

        Refresh();
    }

    internal ObservableCollection<CustomNotificationSoundDialogOption> Sounds { get; } = [];

    /// <summary>The edited rule, or null when the dialog was cancelled.</summary>
    public CustomNotificationSoundDraft? Result { get; private set; }

    private CustomNotificationSoundCondition Condition
        => ConditionComboBox.SelectedIndex == 1 ? CustomNotificationSoundCondition.SubjectContains : CustomNotificationSoundCondition.Sender;

    private CustomNotificationSoundDialogOption? SelectedSound
        => SoundComboBox.SelectedItem is CustomNotificationSoundDialogOption { IsChooseFile: false } option ? option : null;

    private void Refresh()
    {
        IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(ValueTextBox.Text) && SelectedSound != null;
        PlayButton.IsEnabled = SelectedSound != null;
    }

    private void ConditionChanged(object sender, SelectionChangedEventArgs e)
        => ValueTextBox.PlaceholderText = Condition == CustomNotificationSoundCondition.Sender
            ? Translator.NotificationSettings_Mail_Custom_SenderPlaceholder
            : string.Empty;

    private void ValueChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void SoundChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedSound is { } option)
            _lastSound = option;

        Refresh();
    }

    // The picker opens when the list closes, not on selection: the arrow keys pass over "Choose a file…" while the list is closed.
    private void SoundDropDownClosed(object sender, object e)
        => DispatcherQueue.TryEnqueue(async () =>
        {
            if (!ReferenceEquals(SoundComboBox.SelectedItem, _chooseFileOption))
                return;

            try
            {
                if (await _pickSoundFileAsync() is { Length: > 0 } path)
                    SetSoundFile(path);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not pick a notification sound file.");
            }

            SoundComboBox.SelectedItem = _lastSound;
        });

    private void SetSoundFile(string path)
    {
        var option = new CustomNotificationSoundDialogOption(Path.GetFileName(path), null, isFile: true, path);

        if (Sounds.FirstOrDefault(sound => sound.IsFile) is { } previous)
            Sounds.Remove(previous);

        Sounds.Insert(Sounds.Count - 1, option);
        _lastSound = option;
    }

    private void PlayClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedSound is not { } option)
            return;

        if (option.Sound is { } sound)
            NotificationSoundPlayer.Play(sound);
        else if (option.FilePath is { } path)
            NotificationSoundPlayer.PlayFile(path);
    }

    private void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (SelectedSound is not { } option)
        {
            args.Cancel = true;
            return;
        }

        Result = new CustomNotificationSoundDraft(
            Condition,
            ValueTextBox.Text.Trim(),
            option.Sound,
            option.FilePath,
            option.IsFile ? option.DisplayText : null);
    }

    private void DialogClosed(ContentDialog sender, ContentDialogClosedEventArgs args) => NotificationSoundPlayer.StopFile();
}

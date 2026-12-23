#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Notifications;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.ViewModels.Common;

/// <summary>Settings › Notifications › New mail › Custom notifications: the ordered sound rules; the first match wins.</summary>
public partial class CustomNotificationSoundsPageViewModel(
    IMessenger messenger,
    ICustomNotificationSoundService soundService,
    IMailDialogService dialogService) : CoreBaseViewModel(messenger)
{
    private readonly ICustomNotificationSoundService _soundService = soundService;
    private readonly IMailDialogService _dialogService = dialogService;

    public ObservableCollection<CustomNotificationSoundRuleViewModel> Rules { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        Load();
    }

    [RelayCommand]
    private async Task AddRuleAsync()
    {
        if (await _dialogService.ShowCustomNotificationSoundDialogAsync(null) is not { } draft)
            return;

        await TrySaveAsync(async () => Rules.Add(new CustomNotificationSoundRuleViewModel(await CreateRuleAsync(draft))));
    }

    public async Task EditRuleAsync(CustomNotificationSoundRuleViewModel item)
    {
        var rule = item.Rule;
        var current = new CustomNotificationSoundDraft(
            rule.Condition,
            rule.Value,
            rule.Sound,
            rule.Sound == null ? _soundService.GetSoundFilePath(rule.SoundFileName) : null,
            rule.SoundFileTitle);

        if (await _dialogService.ShowCustomNotificationSoundDialogAsync(current) is not { } draft)
            return;

        await TrySaveAsync(async () =>
        {
            var keepsFile = draft.Sound == null && rule.Sound == null && draft.SoundFilePath == current.SoundFilePath;
            var updated = keepsFile
                ? rule with { Condition = draft.Condition, Value = draft.Value }
                : await CreateRuleAsync(draft);
            var index = Rules.IndexOf(item);

            if (index >= 0)
                Rules[index] = new CustomNotificationSoundRuleViewModel(updated);
        });
    }

    public Task DeleteRuleAsync(CustomNotificationSoundRuleViewModel item)
        => TrySaveAsync(() =>
        {
            Rules.Remove(item);
            return Task.CompletedTask;
        });

    public Task MoveRuleAsync(CustomNotificationSoundRuleViewModel item, int offset)
        => TrySaveAsync(() =>
        {
            var index = Rules.IndexOf(item);
            var target = index + offset;

            if (index >= 0 && target >= 0 && target < Rules.Count)
                Rules.Move(index, target);

            return Task.CompletedTask;
        });

    /// <summary>Stores the order of <see cref="Rules"/> after a drag.</summary>
    public Task SaveOrderAsync() => TrySaveAsync(() => Task.CompletedTask);

    private async Task<CustomNotificationSoundRule> CreateRuleAsync(CustomNotificationSoundDraft draft)
        => draft.Sound == null && draft.SoundFilePath is { } path
            ? new CustomNotificationSoundRule(draft.Condition, draft.Value, null, await _soundService.ImportSoundFileAsync(path), draft.SoundFileTitle)
            : new CustomNotificationSoundRule(draft.Condition, draft.Value, draft.Sound ?? NotificationSoundEvent.Default);

    private async Task TrySaveAsync(Func<Task> change)
    {
        try
        {
            await change();
            _soundService.SaveRules(Rules.Select(item => item.Rule).ToList());
            IsEmpty = Rules.Count == 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not save the custom notification sound rules.");
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
            Load();
        }
    }

    private void Load()
    {
        Rules.Clear();

        foreach (var rule in _soundService.GetRules())
            Rules.Add(new CustomNotificationSoundRuleViewModel(rule));

        IsEmpty = Rules.Count == 0;
    }
}

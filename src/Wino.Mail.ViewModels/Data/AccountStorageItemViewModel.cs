using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Models.MimeBackfill;
using Wino.Core.Extensions;

namespace Wino.Mail.ViewModels.Data;

/// <summary>The color of a state pill or progress bar on the Storage page; each head maps it to its own palette.</summary>
public enum StorageStatusTone
{
    Neutral,
    Accent,
    Caution,
    Critical,
    Success
}

public partial class AccountStorageItemViewModel(MailAccount account, long sizeBytes, ICommand deleteAllCommand, ICommand deleteOneMonthCommand, ICommand deleteThreeMonthsCommand, ICommand deleteSixMonthsCommand, ICommand deleteYearCommand, ICommand? signInCommand = null) : ObservableObject
{
    public MailAccount Account { get; } = account;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial long SizeBytes { get; set; } = sizeBytes;

    [ObservableProperty]
    public partial string SizeDescription { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ICommand DeleteAllCommand { get; set; } = deleteAllCommand;

    [ObservableProperty]
    public partial ICommand DeleteOneMonthCommand { get; set; } = deleteOneMonthCommand;

    [ObservableProperty]
    public partial ICommand DeleteThreeMonthsCommand { get; set; } = deleteThreeMonthsCommand;

    [ObservableProperty]
    public partial ICommand DeleteSixMonthsCommand { get; set; } = deleteSixMonthsCommand;

    [ObservableProperty]
    public partial ICommand DeleteYearCommand { get; set; } = deleteYearCommand;

    public ICommand? SignInCommand { get; } = signInCommand;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(HasStatus), nameof(NeedsAction), nameof(StatusText), nameof(PillText), nameof(Tone), nameof(IsProgressVisible), nameof(IsSignInVisible), nameof(IsPaused))]
    public partial AccountDownloadStatus? DownloadStatus { get; set; }

    public string AccountName => string.IsNullOrWhiteSpace(Account.Name) ? Account.Address ?? string.Empty : Account.Name;
    public string AccountAddress => Account.DisplayAddress ?? string.Empty;
    public string SizeText => SizeBytes.GetBytesReadable();

    public AccountDownloadState State => DownloadStatus?.State ?? AccountDownloadState.NotApplicable;
    private AccountDownloadPauseReason PauseReason => DownloadStatus?.PauseReason ?? AccountDownloadPauseReason.None;

    public bool HasStatus => State != AccountDownloadState.NotApplicable;

    public bool IsPaused => State == AccountDownloadState.Paused;

    public bool IsSignInVisible => State == AccountDownloadState.NeedsAttention && SignInCommand != null;

    /// <summary>A thin, indeterminate bar under the status line while the account's mail is not all on the device.</summary>
    public bool IsProgressVisible => State is AccountDownloadState.Downloading or AccountDownloadState.Paused;

    /// <summary>Low disk space needs the user, like a sign-in; the top card counts both as attention.</summary>
    public bool NeedsAction => State == AccountDownloadState.NeedsAttention
        || (State == AccountDownloadState.Paused && PauseReason == AccountDownloadPauseReason.LowDiskSpace);

    public string StatusText => State switch
    {
        AccountDownloadState.Downloading => Translator.SettingsStorage_Status_Downloading,
        AccountDownloadState.WaitingForSynchronization => Translator.SettingsStorage_Status_Waiting,
        AccountDownloadState.NeedsAttention => Translator.SettingsStorage_Status_SignIn,
        AccountDownloadState.Completed => Translator.SettingsStorage_Status_Completed,
        AccountDownloadState.Paused => PauseReason switch
        {
            AccountDownloadPauseReason.ServerBackoff => Translator.SettingsStorage_Status_Backoff,
            AccountDownloadPauseReason.Offline => Translator.SettingsStorage_Status_Offline,
            AccountDownloadPauseReason.ServerUnreachable => Translator.SettingsStorage_Status_ServerUnreachable,
            AccountDownloadPauseReason.LowDiskSpace => Translator.SettingsStorage_Status_LowDisk,
            _ => Translator.SettingsStorage_Pill_Paused
        },
        _ => string.Empty
    };

    public string PillText => State switch
    {
        AccountDownloadState.Downloading => Translator.SettingsStorage_Pill_Downloading,
        AccountDownloadState.WaitingForSynchronization => Translator.SettingsStorage_Pill_Waiting,
        AccountDownloadState.NeedsAttention => Translator.SettingsStorage_Pill_SignIn,
        AccountDownloadState.Completed => Translator.SettingsStorage_Pill_UpToDate,
        AccountDownloadState.Paused when PauseReason == AccountDownloadPauseReason.LowDiskSpace => Translator.SettingsStorage_Pill_LowDisk,
        AccountDownloadState.Paused => Translator.SettingsStorage_Pill_Paused,
        _ => string.Empty
    };

    public StorageStatusTone Tone => State switch
    {
        AccountDownloadState.Downloading => StorageStatusTone.Accent,
        AccountDownloadState.Completed => StorageStatusTone.Success,
        AccountDownloadState.NeedsAttention => StorageStatusTone.Critical,
        AccountDownloadState.Paused when PauseReason == AccountDownloadPauseReason.LowDiskSpace => StorageStatusTone.Critical,
        AccountDownloadState.Paused => StorageStatusTone.Caution,
        _ => StorageStatusTone.Neutral
    };
}

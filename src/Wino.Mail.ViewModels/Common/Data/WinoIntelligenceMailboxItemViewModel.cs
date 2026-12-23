#nullable enable
using System;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Intelligence;

namespace Wino.Mail.ViewModels.Common.Data;

public partial class WinoIntelligenceMailboxItemViewModel : ObservableObject
{
    public required Guid MailboxId { get; init; }
    public required string Address { get; init; }
    public required string IntelligenceSummary { get; init; }
    public required MailProviderType ProviderType { get; init; }
    public SpecialImapProvider SpecialProvider { get; init; }
    public Guid? LocalAccountId { get; init; }
    public MailAccount? Account { get; init; }
    public bool HasServerIntelligence { get; init; }
    public bool CanToggle { get; init; }

    public bool CanManage => LocalAccountId.HasValue;
    public bool IsManageUnavailable => !CanManage;

    /// <summary>
    /// Explains why Manage is disabled. Null for mailboxes that are present on this
    /// device, so they get no tooltip at all.
    /// </summary>
    public string? ManageUnavailableTooltip => IsManageUnavailable
        ? Translator.WinoAccount_Management_IntelligenceManageUnavailable
        : null;
    public string ManageAutomationId => $"WinoAccountIntelligenceManage_{MailboxId:N}";
    public string DeleteAutomationId => $"WinoAccountIntelligenceDelete_{MailboxId:N}";
    public string ToggleAutomationId => $"WinoAccountIntelligenceToggle_{MailboxId:N}";
    public bool CanChangeEnabled => CanToggle && !IsChangingEnabled;
    public string? ToggleUnavailableTooltip => CanToggle
        ? null
        : Translator.WinoIntelligence_MailboxToggleUnavailable;
    public ICommand? ManageCommand { get; init; }
    public ICommand? DeleteCommand { get; init; }
    public ICommand? ToggleEnabledCommand { get; init; }
    public ICommand? OpenCommand { get; init; }
    public ICommand? SetupCommand { get; init; }
    public ICommand? DisconnectCommand { get; init; }

    /// <summary>The Wino Account has Intelligence and accepted the current policy, so an account can be set up.</summary>
    public bool HasSetupAccess { get; init; }

    public string SetupButtonName => string.Format(Translator.IntelligenceSetup_SetupButtonName, Address);
    public string DisconnectButtonName => string.Format(Translator.IntelligenceSetup_DisconnectButtonName, Address);
    public string SetupAutomationId => $"WinoIntelligenceSetup_{MailboxId:N}";
    public string DisconnectAutomationId => $"WinoIntelligenceDisconnect_{MailboxId:N}";

    public bool IsSetupButtonVisible => !IsSetUp;
    public bool CanSetUp => !IsSetUp && IsInitialSyncDone && HasSetupAccess && !IsChangingSetup;
    public bool CanDisconnect => IsSetUp && !IsChangingSetup;
    public bool CanOpenDetails => IsSetUp && CanManage;

    public string SetupStatusText => IsSetUp
        ? IsReadingMail
            ? ReadTotal > 0
                ? string.Format(Translator.IntelligenceSetup_StatusReadingProgress, ReadCount, ReadTotal)
                : Translator.IntelligenceSetup_StatusReading
            : Translator.IntelligenceSetup_StatusOn
        : IsInitialSyncDone
            ? Translator.IntelligenceSetup_StatusNotSetUp
            : Translator.IntelligenceSetup_StatusWaitingForSync;

    public void ApplySetupState(IntelligenceSetupState state)
    {
        IsSetUp = state.IsSetUp;
        IsInitialSyncDone = state.IsInitialSyncDone;
        ApplyReading(state.IsReadingMail, state.ReadMessageCount, state.TotalMessageCount);
    }

    public void ApplyReading(bool isReadingMail, int readCount, int readTotal)
    {
        IsReadingMail = IsSetUp && isReadingMail;
        ReadCount = readCount;
        ReadTotal = readTotal;
    }

    public string SmartLabelsDescription => IsEnabled
        ? $"{IntelligenceSummary} · {(IsInDailyBriefing ? Translator.WinoIntelligence_Briefing_InBriefing : Translator.WinoIntelligence_Briefing_NotInBriefing)}"
        : Translator.WinoIntelligence_Briefing_ClassificationOff;

    public bool HasSameContent(WinoIntelligenceMailboxItemViewModel other)
        => MailboxId == other.MailboxId &&
           Address == other.Address &&
           IntelligenceSummary == other.IntelligenceSummary &&
           ProviderType == other.ProviderType &&
           SpecialProvider == other.SpecialProvider &&
           LocalAccountId == other.LocalAccountId &&
           CanToggle == other.CanToggle &&
           IsEnabled == other.IsEnabled &&
           IsInDailyBriefing == other.IsInDailyBriefing &&
           HasSetupAccess == other.HasSetupAccess &&
           IsSetUp == other.IsSetUp &&
           IsInitialSyncDone == other.IsInitialSyncDone &&
           IsReadingMail == other.IsReadingMail &&
           ReadCount == other.ReadCount &&
           ReadTotal == other.ReadTotal;

    [ObservableProperty]
    public partial bool IsDeleting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SmartLabelsDescription))]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SmartLabelsDescription))]
    public partial bool IsInDailyBriefing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeEnabled))]
    public partial bool IsChangingEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetupButtonVisible), nameof(CanSetUp), nameof(CanDisconnect), nameof(CanOpenDetails), nameof(SetupStatusText))]
    public partial bool IsSetUp { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSetUp), nameof(SetupStatusText))]
    public partial bool IsInitialSyncDone { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SetupStatusText))]
    public partial bool IsReadingMail { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SetupStatusText))]
    public partial int ReadCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SetupStatusText))]
    public partial int ReadTotal { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSetUp), nameof(CanDisconnect))]
    public partial bool IsChangingSetup { get; set; }
}

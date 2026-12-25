#nullable enable
using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Intelligence;

namespace Wino.Mail.ViewModels.Intelligence;

/// <summary>One folder row of the Wino Intelligence setup, with its Smart labels and Briefing boxes.</summary>
public sealed partial class IntelligenceSetupFolderItem : ObservableObject
{
    private readonly Action _changed;

    public IntelligenceSetupFolderItem(IntelligenceFolderChoice choice, Action changed)
    {
        RemoteFolderId = choice.RemoteFolderId;
        DisplayName = choice.DisplayName;
        SpecialFolderType = choice.SpecialFolderType;
        SmartLabels = choice.SmartLabels;
        Briefing = choice.Briefing;
        _changed = changed;
    }

    public string RemoteFolderId { get; }
    public string DisplayName { get; }
    public SpecialFolderType SpecialFolderType { get; }

    public string SmartLabelsName => string.Format(Translator.IntelligenceSetup_SmartLabelsCheckBoxName, DisplayName);
    public string BriefingName => string.Format(Translator.IntelligenceSetup_BriefingCheckBoxName, DisplayName);

    [ObservableProperty]
    public partial bool SmartLabels { get; set; }

    [ObservableProperty]
    public partial bool Briefing { get; set; }

    partial void OnSmartLabelsChanged(bool value) => _changed?.Invoke();

    partial void OnBriefingChanged(bool value) => _changed?.Invoke();

    public IntelligenceFolderChoice ToChoice()
        => new(RemoteFolderId, DisplayName, SpecialFolderType, SmartLabels, Briefing);
}

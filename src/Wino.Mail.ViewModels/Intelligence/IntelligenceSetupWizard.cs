#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;

namespace Wino.Mail.ViewModels.Intelligence;

/// <summary>
/// State of the Wino Intelligence setup dialog: step 1 chooses folders, step 2 chooses where to start and shows how
/// much of the monthly quota that uses. Change folders shows step 1 only.
/// </summary>
/// <remarks>
/// The dialog drives this object from the UI thread. Awaits resume there, because every property it changes is bound.
/// </remarks>
public sealed partial class IntelligenceSetupWizard : ObservableObject
{
    public const int OnlyNewMailIndex = 0;
    public const int DefaultStartIndex = 1;
    public const int CustomDateIndex = 5;

    private readonly IIntelligenceSetupService _setupService;
    private readonly IntelligenceSetupDialogRequest _request;
    private int _estimateVersion;

    public IntelligenceSetupWizard(IIntelligenceSetupService setupService, IntelligenceSetupDialogRequest request)
    {
        _setupService = setupService;
        _request = request;
        IsFoldersOnly = request.IsFoldersOnly;
        Title = request.IsFoldersOnly
            ? Translator.IntelligenceSetup_ChangeFoldersDialogTitle
            : string.Format(Translator.IntelligenceSetup_DialogTitle, request.AccountAddress);

        foreach (var folder in request.Folders)
            Folders.Add(new IntelligenceSetupFolderItem(folder, OnFolderChoiceChanged));
    }

    public string Title { get; }

    public bool IsFoldersOnly { get; }

    public ObservableCollection<IntelligenceSetupFolderItem> Folders { get; } = [];

    public List<string> StartOptions { get; } =
    [
        Translator.IntelligenceSetup_StartOnlyNew,
        Translator.IntelligenceSetup_StartOneWeek,
        Translator.IntelligenceSetup_StartTwoWeeks,
        Translator.IntelligenceSetup_StartOneMonth,
        Translator.IntelligenceSetup_StartThreeMonths,
        Translator.IntelligenceSetup_StartCustom,
    ];

    public bool HasFolders => Folders.Count > 0;

    public bool HasNoFolders => Folders.Count == 0;

    public bool HasAnyChoice => Folders.Any(static folder => folder.SmartLabels || folder.Briefing);

    /// <summary>The briefing reads best with Inbox for both and Sent for the briefing.</summary>
    public bool IsMissingInboxOrSent
        => Folders.Any(static folder => folder.SpecialFolderType == SpecialFolderType.Inbox && !(folder.SmartLabels && folder.Briefing)) ||
           Folders.Any(static folder => folder.SpecialFolderType == SpecialFolderType.Sent && !folder.Briefing);

    public bool IsStartStep => !IsFoldersStep;

    public bool IsCustomDateVisible => SelectedStartIndex == CustomDateIndex;

    public DateTimeOffset MaxCustomDate => DateTimeOffset.Now.Date;

    public bool CanStart => IsStartStep && HasAnyChoice && !IsEstimating && !IsOverQuota &&
                            (SelectedStartIndex != CustomDateIndex || CustomDate is not null);

    public string PrimaryActionText => IsFoldersOnly
        ? Translator.Buttons_Save
        : IsFoldersStep ? Translator.IntelligenceSetup_Next : Translator.IntelligenceSetup_Start;

    public bool IsPrimaryActionEnabled => IsFoldersStep ? HasAnyChoice : CanStart;

    /// <summary>Back on the start step; empty hides the button.</summary>
    public string SecondaryActionText => IsStartStep ? Translator.Buttons_Back : string.Empty;

    /// <summary>Cancel on the folder step; on the start step Back takes its place.</summary>
    public string CloseActionText => IsFoldersStep ? Translator.Buttons_Cancel : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartStep), nameof(CanStart), nameof(PrimaryActionText), nameof(IsPrimaryActionEnabled), nameof(SecondaryActionText), nameof(CloseActionText))]
    public partial bool IsFoldersStep { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomDateVisible), nameof(CanStart), nameof(IsPrimaryActionEnabled))]
    public partial int SelectedStartIndex { get; set; } = DefaultStartIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart), nameof(IsPrimaryActionEnabled))]
    public partial DateTimeOffset? CustomDate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart), nameof(IsPrimaryActionEnabled))]
    public partial bool IsEstimating { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart), nameof(IsPrimaryActionEnabled))]
    public partial bool IsOverQuota { get; set; }

    [ObservableProperty]
    public partial string EstimateHeadline { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EstimateDetail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsQuotaBarVisible { get; set; }

    /// <summary>The quota used after this start, as a share of the monthly quota.</summary>
    [ObservableProperty]
    public partial double ProjectedQuotaPercentage { get; set; }

    partial void OnSelectedStartIndexChanged(int value)
    {
        if (value == CustomDateIndex && CustomDate is null)
            CustomDate = DateTimeOffset.Now.Date.AddMonths(-6);

        if (IsStartStep)
            _ = RefreshEstimateAsync();
    }

    partial void OnCustomDateChanged(DateTimeOffset? value)
    {
        if (value is { } date && date.Date > DateTimeOffset.Now.Date)
        {
            CustomDate = DateTimeOffset.Now.Date;
            return;
        }

        if (IsStartStep && SelectedStartIndex == CustomDateIndex)
            _ = RefreshEstimateAsync();
    }

    public void GoToStartStep()
    {
        if (!HasAnyChoice || IsFoldersOnly)
            return;

        IsFoldersStep = false;
        _ = RefreshEstimateAsync();
    }

    public void GoToFoldersStep()
    {
        _estimateVersion++;
        IsFoldersStep = true;
    }

    /// <summary>Asks for the estimate again with a fresh quota. False when the chosen start no longer fits.</summary>
    public async Task<bool> ConfirmStartAsync()
    {
        if (!CanStart)
            return false;

        await RefreshEstimateAsync(refreshQuota: true);
        return CanStart;
    }

    public IntelligenceSetupDialogResult BuildResult()
        => new(
            [.. Folders.Select(static folder => folder.ToChoice())],
            IsFoldersOnly ? null : GetStartDateUtc(SelectedStartIndex));

    public async Task RefreshEstimateAsync(bool refreshQuota = false)
    {
        var version = ++_estimateVersion;
        var startDate = GetStartDateUtc(SelectedStartIndex);
        if (startDate is null)
        {
            IsEstimating = false;
            IsOverQuota = false;
            IsQuotaBarVisible = false;
            EstimateHeadline = SelectedStartIndex == CustomDateIndex ? string.Empty : Translator.IntelligenceSetup_EstimateOnlyNew;
            EstimateDetail = string.Empty;
            return;
        }

        IsEstimating = true;
        EstimateHeadline = Translator.IntelligenceSetup_EstimateCounting;
        EstimateDetail = string.Empty;

        try
        {
            var folderIds = SelectedFolderIds();
            var estimate = await _setupService.GetEstimateAsync(_request.AccountId, folderIds, startDate, refreshQuota);
            if (version != _estimateVersion)
                return;

            EstimateHeadline = string.Format(Translator.IntelligenceSetup_EstimateMessages, estimate.MessageCount);
            if (!estimate.IsQuotaKnown)
            {
                IsOverQuota = false;
                IsQuotaBarVisible = false;
                EstimateDetail = Translator.IntelligenceSetup_EstimateQuotaUnknown;
                return;
            }

            var usesPercent = estimate.EstimatedMicroUsd * 100d / estimate.PoolLimitMicroUsd;
            var leftPercent = estimate.PoolRemainingMicroUsd * 100d / estimate.PoolLimitMicroUsd;
            var usedPercent = (estimate.PoolLimitMicroUsd - estimate.PoolRemainingMicroUsd) * 100d / estimate.PoolLimitMicroUsd;
            IsQuotaBarVisible = true;
            ProjectedQuotaPercentage = Math.Clamp(usedPercent + usesPercent, 0, 100);

            if (estimate.Fits)
            {
                IsOverQuota = false;
                EstimateDetail = string.Format(Translator.IntelligenceSetup_EstimateQuota, Math.Max(usesPercent, 0), leftPercent);
                return;
            }

            IsOverQuota = true;
            var fitting = await FindLongestFittingOptionAsync(folderIds, startDate.Value);
            if (version != _estimateVersion)
                return;

            var advice = fitting is { } index
                ? string.Format(Translator.IntelligenceSetup_EstimateFits, StartOptions[index])
                : Translator.IntelligenceSetup_EstimateChooseOnlyNew;
            EstimateDetail = $"{string.Format(Translator.IntelligenceSetup_EstimateNotEnough, leftPercent)} {advice}";
        }
        catch (Exception)
        {
            if (version != _estimateVersion)
                return;

            IsOverQuota = false;
            IsQuotaBarVisible = false;
            EstimateHeadline = string.Empty;
            EstimateDetail = Translator.IntelligenceSetup_EstimateQuotaUnknown;
        }
        finally
        {
            if (version == _estimateVersion)
                IsEstimating = false;
        }
    }

    private async Task<int?> FindLongestFittingOptionAsync(IReadOnlyCollection<string> folderIds, DateTime chosenStartUtc)
    {
        for (var index = CustomDateIndex - 1; index > OnlyNewMailIndex; index--)
        {
            var optionStart = GetStartDateUtc(index);
            if (optionStart is null || optionStart <= chosenStartUtc)
                continue;

            var estimate = await _setupService.GetEstimateAsync(_request.AccountId, folderIds, optionStart);
            if (estimate.Fits)
                return index;
        }

        return null;
    }

    private string[] SelectedFolderIds()
        => [.. Folders.Where(static folder => folder.SmartLabels || folder.Briefing).Select(static folder => folder.RemoteFolderId)];

    private DateTime? GetStartDateUtc(int index)
    {
        var today = DateTime.Today;
        DateTime? local = index switch
        {
            1 => today.AddDays(-7),
            2 => today.AddDays(-14),
            3 => today.AddMonths(-1),
            4 => today.AddMonths(-3),
            CustomDateIndex => CustomDate?.Date,
            _ => null,
        };

        return local is { } date ? DateTime.SpecifyKind(date, DateTimeKind.Local).ToUniversalTime() : null;
    }

    private void OnFolderChoiceChanged()
    {
        OnPropertyChanged(nameof(HasAnyChoice));
        OnPropertyChanged(nameof(IsMissingInboxOrSent));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(IsPrimaryActionEnabled));
    }
}

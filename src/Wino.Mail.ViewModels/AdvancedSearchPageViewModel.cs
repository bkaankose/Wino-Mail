#nullable enable
using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.Navigation;

namespace Wino.Mail.ViewModels;

/// <summary>Settings → Advanced Search: the switch, the index status and disk usage, and Delete local data.</summary>
public partial class AdvancedSearchPageViewModel(IMessenger messenger,
    IAdvancedSearchService advancedSearch,
    IMailDialogService dialogService) : MailBaseViewModel(messenger)
{
    private readonly ILogger _logger = Log.ForContext<AdvancedSearchPageViewModel>();
    private bool _applyingStatus;

    [ObservableProperty]
    public partial bool IsAdvancedSearchEnabled { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DiskUsageText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteLocalDataCommand))]
    public partial bool IsDeleting { get; set; }

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        advancedSearch.StatusChanged += OnStatusChanged;
        _ = RefreshAsync();
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        advancedSearch.StatusChanged -= OnStatusChanged;
        base.OnNavigatedFrom(mode, parameters);
    }

    private void OnStatusChanged(object? sender, EventArgs e) => _ = RefreshAsync();

    partial void OnIsAdvancedSearchEnabledChanged(bool value)
    {
        if (_applyingStatus || value == advancedSearch.IsEnabled)
            return;

        _ = SetEnabledAsync(value);
    }

    private async Task SetEnabledAsync(bool value)
    {
        try
        {
            await advancedSearch.SetEnabledAsync(value).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Turning Advanced Search {State} failed", value ? "on" : "off");
        }

        await RefreshAsync().ConfigureAwait(false);
    }

    private async Task RefreshAsync()
    {
        AdvancedSearchStatus status;
        try
        {
            status = await advancedSearch.GetStatusAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Reading the Advanced Search status failed");
            return;
        }

        await ExecuteUIThread(() =>
        {
            _applyingStatus = true;
            try
            {
                IsAdvancedSearchEnabled = status.IsEnabled;
            }
            finally
            {
                _applyingStatus = false;
            }

            StatusText = Describe(status);
            DiskUsageText = FormatBytes(status.DiskBytes);
        });
    }

    private static string Describe(AdvancedSearchStatus status)
    {
        var culture = CultureInfo.CurrentCulture;
        if (!status.IsEnabled)
            return Translator.AdvancedSearch_Status_Off;

        if (!string.IsNullOrEmpty(status.LastError))
            return string.Format(culture, Translator.AdvancedSearch_Status_Error, status.LastError);

        if (status.IsIndexing || status.PendingMessages > 0)
            return string.Format(culture, Translator.AdvancedSearch_Status_Indexing, status.IndexedMessages.ToString("N0", culture), status.PendingMessages.ToString("N0", culture));

        return string.Format(culture, Translator.AdvancedSearch_Status_Ready, status.IndexedMessages.ToString("N0", culture));
    }

    private static string FormatBytes(long bytes)
    {
        var culture = CultureInfo.CurrentCulture;
        if (bytes >= 1024L * 1024 * 1024)
            return $"{(bytes / (1024d * 1024 * 1024)).ToString("0.0", culture)} GB";
        if (bytes >= 1024 * 1024)
            return $"{(bytes / (1024d * 1024)).ToString("0.0", culture)} MB";
        return $"{Math.Round(bytes / 1024d).ToString(culture)} KB";
    }

    private bool CanDeleteLocalData() => !IsDeleting;

    [RelayCommand(CanExecute = nameof(CanDeleteLocalData))]
    private async Task DeleteLocalDataAsync()
    {
        var approved = await dialogService.ShowConfirmationDialogAsync(
            Translator.AdvancedSearch_DeleteData_Confirm_Message,
            Translator.AdvancedSearch_DeleteData_Confirm_Title,
            Translator.Buttons_Delete);

        if (!approved)
            return;

        IsDeleting = true;
        try
        {
            await advancedSearch.DeleteLocalDataAsync().ConfigureAwait(false);
            await ExecuteUIThread(() => dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.AdvancedSearch_DeleteData_Success, InfoBarMessageType.Success));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Deleting the Advanced Search index failed");
            await ExecuteUIThread(() => dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error));
        }
        finally
        {
            await ExecuteUIThread(() => IsDeleting = false);
        }

        await RefreshAsync().ConfigureAwait(false);
    }
}

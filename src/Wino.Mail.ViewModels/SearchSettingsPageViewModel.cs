#nullable enable
using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.Navigation;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Settings → Mail → Search: the one switch for full-content search and a status in words. The page never shows
/// counts, sizes or progress, and offers no way to delete the search data.
/// </summary>
public partial class SearchSettingsPageViewModel(IMessenger messenger,
    IAdvancedSearchService search,
    IMimeBackfillService mimeBackfill) : MailBaseViewModel(messenger), IRecipient<MimeBackfillStatusChanged>
{
    private readonly ILogger _logger = Log.ForContext<SearchSettingsPageViewModel>();
    private bool _applyingStatus;

    [ObservableProperty]
    public partial bool IsSearchEnabled { get; set; }

    /// <summary>"Preparing search" or "Search is ready" while the switch is on; empty while it is off.</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsPreparing { get; set; }

    [ObservableProperty]
    public partial bool IsReady { get; set; }

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        search.StatusChanged += OnStatusChanged;
        _ = RefreshAsync();
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        search.StatusChanged -= OnStatusChanged;
        base.OnNavigatedFrom(mode, parameters);
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<MimeBackfillStatusChanged>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();
        Messenger.Unregister<MimeBackfillStatusChanged>(this);
    }

    public void Receive(MimeBackfillStatusChanged message) => _ = RefreshAsync();

    private void OnStatusChanged(object? sender, EventArgs e) => _ = RefreshAsync();

    partial void OnIsSearchEnabledChanged(bool value)
    {
        if (_applyingStatus || value == search.IsEnabled)
            return;

        _ = SetEnabledAsync(value);
    }

    private async Task SetEnabledAsync(bool value)
    {
        try
        {
            await search.SetEnabledAsync(value).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Turning full-content search {State} failed", value ? "on" : "off");
        }

        await RefreshAsync().ConfigureAwait(false);
    }

    private async Task RefreshAsync()
    {
        AdvancedSearchStatus status;
        MimeBackfillState download;
        try
        {
            status = await search.GetStatusAsync().ConfigureAwait(false);
            download = mimeBackfill.Status.State;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Reading the search status failed");
            return;
        }

        var preparing = status.IsEnabled
            && (status.IsCatchingUp || download is MimeBackfillState.Running or MimeBackfillState.WaitingForInitialSync);

        await ExecuteUIThread(() =>
        {
            _applyingStatus = true;
            try
            {
                IsSearchEnabled = status.IsEnabled;
            }
            finally
            {
                _applyingStatus = false;
            }

            IsPreparing = preparing;
            IsReady = status.IsEnabled && !preparing;
            StatusText = !status.IsEnabled
                ? string.Empty
                : preparing ? Translator.SearchSettings_Status_Preparing : Translator.SearchSettings_Status_Ready;
        });
    }
}

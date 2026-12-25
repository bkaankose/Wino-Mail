using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using UIKit;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Mail.UIKit.Views.Extras;

/// <summary>
/// Supplies the daily briefing (the open items panel) and tracks the toolbar state (Mac DailyBriefingPresenter, Windows
/// ShellWindow): the button shows while the signed-in Wino account can use Intelligence surfaces, and its badge means a
/// category shows new items (<see cref="IBriefingOpenItemsService.HasUnseenAsync"/>) for an eligible account. The panel
/// controller is created once and reused. "Open briefing" in Settings (DailyBriefingOpenRequested) closes the Settings sheet and
/// presents the panel over the current mode, as Windows ShellWindow does.
/// </summary>
public sealed class DailyBriefingPresenter : IUIKitDailyBriefingPresenter, IDisposable,
    IRecipient<DailyBriefingOpenRequested>,
    IRecipient<DailyBriefingStateChanged>,
    IRecipient<BriefingOpenItemsChanged>,
    IRecipient<WinoIntelligenceAccessChanged>,
    IRecipient<WinoIntelligenceEntitlementChanged>,
    IRecipient<WinoAccountProfileUpdatedMessage>,
    IRecipient<WinoAccountProfileDeletedMessage>
{
    private readonly IServiceProvider _services;
    private readonly IDispatcher _dispatcher;
    private readonly IWinoLogger _logger;
    private readonly ILocalIntelligenceService _localIntelligence;
    private readonly IWinoAccountIntelligenceSnapshotService _entitlements;
    private readonly IUIKitShellHost _host;
    private readonly IBriefingOpenItemsService _openItems;
    private BriefingOpenItemsPanelViewController? _panel;
    private Action? _close;
    private bool _hasUnseenItems;
    private bool _hasAccess;

    public DailyBriefingPresenter(IServiceProvider services, IDispatcher dispatcher, IWinoLogger logger,
        ILocalIntelligenceService localIntelligence, IWinoAccountIntelligenceSnapshotService entitlements, IUIKitShellHost host,
        IBriefingOpenItemsService openItems)
    {
        _services = services;
        _dispatcher = dispatcher;
        _logger = logger;
        _localIntelligence = localIntelligence;
        _entitlements = entitlements;
        _host = host;
        _openItems = openItems;
        // One registration per message (trim-safe; RegisterAll needs reflection when trimmed).
        var messenger = WeakReferenceMessenger.Default;
        messenger.Register<DailyBriefingOpenRequested>(this);
        messenger.Register<DailyBriefingStateChanged>(this);
        messenger.Register<BriefingOpenItemsChanged>(this);
        messenger.Register<WinoIntelligenceAccessChanged>(this);
        messenger.Register<WinoIntelligenceEntitlementChanged>(this);
        messenger.Register<WinoAccountProfileUpdatedMessage>(this);
        messenger.Register<WinoAccountProfileDeletedMessage>(this);
        _ = RefreshStateAsync(refreshEntitlement: true);
    }

    public bool HasUnseenItems => _hasUnseenItems;

    public bool IsAvailable => _hasAccess;

    public event EventHandler? UnseenItemsChanged;

    /// <summary>The panel once created; null until a shell asked for it.</summary>
    public BriefingOpenItemsPanelViewController? Panel => _panel;

    public BriefingOpenItemsPanelViewController CreatePanel(Action close)
    {
        // The panel outlives a shell (the last account removed, then a new one added): route its close button to the
        // shell that asked for it most recently.
        _close = close;
        if (_panel is not null) return _panel;
        var viewModel = _services.GetRequiredService<BriefingOpenItemsPanelViewModel>();
        _panel = new BriefingOpenItemsPanelViewController(viewModel, _dispatcher, _logger, () => _close?.Invoke());
        return _panel;
    }

    public void PresentSheet()
    {
        if (_host.TopViewController is not { } presenter) return;
        var panel = CreatePanel(() =>
        {
            if (_panel is { PresentingViewController: not null } shown) shown.DismissViewController(true, null);
        });
        // Already on screen (as the overlay or this sheet): nothing to present.
        if (panel.ParentViewController is not null || panel.PresentingViewController is not null) return;
        panel.ModalPresentationStyle = UIModalPresentationStyle.PageSheet;
        if (panel.SheetPresentationController is { } sheet)
        {
            sheet.Detents = [UISheetPresentationControllerDetent.CreateMediumDetent(), UISheetPresentationControllerDetent.CreateLargeDetent()];
            sheet.PrefersGrabberVisible = true;
            sheet.PreferredCornerRadius = (nfloat)Wino.Presentation.UIKit.WinoStyle.ZoneRadius * 2;
        }
        presenter.PresentViewController(panel, true, null);
    }

    public void Receive(DailyBriefingOpenRequested message) => _ = _dispatcher.ExecuteOnUIThread(() => _ = OpenRequestedAsync());

    private async Task OpenRequestedAsync()
    {
        try
        {
            if (_services.GetService<UIKitNavigationService>() is not { IsShellReady: true }) return;
            if (!await _host.CloseSheetsAsync(UIKitQuickActionCoordinator.IsEditor)) return;
            PresentSheet();
        }
        catch (Exception exception) { _logger.CaptureException(exception, nameof(DailyBriefingPresenter)); }
    }

    public void Dispose()
    {
        var messenger = WeakReferenceMessenger.Default;
        messenger.Unregister<DailyBriefingOpenRequested>(this);
        messenger.Unregister<DailyBriefingStateChanged>(this);
        messenger.Unregister<BriefingOpenItemsChanged>(this);
        messenger.Unregister<WinoIntelligenceAccessChanged>(this);
        messenger.Unregister<WinoIntelligenceEntitlementChanged>(this);
        messenger.Unregister<WinoAccountProfileUpdatedMessage>(this);
        messenger.Unregister<WinoAccountProfileDeletedMessage>(this);
        UnseenItemsChanged = null;
    }

    public void Receive(DailyBriefingStateChanged message) => _ = RefreshStateAsync();
    public void Receive(BriefingOpenItemsChanged message) => _ = RefreshStateAsync();
    public void Receive(WinoIntelligenceAccessChanged message) => _ = RefreshStateAsync();
    public void Receive(WinoAccountProfileUpdatedMessage message) => _ = RefreshStateAsync();
    public void Receive(WinoAccountProfileDeletedMessage message) => _ = RefreshStateAsync();

    public void Receive(WinoIntelligenceEntitlementChanged message)
    {
        if (message.Entitlement.CanAccessSurfaces)
        {
            _ = RefreshStateAsync();
            return;
        }
        _ = Publish(hasAccess: false, unseen: false);
    }

    private async Task RefreshStateAsync(bool refreshEntitlement = false)
    {
        try
        {
            if (refreshEntitlement)
            {
                try { await _entitlements.RefreshEntitlementAsync().ConfigureAwait(false); }
                catch (Exception exception) { _logger.CaptureException(exception, nameof(DailyBriefingPresenter)); }
            }
#if DEBUG
            if (DebugAccess)
            {
                await Publish(true, await _openItems.HasUnseenAsync().ConfigureAwait(false)).ConfigureAwait(false);
                return;
            }
#endif
            var entitlement = await _entitlements.GetEntitlementAsync().ConfigureAwait(false);
            var hasAccess = entitlement.CanAccessSurfaces;
            var unseen = hasAccess
                && (await _localIntelligence.GetEligibleAccountsAsync().ConfigureAwait(false)).Count > 0
                && await _openItems.HasUnseenAsync().ConfigureAwait(false);
            await Publish(hasAccess, unseen).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, nameof(DailyBriefingPresenter));
            await Publish(hasAccess: false, unseen: false).ConfigureAwait(false);
        }
    }

#if DEBUG
    /// <summary>Debug bridge <c>briefing access</c>: shows the bar button with the demo items' badge, without a subscription.</summary>
    internal static bool DebugAccess { get; set; }

    internal Task DebugRefreshAsync() => RefreshStateAsync();
#endif

    private Task Publish(bool hasAccess, bool unseen) => _dispatcher.ExecuteOnUIThread(() =>
    {
        var changed = _hasUnseenItems != unseen || _hasAccess != hasAccess;
        _hasAccess = hasAccess;
        _hasUnseenItems = unseen;
        if (changed) UnseenItemsChanged?.Invoke(this, EventArgs.Empty);
    });
}

using AppKit;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;

namespace Wino.Mail.MacOS.Views.Extras;

/// <summary>
/// Supplies the daily briefing panel (the open items panel) to the shell and tracks the toolbar state the way the Windows
/// ShellWindow does: the button shows while the signed-in Wino account can use Intelligence surfaces, and its badge
/// means a category shows new items (<see cref="IBriefingOpenItemsService.HasUnseenAsync"/>) for an eligible account.
/// </summary>
public sealed class DailyBriefingPresenter : IDailyBriefingPresenter,
    IRecipient<BriefingOpenItemsChanged>,
    IRecipient<DailyBriefingStateChanged>,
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
    private readonly IBriefingOpenItemsService _openItems;
    private BriefingOpenItemsPanelViewController? _panel;
    private Action? _close;
    private bool _hasUnseenItems;
    private bool _hasAccess;

    public DailyBriefingPresenter(IServiceProvider services, IDispatcher dispatcher, IWinoLogger logger,
        ILocalIntelligenceService localIntelligence, IWinoAccountIntelligenceSnapshotService entitlements, IBriefingOpenItemsService openItems)
    {
        _services = services;
        _dispatcher = dispatcher;
        _logger = logger;
        _localIntelligence = localIntelligence;
        _entitlements = entitlements;
        _openItems = openItems;
        WeakReferenceMessenger.Default.Register<BriefingOpenItemsChanged>(this);
        WeakReferenceMessenger.Default.Register<DailyBriefingStateChanged>(this);
        WeakReferenceMessenger.Default.Register<WinoIntelligenceAccessChanged>(this);
        WeakReferenceMessenger.Default.Register<WinoIntelligenceEntitlementChanged>(this);
        WeakReferenceMessenger.Default.Register<WinoAccountProfileUpdatedMessage>(this);
        WeakReferenceMessenger.Default.Register<WinoAccountProfileDeletedMessage>(this);
        _ = RefreshStateAsync(refreshEntitlement: true);
#if DEBUG
        ShellExtrasDebug.Services ??= services;
#endif
    }

    public bool HasUnseenItems => _hasUnseenItems;

    public bool IsAvailable => _hasAccess;

    public event EventHandler? UnseenItemsChanged;

    /// <summary>The panel once created; null until the shell asked for it.</summary>
    public BriefingOpenItemsPanelViewController? Panel => _panel;

    public NSViewController CreatePanel(Action close)
    {
        // The panel outlives a shell (the last account removed, then a new one added): route its
        // close button to the shell that asked for it most recently.
        _close = close;
        if (_panel is not null) return _panel;
        var viewModel = _services.GetRequiredService<BriefingOpenItemsPanelViewModel>();
        _panel = new BriefingOpenItemsPanelViewController(viewModel, _dispatcher, _logger, () => _close?.Invoke());
        return _panel;
    }

    public void Receive(BriefingOpenItemsChanged message) => _ = RefreshStateAsync();
    public void Receive(DailyBriefingStateChanged message) => _ = RefreshStateAsync();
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
    /// <summary>Debug bridge <c>briefing access</c>: shows the toolbar button with the demo items' badge, without a subscription.</summary>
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

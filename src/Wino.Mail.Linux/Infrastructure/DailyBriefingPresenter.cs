using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Linux.Views.Extras;
using Wino.Mail.ViewModels;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>
/// Supplies the open items briefing panel to the shell and tracks the header button the way the Windows ShellWindow
/// does: the briefing is offered only while the signed-in Wino Account can use Intelligence surfaces, and its dot shows
/// when an account is eligible and <see cref="IBriefingOpenItemsService.HasUnseenAsync"/> finds unseen items. The panel
/// is created once and kept.
/// </summary>
internal sealed class DailyBriefingPresenter : IDailyBriefingPresenter,
    IRecipient<DailyBriefingStateChanged>,
    IRecipient<IntelligenceMetadataChanged>,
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
    private BriefingOpenItemsPanel? _panel;
    private Action? _close;
    private bool _hasUnseenItems;
    private bool _hasAccess;

    public DailyBriefingPresenter(IServiceProvider services, IDispatcher dispatcher, IWinoLogger logger, IMessenger messenger,
        ILocalIntelligenceService localIntelligence, IWinoAccountIntelligenceSnapshotService entitlements)
    {
        _services = services;
        _dispatcher = dispatcher;
        _logger = logger;
        _localIntelligence = localIntelligence;
        _entitlements = entitlements;
        // Typed registrations: RegisterAll reflects over the interfaces, which Native AOT cannot keep.
        messenger.Register<DailyBriefingPresenter, DailyBriefingStateChanged>(this, static (r, m) => r.Receive(m));
        messenger.Register<DailyBriefingPresenter, IntelligenceMetadataChanged>(this, static (r, m) => r.Receive(m));
        messenger.Register<DailyBriefingPresenter, WinoIntelligenceAccessChanged>(this, static (r, m) => r.Receive(m));
        messenger.Register<DailyBriefingPresenter, WinoIntelligenceEntitlementChanged>(this, static (r, m) => r.Receive(m));
        messenger.Register<DailyBriefingPresenter, WinoAccountProfileUpdatedMessage>(this, static (r, m) => r.Receive(m));
        messenger.Register<DailyBriefingPresenter, WinoAccountProfileDeletedMessage>(this, static (r, m) => r.Receive(m));
        _ = RefreshStateAsync(refreshEntitlement: true);
    }

    public bool HasUnseenItems => _hasUnseenItems
#if DEBUG
        || DebugForceUnseen
#endif
        ;

    public bool IsAvailable => _hasAccess
#if DEBUG
        || DebugForceAvailable
#endif
        ;

    public event EventHandler? UnseenItemsChanged;

    /// <summary>The panel once created; null until the shell asked for it.</summary>
    public BriefingOpenItemsPanel? Panel => _panel;

    public Gtk.Widget CreatePanel(Action close)
    {
        // The panel outlives a shell: its close button goes to the shell that asked most recently.
        _close = close;
        if (_panel is { } existing) return existing.Root;
        var viewModel = _services.GetRequiredService<BriefingOpenItemsPanelViewModel>();
        _panel = new BriefingOpenItemsPanel(viewModel, _dispatcher, _logger, _services.GetRequiredService<LinuxSenderPictureProvider>(), () => _close);
        return _panel.Root;
    }

    public void Receive(DailyBriefingStateChanged message) => _ = RefreshStateAsync();
    public void Receive(IntelligenceMetadataChanged message)
    {
        if (!message.IsLocalOnly)
            _ = RefreshStateAsync();
    }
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
            var entitlement = await _entitlements.GetEntitlementAsync().ConfigureAwait(false);
            if (!entitlement.CanAccessSurfaces)
            {
                await Publish(hasAccess: false, unseen: false).ConfigureAwait(false);
                return;
            }
            var eligible = await _localIntelligence.GetEligibleAccountsAsync().ConfigureAwait(false);
            var unseen = eligible.Count > 0
                && await _services.GetRequiredService<IBriefingOpenItemsService>().HasUnseenAsync().ConfigureAwait(false);
            await Publish(hasAccess: true, unseen).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, nameof(DailyBriefingPresenter));
            await Publish(hasAccess: false, unseen: false).ConfigureAwait(false);
        }
    }

    private Task Publish(bool hasAccess, bool unseen) => _dispatcher.ExecuteOnUIThread(() =>
    {
        var changed = _hasUnseenItems != unseen || _hasAccess != hasAccess;
        _hasAccess = hasAccess;
        _hasUnseenItems = unseen;
        if (changed) UnseenItemsChanged?.Invoke(this, EventArgs.Empty);
    });

#if DEBUG
    /// <summary>Shows the header button without an entitlement, so agents can reach the panel's real unavailable state.</summary>
    internal bool DebugForceAvailable { get; private set; }

    internal void DebugSetForceAvailable(bool on)
    {
        DebugForceAvailable = on;
        UnseenItemsChanged?.Invoke(this, EventArgs.Empty);
    }

    internal bool DebugForceUnseen { get; private set; }

    internal void DebugSetForceUnseen(bool on)
    {
        DebugForceUnseen = on;
        UnseenItemsChanged?.Invoke(this, EventArgs.Empty);
    }
#endif
}

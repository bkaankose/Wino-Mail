using Android.Content;
using Android.Views;
using CommunityToolkit.Mvvm.Messaging;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.SideSheet;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Mail.Android.Views.Extras;

/// <summary>
/// The Daily briefing on Android (Windows ShellWindow title-bar button and BriefingOpenItemsPanel; Mac DailyBriefingPresenter):
/// the app bar action shows while the signed-in Wino account can use Intelligence surfaces, and its badge means a category
/// shows new items (<see cref="IBriefingOpenItemsService.HasUnseenAsync"/>) for an eligible account. It shows the one
/// <see cref="BriefingOpenItemsPanelView"/> over the shared <see cref="BriefingOpenItemsPanelViewModel"/> in a modal bottom
/// sheet on compact widths and a modal side sheet on medium and expanded widths.
/// </summary>
public sealed class AndroidDailyBriefingPresenter : IDisposable,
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
    private readonly ILocalIntelligenceService _localIntelligence;
    private readonly IWinoAccountIntelligenceSnapshotService _entitlements;
    private readonly IBriefingOpenItemsService _openItems;
    private BriefingOpenItemsPanelViewModel? _viewModel;
    private global::Android.App.Dialog? _sheet;
    private DailyBriefingShellState _state = DailyBriefingShellState.Unavailable;

    public AndroidDailyBriefingPresenter(IServiceProvider services, IDispatcher dispatcher,
        ILocalIntelligenceService localIntelligence, IWinoAccountIntelligenceSnapshotService entitlements, IBriefingOpenItemsService openItems)
    {
        _services = services;
        _dispatcher = dispatcher;
        _localIntelligence = localIntelligence;
        _entitlements = entitlements;
        _openItems = openItems;
        // One registration per message (trim-safe).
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

    /// <summary>True while the briefing can be shown at all (Windows hides the title-bar button otherwise).</summary>
    public bool IsAvailable => _state.IsAvailable;

    /// <summary>True when the briefing has unseen items (the badge on the app bar action).</summary>
    public bool HasUnseenItems => _state.HasUnseenItems;

    /// <summary>Raised on the UI thread when <see cref="IsAvailable"/> or <see cref="HasUnseenItems"/> changes.</summary>
    public event EventHandler? StateChanged;

    public bool IsOpen => _sheet?.IsShowing == true;

    /// <summary>Shows the briefing: a bottom sheet on compact widths, a side sheet otherwise. Main thread.</summary>
    public void Show(Context context, bool compact) => Present(context, compact, requireAccess: true);

    /// <summary>Closes the sheet (a mode switch, the host page going away).</summary>
    public void Close()
    {
        var sheet = _sheet;
        _sheet = null;
        if (sheet?.IsShowing == true) sheet.Dismiss();
    }

#if DEBUG
    /// <summary>Debug only: opens the sheet without the entitlement so its layout can be checked on the emulator.</summary>
    internal BriefingOpenItemsPanelViewModel ShowForLayoutCheck(Context context, bool compact)
    {
        Present(context, compact, requireAccess: false);
        return ViewModel();
    }

    /// <summary>The panel's ViewModel while the sheet is open (debug commands act on it).</summary>
    internal BriefingOpenItemsPanelViewModel? OpenViewModel => IsOpen ? _viewModel : null;

    /// <summary>Debug command <c>briefing access</c>: shows the app bar action with the demo items' badge, without a subscription.</summary>
    internal static bool DebugAccess { get; set; }

    internal Task DebugRefreshAsync() => RefreshStateAsync();
#endif

    private BriefingOpenItemsPanelViewModel ViewModel() => _viewModel ??= _services.GetRequiredService<BriefingOpenItemsPanelViewModel>();

    private void Present(Context context, bool compact, bool requireAccess)
    {
        if (requireAccess && !IsAvailable) return;
        Close();
        var viewModel = ViewModel();
        var panel = new BriefingOpenItemsPanelView(context, viewModel, _dispatcher, showHandle: compact);
        global::Android.App.Dialog sheet;
        if (compact)
        {
            var bottom = new BottomSheetDialog(context);
            int screen = context.Resources?.DisplayMetrics?.HeightPixels ?? 0;
            int height = (int)(screen * WinoColors.Fraction(context, Resource.Fraction.wino_m3_briefing_sheet_screen_fraction));
            bottom.SetContentView(panel, new global::Android.Widget.FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, height));
            bottom.Behavior.PeekHeight = height;
            bottom.Behavior.SkipCollapsed = true;
            bottom.Behavior.State = BottomSheetBehavior.StateExpanded;
            sheet = bottom;
        }
        else
        {
            var side = new SideSheetDialog(context);
            int width = WinoTokens.Px(context, Resource.Dimension.wino_m3_briefing_side_width);
            side.SetContentView(panel, new global::Android.Widget.FrameLayout.LayoutParams(width, ViewGroup.LayoutParams.MatchParent));
            // The Material side sheet container is 256 dp by default; the briefing uses the 400 dp Windows panel width.
            if (side.FindViewById(Resource.Id.m3_side_sheet) is { LayoutParameters: { } container } sheetView)
            {
                container.Width = width;
                sheetView.LayoutParameters = container;
            }
            sheet = side;
        }
        panel.CloseRequested += (_, _) => sheet.Dismiss();
        sheet.DismissEvent += (_, _) =>
        {
            panel.Detach();
            if (ReferenceEquals(_sheet, sheet)) _sheet = null;
            StateChanged?.Invoke(this, EventArgs.Empty);
        };
        _sheet = sheet;
        sheet.Show();
        panel.Attach();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// "Open briefing" from Settings (Windows ShellWindow, Mac WinoAppShellViewController): Settings closes and the sheet
    /// opens over the current mode once the shell is back on screen.
    /// </summary>
    public void Receive(DailyBriefingOpenRequested message) => _ = OpenRequestedAsync();

    private async Task OpenRequestedAsync()
    {
        try
        {
            if (_services.GetService<Infrastructure.AndroidNavigationService>() is not { } navigation) return;
            await ((Wino.Mail.ViewModels.Navigation.INavigationHost)navigation).CloseSettingsAsync();
            if (!navigation.IsShellReady && !await navigation.EnsureShellAsync(navigation.ActiveMode)) return;
            // The shell's panes are placed after Settings closes, so the sheet opens on the next main-thread turn.
            await _dispatcher.ExecuteOnUIThread(() =>
            {
                if (navigation.Activity is not { IsDestroyed: false } activity) return;
                activity.Window?.DecorView?.Post(() =>
                {
                    if (activity.IsDestroyed || IsOpen) return;
                    bool compact = _services.GetService<Infrastructure.IWindowSizeClassService>()?.WidthClass is null or Infrastructure.WindowWidthClass.Compact;
                    Show(activity, compact);
                });
            });
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "The Daily briefing could not be opened from Settings.");
        }
    }

    public void Dispose() => WeakReferenceMessenger.Default.UnregisterAll(this);

    public void Receive(DailyBriefingStateChanged message) => _ = RefreshStateAsync();
    public void Receive(BriefingOpenItemsChanged message) => _ = RefreshStateAsync();
    public void Receive(WinoIntelligenceAccessChanged message) => _ = RefreshStateAsync();
    public void Receive(WinoAccountProfileUpdatedMessage message) => _ = RefreshStateAsync();
    public void Receive(WinoAccountProfileDeletedMessage message) => _ = RefreshStateAsync();

    public void Receive(WinoIntelligenceEntitlementChanged message)
    {
        if (message.Entitlement.CanAccessSurfaces) _ = RefreshStateAsync();
        else _ = Publish(DailyBriefingShellState.Unavailable);
    }

    private async Task RefreshStateAsync(bool refreshEntitlement = false)
    {
        try
        {
            if (refreshEntitlement)
            {
                try { await _entitlements.RefreshEntitlementAsync().ConfigureAwait(false); }
                catch (Exception exception) { Serilog.Log.Warning(exception, "The Wino account entitlement could not be refreshed for the Daily briefing."); }
            }
#if DEBUG
            if (DebugAccess)
            {
                await Publish(new DailyBriefingShellState(true, await _openItems.HasUnseenAsync().ConfigureAwait(false))).ConfigureAwait(false);
                return;
            }
#endif
            var entitlement = await _entitlements.GetEntitlementAsync().ConfigureAwait(false);
            var hasAccess = entitlement.CanAccessSurfaces;
            var unseen = hasAccess
                && (await _localIntelligence.GetEligibleAccountsAsync().ConfigureAwait(false)).Count > 0
                && await _openItems.HasUnseenAsync().ConfigureAwait(false);
            await Publish(new DailyBriefingShellState(hasAccess, unseen)).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Failed to refresh the Daily briefing state.");
            await Publish(DailyBriefingShellState.Unavailable).ConfigureAwait(false);
        }
    }

    private Task Publish(DailyBriefingShellState state) => _dispatcher.ExecuteOnUIThread(() =>
    {
        bool changed = state != _state;
        _state = state;
        // Losing access closes an open briefing (Windows ShellWindow).
        if (!state.IsAvailable) Close();
        if (changed) StateChanged?.Invoke(this, EventArgs.Empty);
    });
}

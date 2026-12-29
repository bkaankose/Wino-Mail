using System;
using CommunityToolkit.WinUI;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Selectors;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Mail.ViewModels.Common;
using WinoNavigationMode = Wino.Core.Domain.Models.Navigation.NavigationMode;

namespace Wino.Mail.WinUI;

public partial class BasePage : Page, IRecipient<LanguageChanged>
{
    [GeneratedDependencyProperty]
    public partial FlyoutBase? HeaderFlyout { get; set; }

    [GeneratedDependencyProperty]
    public partial FlyoutBase? FilterFlyout { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string SelectedHeaderButtonTitle { get; set; }

    [GeneratedDependencyProperty(DefaultValue = true)]
    public partial bool ShowsSearchScopeAndReach { get; set; }

    /// <summary>The search box in the title bar adds the Smart pill for this page.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsSmartSearchAvailable { get; set; }

    /// <summary>A light runs around the search box while this page waits for an answer.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsSmartSearching { get; set; }

    private bool _isPreparedForClose;

    // The frame whose page held keyboard focus when it navigated away; the page that replaces it takes the focus.
    private static WeakReference<Frame>? s_frameLosingFocus;

    public BasePage()
    {
        KeyboardFocusRecovery.EnsureTracking();
    }

    /// <summary>
    /// The shell's own page: focus in its navigation pane or mode switcher is not focus inside the content, so a page
    /// opened from the content takes it from there.
    /// </summary>
    internal virtual bool IsNavigationChrome => false;

    /// <summary>
    /// Whether this page takes keyboard focus after it is navigated to while the user worked in the area it replaces.
    /// A page that places focus itself returns false.
    /// </summary>
    protected virtual bool MovesFocusAfterNavigation => true;

    /// <summary>The element that gets keyboard focus after navigation; by default the first one in tab order.</summary>
    protected virtual DependencyObject? GetNavigationFocusTarget() => FocusManager.FindFirstFocusableElement(this);

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (s_frameLosingFocus?.TryGetTarget(out var frame) != true || !ReferenceEquals(frame, Frame))
            return;

        s_frameLosingFocus = null;

        if (!MovesFocusAfterNavigation)
        {
            KeyboardFocusRecovery.Unpark();
            return;
        }

        // The first attempt runs before the page is first rendered, so focus goes from the parked frame straight to
        // the page. Content that only appears once the page has loaded gets a second attempt.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, FocusBeforeFirstRender);

        if (IsLoaded)
            QueueFocusAfterNavigation();
        else
            Loaded += FocusAfterNavigationLoaded;
    }

    protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        base.OnNavigatingFrom(e);

        if (Frame is not { } frame)
            return;

        if (IsFocusInNavigationArea(frame))
        {
            s_frameLosingFocus = new WeakReference<Frame>(frame);
            KeyboardFocusRecovery.Park(frame, this);
        }
        else if (s_frameLosingFocus?.TryGetTarget(out var pending) == true && ReferenceEquals(pending, frame))
        {
            s_frameLosingFocus = null;
        }
    }

    /// <summary>
    /// The user works in the area a navigation replaces when focus is in the page itself or, for a frame nested in a
    /// content page (Settings, the reader), anywhere in that page. Focus in the shell's chrome, such as the mode
    /// switcher or a folder, stays where it is.
    /// </summary>
    private bool IsFocusInNavigationArea(Frame frame)
    {
        var focused = KeyboardFocusRecovery.GetFocusedElement(XamlRoot);

        if (focused is null)
            return false;

        var hostPage = KeyboardFocusRecovery.FindHostPage(VisualTreeHelper.GetParent(frame));
        DependencyObject area = hostPage is { IsNavigationChrome: false } ? hostPage : this;

        return KeyboardFocusRecovery.IsWithin(focused, area);
    }

    private void FocusAfterNavigationLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= FocusAfterNavigationLoaded;
        QueueFocusAfterNavigation();
    }

    private void QueueFocusAfterNavigation()
        => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, FocusAfterNavigation);

    private void FocusBeforeFirstRender()
    {
        if (_isPreparedForClose || XamlRoot is null)
            return;

        UpdateLayout();
        TryTakeFocusAfterNavigation();
    }

    private void FocusAfterNavigation()
    {
        if (!_isPreparedForClose)
            TryTakeFocusAfterNavigation();

        KeyboardFocusRecovery.Unpark();
    }

    private void TryTakeFocusAfterNavigation()
    {
        if (!KeyboardFocusRecovery.HasFocusFallenBack(XamlRoot))
        {
            KeyboardFocusRecovery.Unpark();
            return;
        }

        if ((GetNavigationFocusTarget() ?? GetSurroundingFocusTarget()) is { } target && KeyboardFocusRecovery.TryFocusNow(target))
            KeyboardFocusRecovery.Unpark();
    }

    /// <summary>
    /// A page with nothing to focus, such as the empty reader after a draft is discarded, leaves focus to the content
    /// page around its frame: its selected list item, for example the message list.
    /// </summary>
    private DependencyObject? GetSurroundingFocusTarget()
        => Frame is { } frame && KeyboardFocusRecovery.FindHostPage(VisualTreeHelper.GetParent(frame)) is { IsNavigationChrome: false } host
            ? KeyboardFocusRecovery.FindPreferredFocusTarget(host)
            : null;

    // The translation service sends this from a background thread.
    public void Receive(LanguageChanged message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isPreparedForClose)
                OnLanguageChanged();
        });
    }

    public virtual void OnLanguageChanged() { }

    /// <summary>
    /// Register message recipients for this page. Override to register specific message types.
    /// </summary>
    protected virtual void RegisterRecipients() { }

    /// <summary>
    /// Unregister message recipients for this page. Override to unregister specific message types.
    /// </summary>
    protected virtual void UnregisterRecipients() { }

    public virtual CoreBaseViewModel? AssociatedViewModel => null;

    public virtual void PrepareForClose()
    {
        if (_isPreparedForClose)
            return;

        _isPreparedForClose = true;

        WeakReferenceMessenger.Default.Unregister<LanguageChanged>(this);
        UnregisterRecipients();
        ReleasePageResources();
    }

    /// <summary>
    /// Releases what the page's own resources would otherwise keep alive. Runs once on either
    /// way a page goes away: navigation, or teardown of the frame that hosts it.
    /// </summary>
    protected virtual void ReleasePageResources() { }

    protected void ReleaseTemplateSelector(string resourceKey)
    {
        if (Resources.TryGetValue(resourceKey, out var resource) && resource is IReleasableTemplateSelector selector)
        {
            selector.ReleaseTemplates();
        }
    }

    protected void ResetPreparedForCloseState()
    {
        _isPreparedForClose = false;
    }

    protected bool IsPreparedForClose => _isPreparedForClose;
}

public abstract class BasePage<T> : BasePage where T : CoreBaseViewModel
{
    public T ViewModel { get; } = WinoApplication.Current.Services.GetService<T>() ?? throw new ArgumentException($"Can't resolve '{typeof(T)}' as view model.");
    public override CoreBaseViewModel AssociatedViewModel => ViewModel;

    protected BasePage()
    {
        ViewModel.Dispatcher = new WinUIDispatcher(DispatcherQueue);

        Loaded += PageLoaded;
        Unloaded += PageUnloaded;
    }

    private void PageUnloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= PageLoaded;
        Unloaded -= PageUnloaded;
    }

    private void PageLoaded(object sender, RoutedEventArgs e) => ViewModel.OnPageLoaded();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        var mode = GetNavigationMode(e.NavigationMode);
        var parameter = e.Parameter;

        ResetPreparedForCloseState();
        WeakReferenceMessenger.Default.Register<LanguageChanged>(this);
        RegisterRecipients();

        ViewModel.OnNavigatedTo(mode, parameter);
    }

    protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        base.OnNavigatingFrom(e);

        var mode = GetNavigationMode(e.NavigationMode);
        var parameter = e.Parameter;

        PrepareForClose(mode, parameter);
    }

    public override void PrepareForClose()
    {
        PrepareForClose(WinoNavigationMode.New, null);
    }

    private void PrepareForClose(WinoNavigationMode mode, object? parameter)
    {
        if (IsPreparedForClose)
            return;

        base.PrepareForClose();
        ViewModel.OnNavigatedFrom(mode, parameter!);
    }

    private WinoNavigationMode GetNavigationMode(NavigationMode mode)
    {
        return (WinoNavigationMode)mode;
    }
}

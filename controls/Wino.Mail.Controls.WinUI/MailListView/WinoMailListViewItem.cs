using System;
using System.Numerics;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.WinUI;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.UI.ViewManagement;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.Core.HoverActions;
using Wino.Mail.Controls.HoverActions;
using WinRT;

namespace Wino.Mail.Controls.MailListView;

/// <summary>
/// A mail row container that owns hover action visibility itself instead of delegating it to
/// <c>CommonStates</c>. The visual state manager hides the actions on every pointer exit, which
/// is wrong while a context menu opened from the row is still on screen, so the show/hide policy
/// and its entrance animation live here.
/// </summary>
[TemplatePart(Name = HoverActionsHostPartName, Type = typeof(FrameworkElement))]
[TemplatePart(Name = HoverActionsPresenterPartName, Type = typeof(FrameworkElement))]
[TemplatePart(Name = SelectionIndicatorPartName, Type = typeof(FrameworkElement))]
public sealed partial class WinoMailListViewItem : ListViewItem
{
    private const string HoverActionsHostPartName = "HoverActionsHost";
    private const string HoverActionsPresenterPartName = "HoverActionsPresenter";
    private const string SelectionIndicatorPartName = "SelectionIndicator";
    private const double SelectionIndicatorInset = 16;
    private const double SelectionIndicatorMinLength = 16;

    private const float SlideDistance = 24f;
    private const float PopupStartScale = 0.85f;

    private static readonly TimeSpan ShowDuration = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan HideDuration = TimeSpan.FromMilliseconds(90);
    private static readonly UISettings SharedUISettings = new();

    private FrameworkElement? _hoverActionsHost;
    private FrameworkElement? _hoverActionsHostParent;
    private FrameworkElement? _hoverActionsPresenter;
    private Visual? _hoverActionsVisual;
    private FrameworkElement? _selectionIndicator;
    private FrameworkElement? _selectionIndicatorHost;
    private long _hoverActionsGeneration;
    private bool _isPointerOver;
    private bool _isContextMenuOpen;
    private bool _areHoverActionsShown;

    internal WinoMailListView? OwnerList { get; set; }

    [GeneratedDependencyProperty]
    public partial MailListRow? Row { get; set; }

    [GeneratedDependencyProperty(DefaultValue = HoverActionKind.None)]
    public partial HoverActionKind LeftHoverAction { get; set; }

    [GeneratedDependencyProperty(DefaultValue = HoverActionKind.None)]
    public partial HoverActionKind CenterHoverAction { get; set; }

    [GeneratedDependencyProperty(DefaultValue = HoverActionKind.None)]
    public partial HoverActionKind RightHoverAction { get; set; }

    [GeneratedDependencyProperty]
    public partial object? HoverActionLabels { get; set; }

    [GeneratedDependencyProperty]
    public partial ICommand? HoverActionCommand { get; set; }

    [GeneratedDependencyProperty(DefaultValue = HoverActionAnimation.Popup)]
    public partial HoverActionAnimation HoverActionAnimation { get; set; }

    [GeneratedDependencyProperty(DefaultValue = HoverActionPosition.RightCenter)]
    public partial HoverActionPosition HoverActionPosition { get; set; }

    [GeneratedDependencyProperty(DefaultValue = HoverActionButtonSize.Small)]
    public partial HoverActionButtonSize HoverActionButtonSize { get; set; }

    /// <summary>
    /// Preview hosts show the swipe affordance but must not run the operation behind it.
    /// </summary>
    [GeneratedDependencyProperty(DefaultValue = true)]
    public partial bool AreSwipeOperationsEnabled { get; set; }

    /// <summary>Forwarded to the swipe control in the template so swipe items follow the row's account too.</summary>
    [GeneratedDependencyProperty]
    public partial IMailListActionResolver? ActionResolver { get; set; }

    private readonly List<IMailListSourceItem> _automationSources = [];

    private MailListRow? _automationRow;
    private bool _automationExpanded;

    public WinoMailListViewItem()
    {
        // This is a templated control, with no XAML code-behind lifecycle events.
        Loaded += OnAutomationLoaded;
        Unloaded += OnAutomationUnloaded;
    }

    private void OnAutomationLoaded(object sender, RoutedEventArgs args)
    {
        _automationExpanded = _automationRow?.IsExpanded == true;
        if (_automationRow is not null)
        {
            _automationRow.PropertyChanged -= OnAutomationRowChanged;
            _automationRow.PropertyChanged += OnAutomationRowChanged;
        }
        RefreshAutomationSources();
        InvalidateAutomationPeer();
    }

    private void OnAutomationUnloaded(object sender, RoutedEventArgs args)
    {
        if (_automationRow is not null) _automationRow.PropertyChanged -= OnAutomationRowChanged;
        foreach (var source in _automationSources) source.PropertyChanged -= OnAutomationSourceChanged;
        _automationSources.Clear();
    }

    partial void OnRowChanged(MailListRow? newValue)
    {
        if (_automationRow is not null) _automationRow.PropertyChanged -= OnAutomationRowChanged;
        _automationRow = newValue;
        _automationExpanded = newValue?.IsExpanded == true;
        if (IsLoaded && newValue is not null) newValue.PropertyChanged += OnAutomationRowChanged;
        RefreshAutomationSources();
        InvalidateAutomationPeer();
    }

    private void OnAutomationRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MailListRow.IsExpanded) && Row?.IsThreadHead == true)
        {
            var expanded = Row.IsExpanded;
            if (expanded != _automationExpanded)
            {
                FrameworkElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(
                    ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
                    _automationExpanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed,
                    expanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
                _automationExpanded = expanded;
            }
        }
        // A thread can keep its row identity while gaining or losing messages.
        if (args.PropertyName is nameof(MailListRow.Thread) or nameof(MailListRow.LeafItems))
            RefreshAutomationSources();
        InvalidateAutomationPeer();
    }

    private void RefreshAutomationSources()
    {
        foreach (var source in _automationSources) source.PropertyChanged -= OnAutomationSourceChanged;
        _automationSources.Clear();
        if (!IsLoaded || Row is null) return;
        foreach (var source in Row.LeafItems)
        {
            _automationSources.Add(source);
            source.PropertyChanged += OnAutomationSourceChanged;
        }
    }

    private void OnAutomationSourceChanged(object? sender, PropertyChangedEventArgs args) => InvalidateAutomationPeer();

    private void InvalidateAutomationPeer()
    {
        if (DispatcherQueue.HasThreadAccess)
            FrameworkElementAutomationPeer.FromElement(this)?.InvalidatePeer();
        else
            DispatcherQueue.TryEnqueue(() => FrameworkElementAutomationPeer.FromElement(this)?.InvalidatePeer());
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        DetachHoverActionParts();

        _hoverActionsHost = GetTemplateChild(HoverActionsHostPartName) as FrameworkElement;
        _hoverActionsHostParent = _hoverActionsHost?.Parent as FrameworkElement;

        // Templates that do not carry a dedicated presenter animate the host itself.
        _hoverActionsPresenter = GetTemplateChild(HoverActionsPresenterPartName) as FrameworkElement
            ?? _hoverActionsHost;

        if (_hoverActionsPresenter is not null)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(_hoverActionsPresenter, true);
            _hoverActionsVisual = ElementCompositionPreview.GetElementVisual(_hoverActionsPresenter);
            _hoverActionsPresenter.SizeChanged += OnHoverActionsPresenterSizeChanged;
            UpdateHoverActionsCenterPoint();
        }

        ResetHoverActions();

        if (_selectionIndicatorHost is not null)
        {
            _selectionIndicatorHost.SizeChanged -= OnSelectionIndicatorHostSizeChanged;
        }

        _selectionIndicator = GetTemplateChild(SelectionIndicatorPartName) as FrameworkElement;
        _selectionIndicatorHost = _selectionIndicator?.Parent as FrameworkElement;

        if (_selectionIndicatorHost is not null)
        {
            _selectionIndicatorHost.SizeChanged += OnSelectionIndicatorHostSizeChanged;
        }
    }

    /// <summary>
    /// The indicator keeps its fixed inset on rows of two lines or more. Single-line rows are too short for that inset,
    /// which would leave no indicator at all, so there it shrinks to keep a minimum length centred in the row.
    /// </summary>
    private void OnSelectionIndicatorHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_selectionIndicator is null) return;

        var height = e.NewSize.Height;
        var inset = height >= SelectionIndicatorMinLength + 2 * SelectionIndicatorInset
            ? SelectionIndicatorInset
            : Math.Max(0, (height - SelectionIndicatorMinLength) / 2);

        var margin = _selectionIndicator.Margin;
        if (margin.Top != inset || margin.Bottom != inset)
        {
            _selectionIndicator.Margin = new Thickness(margin.Left, inset, margin.Right, inset);
        }
    }

    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);
        UpdatePointerOver(e, isOver: true);
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        base.OnPointerMoved(e);

        // Re-syncs hover after a context menu dismissal, which leaves the row without a fresh
        // enter even though the pointer never left it.
        UpdatePointerOver(e, isOver: true);
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        UpdatePointerOver(e, isOver: false);
    }

    protected override void OnPointerCanceled(PointerRoutedEventArgs e)
    {
        base.OnPointerCanceled(e);
        SetPointerOver(false);
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        SetPointerOver(false);
    }

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        OwnerList?.RecordPointerPressed(Row, IsSelected);
        base.OnPointerPressed(e);
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new WinoMailListViewItemAutomationPeer(this);

    /// <summary>
    /// Keeps hover actions on screen while a context menu opened from this row is showing.
    /// </summary>
    internal void SetContextMenuOpen(bool isOpen)
    {
        if (_isContextMenuOpen == isOpen)
        {
            return;
        }

        _isContextMenuOpen = isOpen;

        // The menu swallowed the pointer exit, so hover is dropped on close and restored by the
        // next pointer move over the row.
        if (!isOpen)
        {
            _isPointerOver = false;
        }

        UpdateHoverActionsVisibility(useTransitions: true);
    }

    /// <summary>
    /// Snaps hover actions back to hidden. Containers are recycled, so a reused row must not
    /// inherit the previous row's hover state or animate out of it.
    /// </summary>
    internal void ResetHoverActions()
    {
        _isPointerOver = false;
        _isContextMenuOpen = false;
        _areHoverActionsShown = false;
        _hoverActionsGeneration++;

        if (_hoverActionsVisual is not null)
        {
            _hoverActionsVisual.StopAnimation(nameof(Visual.Opacity));
            _hoverActionsVisual.StopAnimation(nameof(Visual.Scale));
            _hoverActionsVisual.StopAnimation("Translation");
            ApplyRestingState(isShown: false);
        }

        if (_hoverActionsHost is not null)
        {
            _hoverActionsHost.IsHitTestVisible = false;
            _hoverActionsHost.Visibility = Visibility.Collapsed;
        }
    }

    private void DetachHoverActionParts()
    {
        if (_hoverActionsPresenter is not null)
        {
            _hoverActionsPresenter.SizeChanged -= OnHoverActionsPresenterSizeChanged;
        }

        _hoverActionsHost = null;
        _hoverActionsHostParent = null;
        _hoverActionsPresenter = null;
        _hoverActionsVisual = null;
    }

    private void OnHoverActionsPresenterSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateHoverActionsCenterPoint();

    private void UpdateHoverActionsCenterPoint()
    {
        if (_hoverActionsPresenter is null || _hoverActionsVisual is null)
        {
            return;
        }

        _hoverActionsVisual.CenterPoint = new Vector3(
            (float)_hoverActionsPresenter.ActualWidth / 2f,
            (float)_hoverActionsPresenter.ActualHeight / 2f,
            0f);
    }

    private void UpdatePointerOver(PointerRoutedEventArgs e, bool isOver)
    {
        // Touch contacts raise enter and exit pairs while the list is flicked. Hover actions are
        // a pointer affordance and must not flash during a scroll.
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            return;
        }

        SetPointerOver(isOver);
    }

    private void SetPointerOver(bool isOver)
    {
        // An open context menu owns the pointer, so the exit it causes is not a real hover loss.
        if (!isOver && _isContextMenuOpen)
        {
            return;
        }

        if (_isPointerOver == isOver)
        {
            return;
        }

        _isPointerOver = isOver;
        UpdateHoverActionsVisibility(useTransitions: true);
    }

    private void UpdateHoverActionsVisibility(bool useTransitions)
    {
        var shouldShow = _isPointerOver || _isContextMenuOpen;

        if (_areHoverActionsShown == shouldShow)
        {
            return;
        }

        _areHoverActionsShown = shouldShow;

        if (_hoverActionsHost is null || _hoverActionsVisual is null)
        {
            return;
        }

        var generation = ++_hoverActionsGeneration;
        var animation = useTransitions && SharedUISettings.AnimationsEnabled
            ? HoverActionAnimation
            : HoverActionAnimation.NoAnimation;

        _hoverActionsHost.IsHitTestVisible = shouldShow;

        if (shouldShow)
        {
            // The actions overlay the row. Capped at the row's height they can never make a short (single-line) row
            // grow while the pointer is over it, which would also replay the entrance animation at the new size.
            var rowHeight = _hoverActionsHostParent?.ActualHeight ?? 0;
            if (rowHeight > 0)
            {
                _hoverActionsHost.MaxHeight = rowHeight;
            }
            else
            {
                _hoverActionsHost.ClearValue(MaxHeightProperty);
            }

            _hoverActionsHost.Visibility = Visibility.Visible;
        }

        if (animation == HoverActionAnimation.NoAnimation)
        {
            ApplyRestingState(shouldShow);

            if (!shouldShow)
            {
                _hoverActionsHost.Visibility = Visibility.Collapsed;
            }

            return;
        }

        if (shouldShow)
        {
            PlayShowAnimation(animation);
        }
        else
        {
            PlayHideAnimation(animation, generation);
        }
    }

    private void ApplyRestingState(bool isShown)
    {
        if (_hoverActionsVisual is null)
        {
            return;
        }

        _hoverActionsVisual.Opacity = isShown ? 1f : 0f;
        _hoverActionsVisual.Scale = Vector3.One;
        _hoverActionsVisual.Properties.InsertVector3("Translation", Vector3.Zero);
    }

    private void PlayShowAnimation(HoverActionAnimation animation)
    {
        if (_hoverActionsVisual is null)
        {
            return;
        }

        var compositor = _hoverActionsVisual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1f));

        UpdateHoverActionsCenterPoint();

        _hoverActionsVisual.Opacity = 0f;
        _hoverActionsVisual.Scale = animation == HoverActionAnimation.Popup
            ? new Vector3(PopupStartScale, PopupStartScale, 1f)
            : Vector3.One;
        _hoverActionsVisual.Properties.InsertVector3(
            "Translation",
            animation == HoverActionAnimation.Slide ? GetSlideOffset() : Vector3.Zero);

        var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
        opacityAnimation.Duration = ShowDuration;
        opacityAnimation.InsertKeyFrame(1f, 1f, easing);
        _hoverActionsVisual.StartAnimation(nameof(Visual.Opacity), opacityAnimation);

        if (animation == HoverActionAnimation.Popup)
        {
            var scaleAnimation = compositor.CreateVector3KeyFrameAnimation();
            scaleAnimation.Duration = ShowDuration;
            scaleAnimation.InsertKeyFrame(1f, Vector3.One, easing);
            _hoverActionsVisual.StartAnimation(nameof(Visual.Scale), scaleAnimation);
        }
        else
        {
            var translationAnimation = compositor.CreateVector3KeyFrameAnimation();
            translationAnimation.Duration = ShowDuration;
            translationAnimation.InsertKeyFrame(1f, Vector3.Zero, easing);
            _hoverActionsVisual.StartAnimation("Translation", translationAnimation);
        }
    }

    private void PlayHideAnimation(HoverActionAnimation animation, long generation)
    {
        if (_hoverActionsVisual is null)
        {
            return;
        }

        var compositor = _hoverActionsVisual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.7f, 0f),
            new Vector2(1f, 0.5f));

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

        var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
        opacityAnimation.Duration = HideDuration;
        opacityAnimation.InsertKeyFrame(1f, 0f, easing);
        _hoverActionsVisual.StartAnimation(nameof(Visual.Opacity), opacityAnimation);

        if (animation == HoverActionAnimation.Popup)
        {
            var scaleAnimation = compositor.CreateVector3KeyFrameAnimation();
            scaleAnimation.Duration = HideDuration;
            scaleAnimation.InsertKeyFrame(1f, new Vector3(PopupStartScale, PopupStartScale, 1f), easing);
            _hoverActionsVisual.StartAnimation(nameof(Visual.Scale), scaleAnimation);
        }
        else
        {
            var translationAnimation = compositor.CreateVector3KeyFrameAnimation();
            translationAnimation.Duration = HideDuration;
            translationAnimation.InsertKeyFrame(1f, GetSlideOffset(), easing);
            _hoverActionsVisual.StartAnimation("Translation", translationAnimation);
        }

        batch.End();

        batch.Completed += (_, _) =>
        {
            // A newer show or a container recycle already claimed the visual.
            if (generation != _hoverActionsGeneration || _hoverActionsHost is null)
            {
                return;
            }

            _hoverActionsHost.Visibility = Visibility.Collapsed;
        };
    }

    private Vector3 GetSlideOffset() => HoverActionPosition switch
    {
        HoverActionPosition.TopCenter => new Vector3(0f, -SlideDistance, 0f),
        HoverActionPosition.BottomCenter => new Vector3(0f, SlideDistance, 0f),
        _ => new Vector3(SlideDistance, 0f, 0f),
    };
}

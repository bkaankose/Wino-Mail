using System.Threading.Tasks;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.ViewManagement;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.ViewModels.Calendar.Messages;
namespace Wino.Mail.WinUI.Controls.Calendar;

public sealed partial class CalendarItemControl : UserControl
{
    // Height tiers, from the XAML text metrics: the text panel starts 3 px down and a 13 px SemiBold
    // title line is 18 px tall. Taller timed tiles flow their text in CalendarTileTextPanel.
    private const double TextTopMargin = 3d;
    private const double TitleLineHeight = 18d;

    private const double CompactTierMinHeight = 14d;

    private const double SingleLineTierMinHeight = TextTopMargin + TitleLineHeight;

    private const double AttributeIconsMinWidth = 48d;

    [CommunityToolkit.WinUI.GeneratedDependencyProperty]
    public partial bool ProtectTitle { get; set; }

    [CommunityToolkit.WinUI.GeneratedDependencyProperty]
    public partial bool IsDragDisabled { get; set; }

    [CommunityToolkit.WinUI.GeneratedDependencyProperty]
    public partial Brush? TileBackground { get; set; }

    [CommunityToolkit.WinUI.GeneratedDependencyProperty]
    public partial Brush? TileAccent { get; set; }

    [CommunityToolkit.WinUI.GeneratedDependencyProperty]
    public partial Brush? TileHover { get; set; }

    [CommunityToolkit.WinUI.GeneratedDependencyProperty]
    public partial Brush? TileTextBrush { get; set; }

    [CommunityToolkit.WinUI.GeneratedDependencyProperty]
    public partial Brush? TileOutline { get; set; }

    private readonly IContextMenuItemService _contextMenuItemService;
#if DEBUG
    private readonly INotificationBuilder _notificationBuilder;
#endif

    // Single tap has a delay to report double taps properly.
    private bool isSingleTap = false;

    public static readonly DependencyProperty CalendarItemProperty = DependencyProperty.Register(nameof(CalendarItem), typeof(CalendarItemViewModel), typeof(CalendarItemControl), new PropertyMetadata(null, new PropertyChangedCallback(OnCalendarItemChanged)));
    public static readonly DependencyProperty IsDraggingProperty = DependencyProperty.Register(nameof(IsDragging), typeof(bool), typeof(CalendarItemControl), new PropertyMetadata(false));
    public static readonly DependencyProperty IsCustomEventAreaProperty = DependencyProperty.Register(nameof(IsCustomEventArea), typeof(bool), typeof(CalendarItemControl), new PropertyMetadata(false));

    /// <summary>
    /// Whether the control is displaying as regular event or all-multi day area in the day control.
    /// </summary>
    public bool IsCustomEventArea
    {
        get { return (bool)GetValue(IsCustomEventAreaProperty); }
        set { SetValue(IsCustomEventAreaProperty, value); }
    }

    public CalendarItemViewModel CalendarItem
    {
        get { return (CalendarItemViewModel)GetValue(CalendarItemProperty); }
        set { SetValue(CalendarItemProperty, value); }
    }

    public bool IsDragging
    {
        get { return (bool)GetValue(IsDraggingProperty); }
        set { SetValue(IsDraggingProperty, value); }
    }

    public CalendarItemControl()
    {
        _contextMenuItemService = WinoApplication.Current.Services.GetRequiredService<IContextMenuItemService>();
#if DEBUG
        _notificationBuilder = WinoApplication.Current.Services.GetRequiredService<INotificationBuilder>();
#endif
        InitializeComponent();
    }

    private static void OnCalendarItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CalendarItemControl control)
        {
            if (e.OldValue is CalendarItemViewModel previous) previous.PropertyChanged -= control.OnEventPropertyChanged;
            if (control.IsLoaded && e.NewValue is CalendarItemViewModel current) current.PropertyChanged += control.OnEventPropertyChanged;
            control.UpdateVisualStates();
            control.ApplyTileAppearance();
            FrameworkElementAutomationPeer.FromElement(control)?.InvalidatePeer();
        }
    }

    private void OnControlLoaded(object sender, RoutedEventArgs args)
    {
        if (CalendarItem is null) return;
        CalendarItem.PropertyChanged -= OnEventPropertyChanged;
        CalendarItem.PropertyChanged += OnEventPropertyChanged;
        ApplyTileAppearance();
    }

    private void OnControlUnloaded(object sender, RoutedEventArgs args)
    {
        if (CalendarItem is not null) CalendarItem.PropertyChanged -= OnEventPropertyChanged;
    }

    private void OnEventPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(CalendarItemViewModel.DisplayColorHex)
            or nameof(CalendarItemViewModel.ShowAs)
            or nameof(CalendarItemViewModel.IsCancelled)
            or nameof(CalendarItemViewModel.NeedsResponse)
            or nameof(CalendarItemViewModel.IsPast))
        {
            ApplyTileAppearance();
        }

        FrameworkElementAutomationPeer.FromElement(this)?.InvalidatePeer();
    }

    private void OnControlActualThemeChanged(FrameworkElement sender, object args) => ApplyTileAppearance();

    private void MainGridPointerEntered(object sender, PointerRoutedEventArgs e) => VisualStateManager.GoToState(this, "PointerOver", true);

    private void MainGridPointerLeft(object sender, PointerRoutedEventArgs e) => VisualStateManager.GoToState(this, "PointerNormal", true);

    private void BarHostSizeChanged(object sender, SizeChangedEventArgs e) => DashedBar.Y2 = e.NewSize.Height;

    /// <summary>
    /// Applies the calendar-colour brushes and the show-as, response and past states. A contrast theme
    /// replaces every calendar colour with system colours, so calendar identity is only in the name.
    /// </summary>
    private void ApplyTileAppearance()
    {
        var item = CalendarItem;
        if (item is null) return;

        var isFree = item.ShowAs == CalendarItemShowAs.Free;
        var isTentative = item.ShowAs == CalendarItemShowAs.Tentative;
        var hasNoWash = isFree || item.IsCancelled;
        var isContrastTheme = ContrastThemeHelper.IsActive;

        if (isContrastTheme)
        {
            var windowText = new SolidColorBrush(ContrastThemeHelper.GetSystemColor(UIElementType.WindowText));

            TileAccent = windowText;
            TileTextBrush = windowText;
            TileOutline = windowText;
            TileHover = null;
            TileBackground = hasNoWash ? null : new SolidColorBrush(ContrastThemeHelper.GetSystemColor(UIElementType.Window));
        }
        else
        {
            var colors = CalendarTileColors.Get(item.DisplayColorHex, ActualTheme == ElementTheme.Dark);
            var accent = new SolidColorBrush(colors.Accent);
            var text = new SolidColorBrush(colors.Text);

            TileAccent = accent;
            TileHover = accent;
            TileTextBrush = text;
            TileOutline = item.NeedsResponse ? text
                : item.IsCancelled ? new SolidColorBrush(colors.NeutralOutline)
                : isFree ? new SolidColorBrush(colors.FreeOutline)
                : isTentative ? new SolidColorBrush(colors.TentativeOutline)
                : null;
            TileBackground = hasNoWash ? null
                : item.NeedsResponse || item.IsPast ? new SolidColorBrush(colors.PastWash)
                : new SolidColorBrush(colors.Wash);
        }

        var outlineState = item.NeedsResponse ? "DashedOutline"
            : isContrastTheme || hasNoWash || isTentative ? "SolidOutline"
            : "NoOutline";
        var barState = isFree ? "HollowBarState" : isTentative ? "DashedBarState" : "SolidBarState";
        var emphasisState = item.IsCancelled ? "CancelledEmphasis" : item.IsPast ? "PastEmphasis" : "NormalEmphasis";

        VisualStateManager.GoToState(this, outlineState, false);
        VisualStateManager.GoToState(this, barState, false);
        VisualStateManager.GoToState(this, emphasisState, false);
    }

    private void UpdateVisualStates()
    {
        if (CalendarItem == null) return;

        if (CalendarItem.IsAllDayEvent)
        {
            VisualStateManager.GoToState(this, IsCustomEventArea ? "CustomAreaMultiDayEvent" : "AllDayEvent", true);
        }
        else if (CalendarItem.IsMultiDayEvent)
        {
            VisualStateManager.GoToState(this, IsCustomEventArea ? "CustomAreaMultiDayEvent" : "AllDayEvent", true);
        }
        else if (IsCustomEventArea)
        {
            VisualStateManager.GoToState(this, "MonthEvent", true);
        }
        else
        {
            VisualStateManager.GoToState(this, "RegularEvent", true);
        }

        UpdateSizeStates(ActualWidth, ActualHeight);
    }

    private void ControlDragStarting(UIElement sender, DragStartingEventArgs args)
    {
        if (IsDragDisabled || CalendarItem?.CanDragDrop != true)
        {
            args.Cancel = true;
            IsDragging = false;
            return;
        }

        args.AllowedOperations = DataPackageOperation.Move;

        var dragPackage = new CalendarDragPackage(CalendarItem);

        args.Data.Properties.Add(nameof(CalendarDragPackage), dragPackage);
        args.Data.SetText(CalendarItem.DisplayTitle);
        args.Data.Properties.Title = CalendarItem.DisplayTitle;
        args.DragUI.SetContentFromDataPackage();
        IsDragging = true;
    }

    private void ControlSizeChanged(object sender, SizeChangedEventArgs e) => UpdateSizeStates(e.NewSize.Width, e.NewSize.Height);

    /// <summary>Presenters are recycled without a size change, so this also runs when the item changes.</summary>
    private void UpdateSizeStates(double width, double height)
    {
        if (width <= 0d || height <= 0d)
        {
            return;
        }

        var isSingleLineOnly = IsCustomEventArea || ProtectTitle || CalendarItem is null || CalendarItem.IsAllDayEvent || CalendarItem.IsMultiDayEvent;
        var heightState = height switch
        {
            < CompactTierMinHeight => "HiddenTextHeight",
            < SingleLineTierMinHeight => "CompactHeight",
            _ when isSingleLineOnly => "SingleLineHeight",
            _ => "FlowingHeight"
        };

        VisualStateManager.GoToState(this, heightState, false);
        VisualStateManager.GoToState(this, width < AttributeIconsMinWidth ? "NarrowWidth" : "RegularWidth", false);
    }

    partial void OnProtectTitleChanged(bool newValue) => UpdateSizeStates(ActualWidth, ActualHeight);

    public static bool CanDragItem(bool canDragDrop, bool isDragDisabled) => canDragDrop && !isDragDisabled;

    private void ControlDropped(UIElement sender, DropCompletedEventArgs args) => IsDragging = false;

    private async void ControlTapped(object sender, TappedRoutedEventArgs e)
    {
        if (CalendarItem == null) return;

        isSingleTap = true;

        await Task.Delay(100);

        if (isSingleTap && CalendarItem != null)
        {
            WeakReferenceMessenger.Default.Send(new CalendarItemTappedMessage(CalendarItem));
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new CalendarItemControlAutomationPeer(this);

    internal bool IsAccessibleEvent => CalendarItem is not null;

    internal void OpenAccessibleDetails()
    {
        if (!IsAccessibleEvent || CalendarItem.IsBusy) return;
        isSingleTap = false;
        WeakReferenceMessenger.Default.Send(new CalendarItemDoubleTappedMessage(CalendarItem));
    }

    private void ControlDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (CalendarItem == null) return;

        isSingleTap = false;

        WeakReferenceMessenger.Default.Send(new CalendarItemDoubleTappedMessage(CalendarItem));
    }

    private void ControlKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, this) || CalendarItem is null)
            return;

        if (e.Key is VirtualKey.Enter or VirtualKey.Space)
        {
            OpenAccessibleDetails();
            e.Handled = true;
        }
    }

    // The context menu sits on MainGrid, which a keyboard request on the focused control never reaches.
    private void ControlContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (args.Handled || CalendarItem is null || CalendarItem.IsBusy || MainGrid.ContextFlyout is not FlyoutBase flyout)
            return;

        WeakReferenceMessenger.Default.Send(new CalendarItemRightTappedMessage(CalendarItem));
        flyout.ShowAt(MainGrid);
        args.Handled = true;
    }

    private void ControlRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (CalendarItem == null)
            return;

        if (CalendarItem.IsBusy)
        {
            e.Handled = true;
            return;
        }

        WeakReferenceMessenger.Default.Send(new CalendarItemRightTappedMessage(CalendarItem));
    }

    private void CalendarItemCommandBarFlyout_Opening(object sender, object e)
    {
        if (sender is not CalendarItemCommandBarFlyout flyout)
        {
            return;
        }

        flyout.Item = CalendarItem;

        if (CalendarItem?.CalendarItem == null)
        {
            flyout.ClearMenuItems();
            return;
        }

        flyout.SetMenuItems(_contextMenuItemService.GetCalendarItemContextMenuItems(CalendarItem.CalendarItem));
#if DEBUG
        flyout.AddTestNotificationCommand(
            () => _notificationBuilder.CreateTestCalendarReminderNotificationAsync(CalendarItem.CalendarItem));
        flyout.AddAssistantCommand(CalendarItem.CalendarItem);
#endif
    }

    private void CalendarItemCommandBarFlyout_Closed(object sender, object e)
    {
        if (sender is not CalendarItemCommandBarFlyout flyout)
        {
            return;
        }

        flyout.ClearMenuItems();
        flyout.Item = null;
    }
}

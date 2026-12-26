using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation.Collections;
using WinRT;

namespace Wino.Mail.WinUI.Helpers;

/// <summary>
/// "Stay in place after delete" for plain list views: when the row that had keyboard focus is removed, focus moves to
/// the row that took its place instead of falling to the first control of the window.
/// </summary>
internal sealed class AccessibilityListFocusKeeper
{
    // Removing the focused container moves focus out of the list before the collection change is reported.
    private const long RecentFocusLossMilliseconds = 250;

    private readonly ListViewBase _list;
    private readonly Func<bool> _isEnabled;
    private long _lostFocusAt = long.MinValue;
    private bool _isFocusPending;
    private int _lastFocusedIndex = -1;

    public AccessibilityListFocusKeeper(ListViewBase list, Func<bool> isEnabled)
    {
        _list = list;
        _isEnabled = isEnabled;
        _list.LostFocus += ListLostFocus;
        _list.GotFocus += ListGotFocus;
        _list.Items.VectorChanged += ItemsVectorChanged;
    }

    public void Detach()
    {
        _list.LostFocus -= ListLostFocus;
        _list.GotFocus -= ListGotFocus;
        _list.Items.VectorChanged -= ItemsVectorChanged;
    }

    private void ListLostFocus(object sender, RoutedEventArgs e) => _lostFocusAt = Environment.TickCount64;

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private void ListGotFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindContainer(source) is { } container)
        {
            var index = _list.IndexFromContainer(container);
            if (index >= 0)
                _lastFocusedIndex = index;
        }
    }

    private void ItemsVectorChanged(IObservableVector<object> sender, IVectorChangedEventArgs args)
    {
        // A grouped list regroups on a removal: it resets first and then drops its last row, so the index of the row
        // that had focus is the one that says where the user was.
        if (args.CollectionChange is not (CollectionChange.ItemRemoved or CollectionChange.Reset) || !_isEnabled() || _list.XamlRoot is null)
            return;

        var focused = KeyboardFocusRecovery.GetFocusedElement(_list.XamlRoot);
        var hadFocus = KeyboardFocusRecovery.IsWithin(focused, _list) ||
                       Environment.TickCount64 - _lostFocusAt <= RecentFocusLossMilliseconds;
        if (!hadFocus)
            return;

        // A refresh can remove more rows right after the one the user removed; the first removal is the one in place.
        if (_isFocusPending)
            return;

        var index = _lastFocusedIndex >= 0 ? _lastFocusedIndex : (int)args.Index;
        _isFocusPending = true;
        if (!_list.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                _isFocusPending = false;
                FocusIndex(index);
            }))
        {
            _isFocusPending = false;
        }
    }

    [DynamicWindowsRuntimeCast(typeof(Microsoft.UI.Xaml.Controls.Primitives.SelectorItem))]
    private DependencyObject? FindContainer(DependencyObject element)
    {
        for (var current = element; current is not null && !ReferenceEquals(current, _list); current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
        {
            if (current is Microsoft.UI.Xaml.Controls.Primitives.SelectorItem)
                return current;
        }

        return null;
    }

    [DynamicWindowsRuntimeCast(typeof(Control))]
    private void FocusIndex(int index)
    {
        var count = _list.Items.Count;
        if (count == 0)
            return;

        var item = _list.Items[Math.Min(index, count - 1)];
        if (_list.ContainerFromItem(item) is null)
        {
            _list.ScrollIntoView(item);
            _list.UpdateLayout();
        }

        // Focusing from code does not select, but in these lists the selection follows the keyboard: without it the
        // next Delete would find nothing to act on.
        var selectionFollowsKeyboard = _list.SelectionMode == ListViewSelectionMode.Extended ||
                                       _list.SelectionMode == ListViewSelectionMode.Single && _list.SingleSelectionFollowsFocus;
        if (selectionFollowsKeyboard && _list.SelectedItems.Count == 0)
            _list.SelectedItem = item;

        if (_list.ContainerFromItem(item) is Control container)
            container.Focus(FocusState.Keyboard);
    }
}

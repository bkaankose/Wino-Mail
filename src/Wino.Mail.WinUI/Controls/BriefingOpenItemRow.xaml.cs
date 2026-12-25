using System;
using System.Collections.Generic;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// One line of the open items briefing. A control rather than a template, because its menu gets one Copy item for each
/// value of the line when it opens, and the card and its Done button keep their own pointer states.
/// </summary>
public sealed partial class BriefingOpenItemRow : UserControl
{
    private readonly List<MenuFlyoutItem> _valueMenuItems = [];
    private BriefingOpenItemViewModel? _closingItem;

    public BriefingOpenItemRow()
    {
        InitializeComponent();
    }

    [GeneratedDependencyProperty]
    public partial BriefingOpenItemViewModel? Item { get; set; }

    public event EventHandler<BriefingOpenItemViewModel>? DoneRequested;

    public event EventHandler<BriefingOpenItemViewModel>? ActionRequested;

    public event EventHandler<BriefingOpenItemViewModel>? OpenMailRequested;

    public event EventHandler<BriefingOpenItemValueViewModel>? CopyValueRequested;

    // A recycled container must not keep the filled check of the line it showed before.
    partial void OnItemChanged(BriefingOpenItemViewModel? newValue)
    {
        _closingItem = null;
        DoneStoryboard.Stop();
        VisualStateManager.GoToState(this, nameof(CardNormal), false);
        VisualStateManager.GoToState(this, nameof(DoneButtonNormal), false);
    }

    private void RowMenu_Opening(object sender, object e)
    {
        var items = RowMenu.Items;
        foreach (var valueMenuItem in _valueMenuItems)
            items.Remove(valueMenuItem);
        _valueMenuItems.Clear();

        if (Item is not { } item)
            return;

        var insertAt = items.IndexOf(DoneMenuItem) + 1;
        foreach (var value in item.Values)
        {
            var menuItem = new MenuFlyoutItem { Text = value.MenuText };
            menuItem.Click += (_, _) => CopyValueRequested?.Invoke(this, value);
            items.Insert(insertAt++, menuItem);
            _valueMenuItems.Add(menuItem);
        }
    }

    private void TitleText_IsTextTrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args)
        => ToolTipService.SetToolTip(sender, sender.IsTextTrimmed ? sender.Text : null);

    private void Card_PointerEntered(object sender, PointerRoutedEventArgs e)
        => VisualStateManager.GoToState(this, nameof(CardPointerOver), true);

    private void Card_PointerExited(object sender, PointerRoutedEventArgs e)
        => VisualStateManager.GoToState(this, nameof(CardNormal), true);

    private void Card_PointerPressed(object sender, PointerRoutedEventArgs e)
        => VisualStateManager.GoToState(this, nameof(CardPressed), true);

    private void DoneButton_PointerEntered(object sender, PointerRoutedEventArgs e)
        => VisualStateManager.GoToState(this, nameof(DoneButtonPointerOver), true);

    private void DoneButton_PointerExited(object sender, PointerRoutedEventArgs e)
        => VisualStateManager.GoToState(this, nameof(DoneButtonNormal), true);

    private void DoneClicked(object sender, RoutedEventArgs e)
    {
        if (Item is not { } item || _closingItem is not null)
            return;

        if (item.IsDone)
        {
            DoneRequested?.Invoke(this, item);
            return;
        }

        _closingItem = item;
        DoneStoryboard.Begin();
    }

    private void DoneStoryboard_Completed(object sender, object e)
    {
        var item = _closingItem;
        _closingItem = null;
        if (item is not null && ReferenceEquals(item, Item))
            DoneRequested?.Invoke(this, item);
    }

    private void DoneMenuClicked(object sender, RoutedEventArgs e)
    {
        if (Item is { } item)
            DoneRequested?.Invoke(this, item);
    }

    private void ActionClicked(object sender, RoutedEventArgs e)
    {
        if (Item is { } item)
            ActionRequested?.Invoke(this, item);
    }

    private void OpenMailClicked(object sender, RoutedEventArgs e)
    {
        if (Item is { } item)
            OpenMailRequested?.Invoke(this, item);
    }
}

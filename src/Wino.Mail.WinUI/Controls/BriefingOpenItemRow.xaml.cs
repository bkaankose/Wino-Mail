using System;
using System.Collections.Generic;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// One line of the open items briefing. A control rather than a template, because its menu gets one Copy item for each
/// value of the line when it opens.
/// </summary>
public sealed partial class BriefingOpenItemRow : UserControl
{
    private readonly List<MenuFlyoutItem> _valueMenuItems = [];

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

    private void RowMenu_Opening(object sender, object e)
    {
        var items = RowMenu.Items;
        foreach (var valueMenuItem in _valueMenuItems)
            items.Remove(valueMenuItem);
        _valueMenuItems.Clear();

        if (Item is not { } item)
            return;

        var insertAt = items.IndexOf(OpenMailMenuItem);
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

    private void DoneClicked(object sender, RoutedEventArgs e)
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

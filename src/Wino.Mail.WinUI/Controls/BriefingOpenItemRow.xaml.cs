using System;
using System.ComponentModel;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// One line of the open items briefing. The date and the two action icons share the right cell: pointer-over or focus
/// inside the row swaps them, so the row needs visual states and is a control rather than a template.
/// </summary>
public sealed partial class BriefingOpenItemRow : UserControl
{
    private bool _isLoaded;
    private bool _isPointerOver;
    private bool _hasFocusWithin;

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

    public event EventHandler<BriefingOpenItemMailViewModel>? NoteRequested;

    partial void OnItemPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is BriefingOpenItemViewModel oldItem)
            oldItem.PropertyChanged -= ItemPropertyChanged;

        // Only a loaded row listens: the item outlives recycled rows, and its event would keep them alive.
        if (_isLoaded && e.NewValue is BriefingOpenItemViewModel newItem)
            newItem.PropertyChanged += ItemPropertyChanged;

        _isPointerOver = false;
        _hasFocusWithin = false;
        UpdateState();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        if (Item is { } item)
        {
            item.PropertyChanged -= ItemPropertyChanged;
            item.PropertyChanged += ItemPropertyChanged;
        }

        UpdateState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        if (Item is { } item)
            item.PropertyChanged -= ItemPropertyChanged;
    }

    private void ItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BriefingOpenItemViewModel.IsExpanded))
            UpdateState();
    }

    private void UpdateState()
    {
        var show = (_isPointerOver || _hasFocusWithin) && Item is { IsExpanded: false };
        VisualStateManager.GoToState(this, show ? "Actions" : "Rest", false);
    }

    private void Root_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = true;
        UpdateState();
    }

    private void Root_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = false;
        UpdateState();
    }

    private void Root_GotFocus(object sender, RoutedEventArgs e)
    {
        _hasFocusWithin = true;
        UpdateState();
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private void Root_LostFocus(object sender, RoutedEventArgs e)
    {
        _hasFocusWithin = XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is DependencyObject focused && IsInside(focused);
        UpdateState();
    }

    private bool IsInside(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, Root))
                return true;
        }

        return false;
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

    private void CopyValueClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemValueViewModel value })
            CopyValueRequested?.Invoke(this, value);
    }

    private void NoteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemMailViewModel mail })
            NoteRequested?.Invoke(this, mail);
    }
}

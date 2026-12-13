using System;
using System.ComponentModel;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.CommandPalette;
using WinRT;

namespace Wino.Mail.WinUI.Views.CommandPalette;

/// <summary>
/// The palette inside its popup window: the text box keeps the focus and forwards navigation keys to the view model;
/// the list only mirrors the view model's selection.
/// </summary>
public sealed partial class CommandPaletteView : UserControl
{
    private readonly ICommandPaletteService _paletteService;

    internal CommandPaletteView(CommandPaletteViewModel viewModel, ICommandPaletteService paletteService)
    {
        ViewModel = viewModel;
        _paletteService = paletteService;
        InitializeComponent();

        ViewModel.PropertyChanged += ViewModelPropertyChanged;
        ViewModel.ChoiceEditRequested += ViewModelChoiceEditRequested;
        ViewModel.FocusSearchRequested += ViewModelFocusSearchRequested;
    }

    public CommandPaletteViewModel ViewModel { get; }

    /// <summary>The palette's own shortcut was pressed while it had the focus.</summary>
    internal event EventHandler? CloseRequested;

    internal void SetMaximumListHeight(double height) => ResultsList.MaxHeight = height;

    internal void FocusSearch()
    {
        SearchBox.Focus(FocusState.Programmatic);
        SearchBox.SelectionStart = SearchBox.Text.Length;
    }

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CommandPaletteViewModel.Selected))
            SyncSelection();
    }

    private void SyncSelection()
    {
        var selected = ViewModel.Selected;
        if (selected is null || !ViewModel.Rows.Contains(selected))
        {
            ResultsList.SelectedItem = null;
            return;
        }

        if (!ReferenceEquals(ResultsList.SelectedItem, selected))
            ResultsList.SelectedItem = selected;

        // Keep the group title above the first item of a group in view as well.
        var index = ViewModel.Rows.IndexOf(selected);
        var first = index;
        while (first > 0 && !ViewModel.Rows[first - 1].IsItem)
            first--;

        if (first < index)
            ResultsList.ScrollIntoView(ViewModel.Rows[first]);

        ResultsList.ScrollIntoView(selected);
    }

    private void Palette_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.KeyStatus.WasKeyDown || IsModifierKey(e.Key))
            return;

        if (_paletteService.IsPaletteGesture(e.Key.ToString(), GetModifiers()))
        {
            e.Handled = true;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (TryMapKey(e.Key, out var key) && ViewModel.HandleKey(key))
            e.Handled = true;
    }

    [DynamicWindowsRuntimeCast(typeof(ComboBox))]
    private void ChoiceBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (sender is ComboBox { IsDropDownOpen: true })
            return;

        if (e.Key is VirtualKey.Enter or VirtualKey.Escape &&
            ViewModel.HandleKey(e.Key == VirtualKey.Enter ? CommandPaletteKey.Enter : CommandPaletteKey.Escape))
        {
            e.Handled = true;
        }
    }

    [DynamicWindowsRuntimeCast(typeof(ComboBox))]
    private void ChoiceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { DataContext: CommandPaletteRowViewModel row, SelectedItem: CommandPaletteOption option } ||
            !row.IsEditingChoice ||
            option.Value == row.SelectedOptionValue)
        {
            return;
        }

        _ = ViewModel.ApplyChoiceAsync(row, option.Value);
    }

    private void ResultsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not CommandPaletteRowViewModel row)
            return;

        _ = ViewModel.ActivateAsync(row);
        if (!ViewModel.IsEditingChoice)
            FocusSearch();
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CommandPaletteRowViewModel row })
            _ = ViewModel.TogglePinAsync(row);
    }

    private void ItemRow_PointerEntered(object sender, PointerRoutedEventArgs e) => SetPinButtonOpacity(sender, isPointerOver: true);

    private void ItemRow_PointerExited(object sender, PointerRoutedEventArgs e) => SetPinButtonOpacity(sender, isPointerOver: false);

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    [DynamicWindowsRuntimeCast(typeof(Button))]
    private static void SetPinButtonOpacity(object sender, bool isPointerOver)
    {
        if (sender is not FrameworkElement { DataContext: CommandPaletteRowViewModel row } element ||
            element.FindName("PinButton") is not Button pinButton)
        {
            return;
        }

        pinButton.Opacity = isPointerOver ? 1 : CommandPaletteViewHelpers.PinButtonOpacity(row.IsSelected, row.IsPinned);
    }

    private void ViewModelChoiceEditRequested(object? sender, CommandPaletteRowViewModel row)
    {
        ResultsList.ScrollIntoView(row);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => FocusChoice(row));
    }

    [DynamicWindowsRuntimeCast(typeof(ListViewItem))]
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    [DynamicWindowsRuntimeCast(typeof(ComboBox))]
    private void FocusChoice(CommandPaletteRowViewModel row)
    {
        if (!row.IsEditingChoice ||
            ResultsList.ContainerFromItem(row) is not ListViewItem { ContentTemplateRoot: FrameworkElement root } ||
            root.FindName("ChoiceBox") is not ComboBox choiceBox)
        {
            return;
        }

        choiceBox.Focus(FocusState.Programmatic);
    }

    private void ViewModelFocusSearchRequested(object? sender, EventArgs e) => FocusSearch();

    private static bool TryMapKey(VirtualKey virtualKey, out CommandPaletteKey key)
    {
        var modifiers = GetModifiers();
        var hasControl = modifiers.HasFlag(ModifierKeys.Control);
        var hasAlt = modifiers.HasFlag(ModifierKeys.Alt);
        var hasShift = modifiers.HasFlag(ModifierKeys.Shift);
        var plain = !hasControl && !hasAlt;

        key = default;
        switch (virtualKey)
        {
            case VirtualKey.Up when hasAlt && !hasControl:
                key = CommandPaletteKey.MovePinUp;
                return true;
            case VirtualKey.Down when hasAlt && !hasControl:
                key = CommandPaletteKey.MovePinDown;
                return true;
            case VirtualKey.Up when plain:
                key = CommandPaletteKey.Up;
                return true;
            case VirtualKey.Down when plain:
                key = CommandPaletteKey.Down;
                return true;
            case VirtualKey.PageUp when plain:
                key = CommandPaletteKey.PageUp;
                return true;
            case VirtualKey.PageDown when plain:
                key = CommandPaletteKey.PageDown;
                return true;
            case VirtualKey.Enter when plain:
                key = CommandPaletteKey.Enter;
                return true;
            case VirtualKey.Escape when plain:
                key = CommandPaletteKey.Escape;
                return true;
            case VirtualKey.Tab when plain && !hasShift:
                key = CommandPaletteKey.Tab;
                return true;
            case VirtualKey.P when hasControl && !hasAlt && !hasShift:
                key = CommandPaletteKey.TogglePin;
                return true;
            default:
                return false;
        }
    }

    private static ModifierKeys GetModifiers()
    {
        var modifiers = ModifierKeys.None;
        if (IsDown(VirtualKey.Control)) modifiers |= ModifierKeys.Control;
        if (IsDown(VirtualKey.Menu)) modifiers |= ModifierKeys.Alt;
        if (IsDown(VirtualKey.Shift)) modifiers |= ModifierKeys.Shift;
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) modifiers |= ModifierKeys.Windows;
        return modifiers;
    }

    private static bool IsDown(VirtualKey key)
        => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private static bool IsModifierKey(VirtualKey key)
        => key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
            or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
            or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
            or VirtualKey.LeftWindows or VirtualKey.RightWindows;
}

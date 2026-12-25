using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// The open items briefing, the daily briefing pane of <see cref="ShellSidePaneHost"/>.
/// </summary>
public sealed partial class BriefingOpenItemsPanel : UserControl, IShellSidePane
{
    private bool _isSyncingCategories;

    public BriefingOpenItemsPanel()
    {
        InitializeComponent();

        SectionsSource.Source = ViewModel.Sections;

        // Native AOT needs the grouped view handed to the list in code; the generated x:Bind path to
        // CollectionViewSource.View does not root the grouped ABI.
        LinesList.ItemsSource = SectionsSource.View;

        // SelectorBarItem handles the press itself, so the bar listens for handled presses too.
        CategoryBar.AddHandler(PointerPressedEvent, new PointerEventHandler(CategoryBar_PointerPressed), true);
        CategoryBar.AddHandler(PointerReleasedEvent, new PointerEventHandler(CategoryBar_PointerReleased), true);
        CategoryBar.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(CategoryBar_PointerReleased), true);
        CategoryBar.AddHandler(PointerCanceledEvent, new PointerEventHandler(CategoryBar_PointerReleased), true);
    }

    public BriefingOpenItemsPanelViewModel ViewModel { get; } =
        WinoApplication.Current.Services.GetRequiredService<BriefingOpenItemsPanelViewModel>();

    private CollectionViewSource SectionsSource
    {
        [WinRT.DynamicWindowsRuntimeCast(typeof(CollectionViewSource))]
        get => (CollectionViewSource)Resources["SectionsSource"];
    }

    public event EventHandler? CloseRequested;

    public async Task OnPaneOpenedAsync()
    {
        await ViewModel.InitializeAsync();
        ShowSelectedGroup();
    }

    public void OnPaneClosed() => ViewModel.OnClosed();

    [WinRT.DynamicWindowsRuntimeCast(typeof(Control))]
    public void FocusFirst()
    {
        if (FocusManager.FindFirstFocusableElement(this) is Control first)
            first.Focus(FocusState.Programmatic);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
        => ViewModel.CloseRequested += ViewModelCloseRequested;

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.CloseRequested -= ViewModelCloseRequested;
        ViewModel.Dispose();
    }

    private void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void ViewModelCloseRequested(object? sender, EventArgs e) => RequestClose();

    private void CloseClicked(object sender, RoutedEventArgs e) => RequestClose();

    private void UndoBar_PointerEntered(object sender, PointerRoutedEventArgs e) => ViewModel.HoldUndo(true);

    private void UndoBar_PointerExited(object sender, PointerRoutedEventArgs e) => ViewModel.HoldUndo(false);

    private SelectorBarItem? _hoveredCategory;
    private SelectorBarItem? _pressedCategory;

    [WinRT.DynamicWindowsRuntimeCast(typeof(SelectorBarItem))]
    private void CategoryItem_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not SelectorBarItem item)
            return;

        _hoveredCategory = item;
        UpdateCategoryPointerState(item);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(SelectorBarItem))]
    private void CategoryItem_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not SelectorBarItem item)
            return;

        if (_hoveredCategory == item)
            _hoveredCategory = null;
        UpdateCategoryPointerState(item);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private void CategoryBar_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var previous = _pressedCategory;
        _pressedCategory = CategoryOf(e.OriginalSource as DependencyObject);
        if (previous is not null && previous != _pressedCategory)
            UpdateCategoryPointerState(previous);
        if (_pressedCategory is not null)
            UpdateCategoryPointerState(_pressedCategory);
    }

    private void CategoryBar_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedCategory is not { } pressed)
            return;

        _pressedCategory = null;
        UpdateCategoryPointerState(pressed);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(SelectorBarItem))]
    private SelectorBarItem? CategoryOf(DependencyObject? source)
    {
        for (var current = source; current is not null && current != CategoryBar; current = VisualTreeHelper.GetParent(current))
        {
            if (current is SelectorBarItem item)
                return item;
        }

        return null;
    }

    private void UpdateCategoryPointerState(SelectorBarItem item)
    {
        var prefix = item == WaitingItem ? "Waiting"
            : item == GoodToKnowItem ? "GoodToKnow"
            : item == DoneItem ? "Done"
            : "ToDo";
        var state = _pressedCategory == item && _hoveredCategory == item ? "Pressed"
            : _hoveredCategory == item ? "PointerOver"
            : "Normal";
        VisualStateManager.GoToState(this, prefix + state, true);
    }

    private void ShowSelectedGroup()
    {
        _isSyncingCategories = true;
        try
        {
            CategoryBar.SelectedItem = ViewModel.SelectedGroup switch
            {
                BriefingLineGroup.Waiting => WaitingItem,
                BriefingLineGroup.GoodToKnow => GoodToKnowItem,
                BriefingLineGroup.Done => DoneItem,
                _ => ToDoItem,
            };
        }
        finally
        {
            _isSyncingCategories = false;
        }
    }

    private void CategoryBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_isSyncingCategories || sender.SelectedItem is not { } selected)
            return;

        var group = selected == WaitingItem ? BriefingLineGroup.Waiting
            : selected == GoodToKnowItem ? BriefingLineGroup.GoodToKnow
            : selected == DoneItem ? BriefingLineGroup.Done
            : BriefingLineGroup.ToDo;

        ViewModel.SelectedGroup = group;
        ShowSelectedGroup();
        if (LinesList.Items.Count > 0)
            LinesList.ScrollIntoView(LinesList.Items[0]);
    }

    private void SectionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemSectionViewModel section })
            ViewModel.ToggleSectionCommand.Execute(section);
    }

    private void MarkSectionDoneClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemSectionViewModel section })
            ViewModel.MarkSectionDoneCommand.Execute(section);
    }

    private void LinesList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BriefingOpenItemViewModel item)
            ViewModel.OpenMailCommand.Execute(item);
    }

    private void LinesList_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            return;

        if (e.Key is not (VirtualKey.Enter or VirtualKey.D) || FocusedItem() is not { } item)
            return;

        if (e.Key == VirtualKey.Enter)
            ViewModel.OpenMailCommand.Execute(item);
        else
            ViewModel.ToggleDoneCommand.Execute(item);

        e.Handled = true;
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    [WinRT.DynamicWindowsRuntimeCast(typeof(ListViewItem))]
    private BriefingOpenItemViewModel? FocusedItem()
    {
        if (XamlRoot is null || FocusManager.GetFocusedElement(XamlRoot) is not DependencyObject focused)
            return null;

        for (DependencyObject? current = focused; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is ListViewItem container)
                return LinesList.ItemFromContainer(container) as BriefingOpenItemViewModel;
        }

        return null;
    }

    private void Row_DoneRequested(object? sender, BriefingOpenItemViewModel item) => ViewModel.ToggleDoneCommand.Execute(item);

    private void Row_ActionRequested(object? sender, BriefingOpenItemViewModel item) => ViewModel.ExecuteActionCommand.Execute(item);

    private void Row_OpenMailRequested(object? sender, BriefingOpenItemViewModel item) => ViewModel.OpenMailCommand.Execute(item);

    private void Row_CopyValueRequested(object? sender, BriefingOpenItemValueViewModel value) => ViewModel.CopyValueCommand.Execute(value);
}

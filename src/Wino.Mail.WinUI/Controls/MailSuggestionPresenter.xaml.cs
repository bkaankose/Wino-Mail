using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Wino.Mail.Controls.Primitives;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.Suggestions;
using WinRT;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// The suggestion strip of a message or a draft: one row of chips above the body. The reader and the composer host
/// it; the actions are the page's, raised through <see cref="ActionInvoked"/>.
/// </summary>
public sealed partial class MailSuggestionPresenter : UserControl
{
    private const double FactRowHeight = 30;

    private ObservableCollection<MailSuggestionViewModel>? _observed;
    private MailSuggestionViewModel[] _watched = [];
    private readonly System.Collections.Generic.List<Control> _rowControls = [];
    private MenuFlyout? _openFlyout;

    [GeneratedDependencyProperty]
    public partial ObservableCollection<MailSuggestionViewModel>? ItemsSource { get; set; }

    /// <summary>Shown inside the reader's card: no card of its own and one row per fact, with no dismiss.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsEmbedded { get; set; }

    public event EventHandler<MailSuggestionAction>? ActionInvoked;
    public event EventHandler<MailSuggestionViewModel>? DismissRequested;
    public event EventHandler? DismissAllRequested;

    public MailSuggestionPresenter()
    {
        InitializeComponent();
        Unloaded += (_, _) =>
        {
            Observe(null);
            Watch([]);
        };
        Loaded += (_, _) =>
        {
            Observe(ItemsSource);
            UpdateVisibility();
            RebuildRows();
        };
    }

    partial void OnItemsSourceChanged(ObservableCollection<MailSuggestionViewModel>? newValue)
    {
        Observe(newValue);
        UpdateVisibility();
        RebuildRows();
    }

    partial void OnIsEmbeddedChanged(bool newValue)
    {
        StripRoot.Visibility = newValue ? Visibility.Collapsed : Visibility.Visible;
        EmbeddedRoot.Visibility = newValue ? Visibility.Visible : Visibility.Collapsed;
        RebuildRows();
    }

    private void Observe(ObservableCollection<MailSuggestionViewModel>? items)
    {
        if (ReferenceEquals(_observed, items))
            return;

        if (_observed is not null)
            _observed.CollectionChanged -= Items_CollectionChanged;

        _observed = items;

        if (_observed is not null)
            _observed.CollectionChanged += Items_CollectionChanged;
    }

    private void Items_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_observed is { Count: 0 })
            _openFlyout?.Hide();

        UpdateVisibility();
        RebuildRows();
    }

    private void UpdateVisibility()
        => Visibility = ItemsSource is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    private void DismissAll_Click(object sender, RoutedEventArgs e) => DismissAllRequested?.Invoke(this, EventArgs.Empty);

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button chip || chip.Tag is not MailSuggestionViewModel suggestion)
            return;

        if (suggestion.ChipKind == MailSuggestionChipKind.Menu)
            ShowMenu(chip, suggestion, withActions: true);
        else
            ActionInvoked?.Invoke(this, suggestion.Actions[0]);
    }

    /// <summary>A chip that acts on a click has no menu to hold Dismiss, so a right-click or Shift+F10 offers it.</summary>
    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void Chip_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not Button chip || chip.Tag is not MailSuggestionViewModel suggestion)
            return;

        args.Handled = true;
        ShowMenu(chip, suggestion, withActions: suggestion.ChipKind == MailSuggestionChipKind.Menu);
    }

    private void ShowMenu(Button chip, MailSuggestionViewModel suggestion, bool withActions)
    {
        _openFlyout?.Hide();

        var flyout = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };

        if (withActions)
        {
            foreach (var action in suggestion.Actions)
            {
                var item = new MenuFlyoutItem
                {
                    Text = action.Label,
                    Icon = CreateIcon(action.IsChosen ? WinoIconGlyph.Checkmark : action.Glyph)
                };

                if (action.IsChosen)
                    ToolTipService.SetToolTip(item, Translator.MailSuggestion_AfterSendTooltip);

                item.Click += (_, _) => ActionInvoked?.Invoke(this, action);
                flyout.Items.Add(item);
            }

            flyout.Items.Add(new MenuFlyoutSeparator());
        }

        var dismiss = new MenuFlyoutItem { Text = Translator.MailSuggestion_Dismiss, Icon = CreateIcon(WinoIconGlyph.Dismiss) };
        dismiss.Click += (_, _) => DismissRequested?.Invoke(this, suggestion);
        flyout.Items.Add(dismiss);

        flyout.Closed += (_, _) =>
        {
            if (ReferenceEquals(_openFlyout, flyout))
                _openFlyout = null;
        };

        _openFlyout = flyout;
        flyout.ShowAt(chip);
    }

    private static WinoFontIcon CreateIcon(WinoIconGlyph glyph) => new() { Icon = glyph };

    private void Watch(MailSuggestionViewModel[] items)
    {
        foreach (var item in _watched) item.PropertyChanged -= Suggestion_PropertyChanged;
        _watched = items;
        foreach (var item in _watched) item.PropertyChanged += Suggestion_PropertyChanged;
    }

    private void Suggestion_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MailSuggestionViewModel.IsChecked) or nameof(MailSuggestionViewModel.DoneText))
            DispatcherQueue.TryEnqueue(RebuildRows);
    }

    /// <summary>
    /// Builds the reader card's fact rows: what was found and its actions. The first fact is the card's lead button, so
    /// its row is shown only when it offers other actions too.
    /// </summary>
    private void RebuildRows()
    {
        if (!IsEmbedded || !IsLoaded)
        {
            Watch([]);
            return;
        }

        var items = ItemsSource?.Where(static x => x is not null).ToArray() ?? [];
        Watch(items);

        var focusedKey = FocusedRowKey();
        EmbeddedRoot.Children.Clear();
        _rowControls.Clear();
        EmbeddedRoot.RowDefinitions.Clear();

        for (var index = 0; index < items.Length; index++)
        {
            var isLead = index == 0;
            if (isLead && items[index].Actions.Count < 2)
                continue;

            var row = EmbeddedRoot.RowDefinitions.Count;
            EmbeddedRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            AddFactRow(items[index], row, isLead);
        }

        if (focusedKey is not null)
            RestoreFocus(focusedKey);
    }

    private void AddFactRow(MailSuggestionViewModel suggestion, int row, bool isLead)
    {
        var what = new StackPanel
        {
            ChildrenTransitions = null,
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            MinHeight = FactRowHeight,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Tag = suggestion
        };
        ToolTipService.SetToolTip(what, suggestion.SourceText);
        what.ContextRequested += Fact_ContextRequested;

        var icon = CreateIcon(suggestion.Glyph);
        icon.FontSize = 12;
        icon.Margin = new Thickness(0, 0, 2, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Foreground = ThemeBrush("TextFillColorTertiaryBrush");
        AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        what.Children.Add(icon);
        what.Children.Add(FactText(suggestion.KindLabel, "TextFillColorSecondaryBrush"));
        var value = FactText(suggestion.Title, "TextFillColorPrimaryBrush");
        value.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        value.TextTrimming = TextTrimming.CharacterEllipsis;
        value.MaxWidth = 260;
        what.Children.Add(value);
        if (!string.IsNullOrWhiteSpace(suggestion.Location))
        {
            var location = FactText(suggestion.Location, "TextFillColorTertiaryBrush");
            location.TextTrimming = TextTrimming.CharacterEllipsis;
            location.MaxWidth = 200;
            what.Children.Add(location);
        }
        Place(what, row, 0);

        // The lead's own action is the card's button, whose status shows once it ran; its row keeps the other actions.
        var actions = new WinoWrapPanel { HorizontalSpacing = 2, VerticalSpacing = 0, VerticalAlignment = VerticalAlignment.Center };
        if (suggestion.IsChecked && !isLead)
        {
            actions.Children.Add(FactState(suggestion.DoneText ?? Translator.MailSuggestion_Copied));
        }
        else
        {
            for (var index = isLead ? 1 : 0; index < suggestion.Actions.Count; index++)
                actions.Children.Add(ActionButton(suggestion, suggestion.Actions[index], row, index));
        }
        Place(actions, row, 1);
    }

    private Button ActionButton(MailSuggestionViewModel suggestion, MailSuggestionAction action, int row, int index)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var icon = CreateIcon(action.Glyph);
        icon.FontSize = 14;
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Foreground = ThemeBrush("TextFillColorSecondaryBrush");
        AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = action.Label, VerticalAlignment = VerticalAlignment.Center });

        var button = new Button
        {
            Height = 28,
            Padding = new Thickness(8, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            FontSize = 12,
            Content = content,
            Tag = action,
            Name = $"FactAction{row}_{index}"
        };
        AutomationProperties.SetAutomationId(button, "MailSuggestionChip");
        AutomationProperties.SetName(button, $"{action.Label}, {suggestion.AccessibleName}");
        ToolTipService.SetToolTip(button, suggestion.SourceText);
        button.Click += FactAction_Click;
        _rowControls.Add(button);
        return button;
    }

    private static TextBlock FactText(string text, string brushKey) => new()
    {
        Text = text,
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = ThemeBrush(brushKey)
    };

    private static StackPanel FactState(string text)
    {
        var state = new StackPanel
        {
            ChildrenTransitions = null,
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            MinHeight = 28,
            Padding = new Thickness(8, 0, 8, 0)
        };
        AutomationProperties.SetLiveSetting(state, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetName(state, text);
        var check = new WinoFontIcon { Icon = WinoIconGlyph.Checkmark, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Foreground = ThemeBrush("SystemFillColorSuccessBrush") };
        AutomationProperties.SetAccessibilityView(check, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        state.Children.Add(check);
        state.Children.Add(FactText(text, "TextFillColorSecondaryBrush"));
        return state;
    }

    [DynamicWindowsRuntimeCast(typeof(Brush))]
    private static Brush? ThemeBrush(string key)
        => Application.Current.Resources.TryGetValue(key, out var value) ? value as Brush : null;

    private void Place(FrameworkElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        EmbeddedRoot.Children.Add(element);
    }

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void FactAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MailSuggestionAction action })
            ActionInvoked?.Invoke(this, action);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void Fact_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: MailSuggestionViewModel suggestion } element)
            return;

        args.Handled = true;
        _openFlyout?.Hide();
        var flyout = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        foreach (var action in suggestion.Actions)
        {
            var item = new MenuFlyoutItem { Text = action.Label, Icon = CreateIcon(action.Glyph) };
            item.Click += (_, _) => ActionInvoked?.Invoke(this, action);
            flyout.Items.Add(item);
        }
        flyout.Closed += (_, _) =>
        {
            if (ReferenceEquals(_openFlyout, flyout))
                _openFlyout = null;
        };
        _openFlyout = flyout;
        flyout.ShowAt(element);
    }

    [DynamicWindowsRuntimeCast(typeof(Control))]
    private string? FocusedRowKey()
        => XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is Control focused && _rowControls.Contains(focused) ? focused.Name : null;

    /// <summary>A rebuilt row keeps keyboard focus on the same control, or on the first action left in the card.</summary>
    [DynamicWindowsRuntimeCast(typeof(Control))]
    private void RestoreFocus(string key)
    {
        var target = _rowControls.FirstOrDefault(x => x.Name == key) ?? _rowControls.FirstOrDefault();
        target?.Focus(FocusState.Programmatic);
    }
}

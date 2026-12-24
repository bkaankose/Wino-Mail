using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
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
    private ObservableCollection<MailSuggestionViewModel>? _observed;
    private MenuFlyout? _openFlyout;

    [GeneratedDependencyProperty]
    public partial ObservableCollection<MailSuggestionViewModel>? ItemsSource { get; set; }

    /// <summary>Shown inside the reader's card: no card of its own, wrapping chips, a dismiss button on each.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsEmbedded { get; set; }

    public event EventHandler<MailSuggestionAction>? ActionInvoked;
    public event EventHandler<MailSuggestionViewModel>? DismissRequested;
    public event EventHandler? DismissAllRequested;

    public MailSuggestionPresenter()
    {
        InitializeComponent();
        Unloaded += (_, _) => Observe(null);
        Loaded += (_, _) =>
        {
            Observe(ItemsSource);
            UpdateVisibility();
        };
    }

    partial void OnItemsSourceChanged(ObservableCollection<MailSuggestionViewModel>? newValue)
    {
        Observe(newValue);
        UpdateVisibility();
    }

    partial void OnIsEmbeddedChanged(bool newValue)
    {
        StripRoot.Visibility = newValue ? Visibility.Collapsed : Visibility.Visible;
        EmbeddedRoot.Visibility = newValue ? Visibility.Visible : Visibility.Collapsed;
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
    }

    private void UpdateVisibility()
        => Visibility = ItemsSource is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    private void DismissAll_Click(object sender, RoutedEventArgs e) => DismissAllRequested?.Invoke(this, EventArgs.Empty);

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void ChipDismiss_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MailSuggestionViewModel suggestion })
            DismissRequested?.Invoke(this, suggestion);
    }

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
}

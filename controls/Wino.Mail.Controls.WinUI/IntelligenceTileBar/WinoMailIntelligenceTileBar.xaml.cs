using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Mail.Controls.Primitives;

namespace Wino.Mail.Controls.IntelligenceTileBar;

/// <summary>Renders a wrapping collection of passive mail intelligence indicators.</summary>
public sealed partial class WinoMailIntelligenceTileBar : UserControl
{
    /// <summary>Gets or sets the ordered intelligence tiles.</summary>
    [GeneratedDependencyProperty]
    public partial IEnumerable<WinoIntelligenceTile>? Items { get; set; }

    /// <summary>Gets or sets whether tiles use icon-only rendering.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsCompact { get; set; }

    /// <summary>
    /// Gets or sets whether every tile stays on one line. Hosts that must not grow taller as tiles
    /// arrive — a collapsed header, for one — set this and let the tiles trim instead.
    /// </summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsSingleRow { get; set; }

    /// <summary>Gets or sets whether tiles are plain text with a small icon, without a chip; wins over <see cref="IsCompact"/>.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsPlain { get; set; }

    public WinoMailIntelligenceTileBar()
    {
        InitializeComponent();
        UpdatePresentation();

        // The items panels are only realized once the control is loaded, so the wrapping mode has to
        // be reapplied then; setting it in the constructor alone would never reach them.
        Loaded += (_, _) => UpdatePresentation();
    }

    partial void OnItemsChanged(IEnumerable<WinoIntelligenceTile>? newValue) => UpdatePresentation();

    partial void OnIsCompactChanged(bool newValue) => UpdatePresentation();

    partial void OnIsSingleRowChanged(bool newValue) => UpdatePresentation();

    partial void OnIsPlainChanged(bool newValue) => UpdatePresentation();

    private void UpdatePresentation()
    {
        if (LayoutRoot is null)
            return;

        var plain = IsPlain;
        var compact = IsCompact && !plain;
        var detailed = !IsCompact && !plain;
        CompactItemsPanel.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        DetailedItemsPanel.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;
        PlainItemsPanel.Visibility = plain ? Visibility.Visible : Visibility.Collapsed;

        // Both modes show every tile in the order MailIntelligenceTileFactory gives, priority included, so the reader
        // header lists the same labels as the mail row.
        var items = Items?.Where(static item => item is not null).ToArray() ?? [];
        CompactItemsPanel.ItemsSource = compact ? items : null;
        DetailedItemsPanel.ItemsSource = detailed ? items : null;
        PlainItemsPanel.ItemsSource = plain ? items : null;
        Visibility = items.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        ApplyWrappingMode(CompactItemsPanel);
        ApplyWrappingMode(DetailedItemsPanel);
        ApplyWrappingMode(PlainItemsPanel);
    }

    private void ApplyWrappingMode(ItemsControl itemsControl)
    {
        if (itemsControl.ItemsPanelRoot is WinoWrapPanel panel)
        {
            panel.IsWrappingEnabled = !IsSingleRow;
        }
    }
}

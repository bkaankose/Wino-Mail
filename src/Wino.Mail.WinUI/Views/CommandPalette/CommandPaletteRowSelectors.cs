using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels.CommandPalette;

namespace Wino.Mail.WinUI.Views.CommandPalette;

public partial class CommandPaletteRowTemplateSelector : DataTemplateSelector
{
    public DataTemplate? SectionTemplate { get; set; }
    public DataTemplate? HeaderTemplate { get; set; }
    public DataTemplate? AccountHeaderTemplate { get; set; }
    public DataTemplate? ItemTemplate { get; set; }

    protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);

    protected override DataTemplate SelectTemplateCore(object item)
    {
        var template = item switch
        {
            CommandPaletteRowViewModel { IsSectionHeader: true } => SectionTemplate,
            CommandPaletteRowViewModel { IsAccountHeader: true } => AccountHeaderTemplate,
            CommandPaletteRowViewModel { IsHeader: true } => HeaderTemplate,
            _ => ItemTemplate
        };

        return template ?? throw new InvalidOperationException("A command palette row template is missing.");
    }
}

public partial class CommandPaletteRowStyleSelector : StyleSelector
{
    public Style? HeaderStyle { get; set; }
    public Style? ItemStyle { get; set; }

    protected override Style SelectStyleCore(object item, DependencyObject container)
    {
        var style = item is CommandPaletteRowViewModel { IsItem: false } ? HeaderStyle : ItemStyle;
        return style ?? throw new InvalidOperationException("A command palette row style is missing.");
    }
}

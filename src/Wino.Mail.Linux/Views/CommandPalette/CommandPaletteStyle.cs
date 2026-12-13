using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.CommandPalette;

/// <summary>The palette's stylesheet, loaded once per display beside the static one. Named colours only, so light, dark and the desktop palettes apply.</summary>
internal static class CommandPaletteStyle
{
    public const string Window = "wino-command-palette-window";
    public const string Card = "wino-command-palette";
    public const string Search = "wino-command-palette-search";
    public const string Chip = "wino-command-palette-chip";
    public const string List = "wino-command-palette-list";
    public const string Item = "wino-command-palette-item";
    public const string Selected = "selected";
    public const string Disabled = "wino-command-palette-disabled";
    public const string Pipe = "wino-command-palette-pipe";
    public const string Header = "wino-command-palette-header";
    public const string Address = "wino-command-palette-address";
    public const string Section = "wino-command-palette-section";
    public const string Value = "wino-command-palette-value";
    public const string Badge = "wino-command-palette-badge";
    public const string Footer = "wino-command-palette-footer";
    public const string Empty = "wino-command-palette-empty";

    private const string Css = """
        window.wino-command-palette-window { background: none; box-shadow: none; border-radius: 0; outline: none; }
        .wino-command-palette { margin: 10px; background-color: @popover_bg_color; color: @popover_fg_color; border-radius: 12px; box-shadow: 0 0 0 1px alpha(currentColor, 0.12), 0 6px 20px @shade_color; }
        .wino-command-palette-search { padding: 8px 12px; border-bottom: 1px solid alpha(currentColor, 0.12); }
        .wino-command-palette-search entry, .wino-command-palette-search entry:focus-within { background: none; box-shadow: none; outline: none; font-size: 1.15em; min-height: 32px; }
        .wino-command-palette-chip { padding: 1px 8px; border-radius: 999px; background-color: alpha(@accent_bg_color, 0.15); color: @accent_color; font-weight: 600; font-size: 0.85em; }
        listview.wino-command-palette-list { background: none; padding: 4px 6px 6px; }
        listview.wino-command-palette-list > row { padding: 0; margin: 0; background: none; border-radius: 6px; }
        listview.wino-command-palette-list > row:hover .wino-command-palette-item { background-color: alpha(currentColor, 0.05); }
        .wino-command-palette-item { padding: 4px 10px 4px 0; border-radius: 6px; min-height: 32px; }
        listview.wino-command-palette-list > row .wino-command-palette-item.selected { background-color: alpha(currentColor, 0.09); }
        .wino-command-palette-disabled { opacity: 0.5; }
        .wino-command-palette-pipe { min-width: 3px; margin: 9px 0; border-radius: 2px; background-color: @accent_bg_color; }
        .wino-command-palette-header { padding: 10px 10px 4px; font-size: 0.85em; font-weight: 600; }
        .wino-command-palette-address { font-weight: normal; }
        .wino-command-palette-section { padding: 12px 10px 2px; font-size: 0.85em; font-weight: 600; }
        .wino-command-palette-value { padding: 1px 8px; border-radius: 4px; border: 1px solid alpha(currentColor, 0.15); }
        .wino-command-palette-badge { border-radius: 999px; box-shadow: 0 0 0 2px @popover_bg_color; background-color: @popover_bg_color; }
        .wino-command-palette-footer { padding: 8px 14px; border-top: 1px solid alpha(currentColor, 0.12); font-size: 0.85em; }
        .wino-command-palette-empty { padding: 22px 14px; }
        """;

    private static Gtk.CssProvider? _provider;

    public static void Ensure()
    {
        if (_provider is not null || Gdk.Display.GetDefault() is not { } display) return;
        var provider = Gtk.CssProvider.New();
        provider.LoadFromString(Css);
        Gtk.StyleContext.AddProviderForDisplay(display, provider, WinoStyle.ApplicationPriority);
        _provider = provider;
    }
}

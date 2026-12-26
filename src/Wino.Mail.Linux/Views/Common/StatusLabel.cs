using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.Linux.Views.Common;

/// <summary>A state as a symbol and plain text. Only the symbol has a colour, and every tone has its own shape.</summary>
internal sealed class StatusLabel
{
    private static readonly string[] ToneClasses = ["dim-label", "warning", "error", "success"];

    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    private readonly Gtk.Image _symbol = Symbol();
    private readonly Adw.Spinner _spinner = Adw.Spinner.New();
    private readonly Gtk.Label _text = Gtk.Label.New(string.Empty);

    public StatusLabel()
    {
        _spinner.SetSizeRequest(16, 16);
        _spinner.SetVisible(false);
        _text.AddCssClass("caption");
        _root.SetValign(Gtk.Align.Center);
        _root.SetMarginStart(6);
        _root.Append(_symbol);
        _root.Append(_spinner);
        _root.Append(_text);
    }

    public StatusLabel(string text, StatusTone tone) : this() => Apply(text, tone);

    public Gtk.Widget Root => _root;

    /// <summary>A spinner takes the place of the symbol while the state is work in progress.</summary>
    public void Apply(string text, StatusTone tone, bool isBusy = false)
    {
        _text.SetText(text);
        SetTone(_symbol, tone);
        _symbol.SetVisible(!isBusy);
        _spinner.SetVisible(isBusy);
    }

    public static Gtk.Image Symbol(int size = 16)
    {
        var image = Gtk.Image.New();
        image.AccessibleRole = Gtk.AccessibleRole.Presentation;
        image.SetPixelSize(size);
        image.SetValign(Gtk.Align.Center);
        return image;
    }

    public static void SetTone(Gtk.Image symbol, StatusTone tone)
    {
        // An accent symbol keeps the text colour: with an orange or red system accent it reads like an error.
        var (icon, toneClass) = tone switch
        {
            StatusTone.Success => ("object-select-symbolic", "success"),
            StatusTone.Caution => ("dialog-warning-symbolic", "warning"),
            StatusTone.Critical => ("dialog-error-symbolic", "error"),
            StatusTone.Accent => ("starred-symbolic", string.Empty),
            _ => ("radio-symbolic", "dim-label"),
        };
        symbol.SetFromIconName(icon);
        foreach (var name in ToneClasses) symbol.RemoveCssClass(name);
        if (toneClass.Length > 0) symbol.AddCssClass(toneClass);
    }
}

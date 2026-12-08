using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// Icon and colors of a virtual folder (design board 6, Windows VirtualFolderAppearanceDialog): the shared account group
/// icon set, independent text and background colors from the folder palette, each with Reset and a color well for any
/// other color, and a light and dark preview with the contrast caution. Only the choices scroll; the preview stays in view
/// below them. Save returns the appearance; Cancel null.
/// </summary>
internal static class VirtualFolderAppearanceDialog
{
    private const double MinimumContrast = 4.5;
    private const string LightBackground = "#FAFAFA";
    private const string LightText = "#1E1E1E";
    private const string DarkBackground = "#242424";
    private const string DarkText = "#FFFFFF";

#if DEBUG
    internal static (Action<AccountGroupIcon> Icon, Action<string?> Text, Action<string?> Background, Action Save, Action Cancel, Func<string> Describe)? DebugOpen { get; private set; }
#endif

    public static async Task<VirtualFolderAppearance?> ShowAsync(Gtk.Widget owner, VirtualFolderAppearance current, string? previewName)
    {
        var icon = AccountGroupIcons.Normalize(current.Icon);
        var text = Normalize(current.TextColorHex);
        var background = Normalize(current.BackgroundColorHex);
        var name = string.IsNullOrWhiteSpace(previewName) ? Translator.VirtualFolderEditor_FolderName : previewName.Trim();
        var palette = FolderColorOption.CreateAll();

        // Wide enough for the 24 icons in two rows of twelve 40 px tiles. A dialog that follows its content takes the
        // content's minimum width here (the wrapping grids), so this one has a fixed width; a narrower window shrinks it.
        var form = new FormDialog(Translator.VirtualFolderAppearance_Title, null, Translator.Buttons_Save);
        form.Dialog.SetFollowsContentSize(false);
        form.ContentWidth = 580;
        var body = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroll.SetPropagateNaturalHeight(true);
        scroll.SetPropagateNaturalWidth(true);
        scroll.SetMaxContentHeight(400);
        scroll.SetChild(body);
        form.Add(scroll);

        var icons = new WinoChoiceGrid(Translator.VirtualFolderAppearance_Icon);
        var iconValues = AccountGroupIcons.All;
        foreach (var value in iconValues)
            icons.Add(new WinoIcon(AccountGroupIcons.GetGlyph(value), 20).Root, AccountGroupIcons.GetDisplayName(value));
        icons.SelectedIndex = Array.IndexOf(iconValues, icon);
        form.Own(icons);
        body.Append(Section(Translator.VirtualFolderAppearance_Icon, null, null, icons.Root));

        var textStatus = Status();
        var textReset = ResetButton(Translator.VirtualFolderAppearance_ResetTextColor);
        var textSwatches = new WinoColorSwatches(Translator.VirtualFolderAppearance_TextColor);
        textSwatches.SetColors([.. palette.Select(static option => (option.TextColorHex, option.DisplayName))]);
        form.Own(new ActionDisposable(textSwatches.Release));
        var textWell = new WinoColorWell(false, Translator.VirtualFolderAppearance_MoreTextColors);
        form.Own(textWell);
        body.Append(Section(Translator.VirtualFolderAppearance_TextColor, textStatus, textReset, Swatches(textSwatches, textWell)));

        var backgroundStatus = Status();
        var backgroundReset = ResetButton(Translator.VirtualFolderAppearance_ResetBackgroundColor);
        var backgroundSwatches = new WinoColorSwatches(Translator.VirtualFolderAppearance_BackgroundColor);
        backgroundSwatches.SetColors([.. palette.Select(static option => (option.BackgroundColorHex, option.DisplayName))]);
        form.Own(new ActionDisposable(backgroundSwatches.Release));
        var backgroundWell = new WinoColorWell(false, Translator.VirtualFolderAppearance_MoreBackgroundColors);
        form.Own(backgroundWell);
        body.Append(Section(Translator.VirtualFolderAppearance_BackgroundColor, backgroundStatus, backgroundReset, Swatches(backgroundSwatches, backgroundWell)));

        var light = new Preview(Translator.VirtualFolderAppearance_Light, LightBackground, LightText);
        var dark = new Preview(Translator.VirtualFolderAppearance_Dark, DarkBackground, DarkText);
        var previews = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        previews.SetHomogeneous(true);
        previews.Append(light.Root);
        previews.Append(dark.Root);
        var note = Note();
        var contrast = Note();
        contrast.AddCssClass("warning");
        contrast.SetText(Translator.VirtualFolderAppearance_LowContrast);
        var preview = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        preview.Append(previews);
        preview.Append(note);
        preview.Append(contrast);
        var previewSection = Section(Translator.VirtualFolderAppearance_Preview, null, null, preview);
        form.Add(Gtk.Separator.New(Gtk.Orientation.Horizontal));
        form.Add(previewSection);

        void Refresh()
        {
            textSwatches.SelectedHex = text;
            backgroundSwatches.SelectedHex = background;
            textWell.SetHex(text ?? "#000000");
            backgroundWell.SetHex(background ?? "#FFFFFF");
            textStatus.SetText(text is null ? Translator.VirtualFolderAppearance_TextDefaultStatus : string.Format(Translator.VirtualFolderAppearance_CustomStatus, text));
            backgroundStatus.SetText(background is null ? Translator.VirtualFolderAppearance_BackgroundDefaultStatus : string.Format(Translator.VirtualFolderAppearance_CustomStatus, background));
            textReset.SetSensitive(text is not null);
            backgroundReset.SetSensitive(background is not null);
            var glyph = AccountGroupIcons.GetGlyph(icon);
            light.Show(glyph, name, text, background);
            dark.Show(glyph, name, text, background);
            var hasColor = text is not null || background is not null;
            note.SetText(!hasColor ? string.Empty : background is not null && text is null
                ? Translator.VirtualFolderAppearance_AutoTextNote
                : Translator.VirtualFolderAppearance_FixedColorsNote);
            note.SetVisible(hasColor);
            contrast.SetVisible(text is not null && background is not null && ContrastRatio(text, background) < MinimumContrast);
        }

        void SetIcon(AccountGroupIcon value)
        {
            icon = value;
            icons.SelectedIndex = Array.IndexOf(iconValues, value);
            Refresh();
        }
        void SetText(string? value)
        {
            text = Normalize(value);
            Refresh();
        }
        void SetBackground(string? value)
        {
            background = Normalize(value);
            Refresh();
        }

        icons.Selected += index =>
        {
            if (index >= 0 && index < iconValues.Length) SetIcon(iconValues[index]);
        };
        textSwatches.SelectionChanged += SetText;
        backgroundSwatches.SelectionChanged += SetBackground;
        textWell.ColorPicked += hex => SetText(hex);
        backgroundWell.ColorPicked += hex => SetBackground(hex);
        form.Own(GtkSignals.OnClicked(textReset, () => SetText(null)));
        form.Own(GtkSignals.OnClicked(backgroundReset, () => SetBackground(null)));
        Refresh();

#if DEBUG
        DebugOpen = (SetIcon, SetText, SetBackground, form.DebugConfirm, () => form.Close(false),
            () => $"icon={icon} text={text} background={background} contrast={contrast.GetVisible()} note={note.GetText()}");
#endif
        try
        {
            return await form.PresentAsync(owner) ? new VirtualFolderAppearance(icon, text, background) : null;
        }
        finally
        {
#if DEBUG
            DebugOpen = null;
#endif
        }
    }

    private static string? Normalize(string? hex) => string.IsNullOrWhiteSpace(hex) ? null : hex.Trim().ToUpperInvariant();

    private static Gtk.Widget Section(string title, Gtk.Label? status, Gtk.Button? reset, Gtk.Widget content)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        var header = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var titles = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        titles.SetHexpand(true);
        var heading = Gtk.Label.New(title);
        heading.AddCssClass("heading");
        heading.SetXalign(0);
        titles.Append(heading);
        if (status is not null) titles.Append(status);
        header.Append(titles);
        if (reset is not null) header.Append(reset);
        box.Append(header);
        box.Append(content);
        return box;
    }

    private static Gtk.Widget Swatches(WinoColorSwatches swatches, WinoColorWell well)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        swatches.Root.SetHexpand(true);
        box.Append(swatches.Root);
        well.Root.SetValign(Gtk.Align.Start);
        box.Append(well.Root);
        return box;
    }

    private static Gtk.Label Status()
    {
        var label = Gtk.Label.New(string.Empty);
        label.AddCssClass("caption");
        label.AddCssClass("dim-label");
        label.SetXalign(0);
        return label;
    }

    private static Gtk.Label Note()
    {
        var label = Gtk.Label.New(string.Empty);
        label.AddCssClass("caption");
        label.SetWrap(true);
        label.SetXalign(0);
        return label;
    }

    private static Gtk.Button ResetButton(string accessibleName)
    {
        var button = Gtk.Button.NewWithLabel(Translator.Buttons_Reset);
        button.SetValign(Gtk.Align.Center);
        WinoA11y.Rename(button, accessibleName);
        return button;
    }

    private static double ContrastRatio(string first, string second)
    {
        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string hex)
    {
        if (WinoRgba.FromHexString(hex) is not { } color) return 0;
        static double Channel(byte value)
        {
            var channel = value / 255d;
            return channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    /// <summary>One theme's preview: the folder row as the pane draws it on that theme's background.</summary>
    private sealed class Preview
    {
        private readonly string _themeText;
        private readonly WinoIcon _icon = new(WinoIconGlyph.Folder, 16);
        private readonly Gtk.Label _name = Gtk.Label.New(string.Empty);
        private string? _nameClass;

        public Preview(string title, string backgroundHex, string textHex)
        {
            _themeText = textHex;
            Root = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
            Root.AddCssClass("card");
            if (WinoTint.FillClassFor(backgroundHex, textHex) is { } fill) Root.AddCssClass(fill);
            var caption = Gtk.Label.New(title);
            caption.AddCssClass("caption");
            caption.SetOpacity(0.7);
            caption.SetXalign(0);
            caption.SetMarginStart(10);
            caption.SetMarginTop(8);
            var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
            row.SetMarginStart(10);
            row.SetMarginEnd(10);
            row.SetMarginBottom(10);
            _icon.Root.SetValign(Gtk.Align.Center);
            _name.SetEllipsize(Pango.EllipsizeMode.End);
            row.Append(_icon.Root);
            row.Append(_name);
            Root.Append(caption);
            Root.Append(row);
            Root.AccessibleRole = Gtk.AccessibleRole.Presentation;
        }

        public Gtk.Box Root { get; }

        public void Show(WinoIconGlyph glyph, string name, string? text, string? background)
        {
            _icon.SetIcon(glyph);
            _icon.TintHex = text ?? _themeText;
            _name.SetText(name);
            var nameClass = background is not null ? WinoTint.FillClassFor(background, text) : WinoTint.ClassFor(text ?? _themeText);
            Swap(_name, ref _nameClass, nameClass);
            if (background is not null) _name.AddCssClass(WinoCssClass.ShellTitleChip);
            else _name.RemoveCssClass(WinoCssClass.ShellTitleChip);
        }

        private static void Swap(Gtk.Widget widget, ref string? current, string? next)
        {
            if (string.Equals(current, next, StringComparison.Ordinal)) return;
            if (current is not null) widget.RemoveCssClass(current);
            if (next is not null) widget.AddCssClass(next);
            current = next;
        }
    }
}

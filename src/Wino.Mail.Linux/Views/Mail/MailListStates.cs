using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

internal enum MailListEmptyState { FolderEmpty, NoSearchResult, NoOnlineSearchResult, SnoozedEmpty }

/// <summary>The empty list: a glyph from the icon font, one line of text and an optional description (Adw.StatusPage takes icon names only).</summary>
internal sealed class MailListStates
{
    private readonly Gtk.Box _root;
    private readonly WinoIcon _icon;
    private readonly Gtk.Label _text;
    private readonly Gtk.Label _description;
    private MailListEmptyState? _shown;

    public MailListStates()
    {
        _root = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        _root.SetHalign(Gtk.Align.Center);
        _root.SetValign(Gtk.Align.Center);
        _root.SetMarginTop(20);
        _root.SetMarginBottom(20);
        _root.SetMarginStart(20);
        _root.SetMarginEnd(20);
        _icon = new WinoIcon(WinoIconGlyph.Inbox, 48, WinoIconMode.Mono);
        _icon.Root.AddCssClass("dim-label");
        _icon.Root.SetHalign(Gtk.Align.Center);
        _text = Gtk.Label.New(string.Empty);
        _text.AddCssClass("title-4");
        _text.SetWrap(true);
        _text.SetJustify(Gtk.Justification.Center);
        _text.SetMaxWidthChars(28);
        _description = Gtk.Label.New(string.Empty);
        _description.AddCssClass("dim-label");
        _description.SetWrap(true);
        _description.SetJustify(Gtk.Justification.Center);
        _description.SetMaxWidthChars(36);
        _description.SetVisible(false);
        _root.Append(_icon.Root);
        _root.Append(_text);
        _root.Append(_description);
    }

    public Gtk.Widget Root => _root;

    public void Show(MailListEmptyState state, bool force = false)
    {
        if (_shown == state && !force) return;
        _shown = state;
        var (glyph, text) = state switch
        {
            MailListEmptyState.NoSearchResult => (WinoIconGlyph.Find, Translator.NoMessageCrieteria),
            MailListEmptyState.NoOnlineSearchResult => (WinoIconGlyph.GlobeSearch, Translator.NoMessageCrieteria),
            MailListEmptyState.SnoozedEmpty => (WinoIconGlyph.Clock, Translator.MailSnooze_EmptyTitle),
            _ => (WinoIconGlyph.Inbox, Translator.NoMessageEmptyFolder),
        };
        _icon.SetIcon(glyph);
        _text.SetText(text);
        var description = state == MailListEmptyState.SnoozedEmpty ? Translator.MailSnooze_EmptyDescription : string.Empty;
        _description.SetText(description);
        _description.SetVisible(description.Length > 0);
        WinoA11y.Label(_root, description.Length > 0 ? $"{text}, {description}" : text);
    }

    /// <summary>Shows the current state again with the texts of the current language.</summary>
    public void Relocalize()
    {
        if (_shown is { } state) Show(state, force: true);
    }
}

using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.Illustrations;
using Wino.Mail.Controls.Linux.Common;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

internal enum MailListEmptyState { FolderEmpty, NoSearchResult, NoOnlineSearchResult, SnoozedEmpty, VirtualFolderEmpty }

/// <summary>
/// The empty list: the empty-folder illustration, or a glyph from the icon font for search and the special views, one
/// line of text and an optional description (Adw.StatusPage takes icon names only).
/// </summary>
internal sealed class MailListStates : IDisposable
{
    private readonly Gtk.Box _root;
    private readonly WinoIcon _icon;
    private readonly WinoIllustrationView _illustration = new(WinoIllustrations.EmptyFolder, 112);
    private readonly Gtk.Label _text;
    private readonly Gtk.Label _description;
    private readonly Gtk.Box _virtualActions;
    private readonly Gtk.Label _localOnly;
    private readonly IDisposable[] _signals;
    private string _virtualDescription = string.Empty;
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
        _icon.Root.SetVisible(false);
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
        _root.Append(_illustration.Root);
        _root.Append(_icon.Root);
        _root.Append(_text);
        _root.Append(_description);

        _virtualActions = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        _virtualActions.SetHalign(Gtk.Align.Center);
        _virtualActions.SetMarginTop(6);
        var edit = Gtk.Button.NewWithLabel(Translator.VirtualFolderList_EditButton);
        edit.AddCssClass("suggested-action");
        edit.AddCssClass("pill");
        var sync = Gtk.Button.NewWithLabel(Translator.VirtualFolderList_Synchronize);
        sync.AddCssClass("pill");
        _virtualActions.Append(edit);
        _virtualActions.Append(sync);
        _virtualActions.SetVisible(false);
        _signals = [GtkSignals.OnClicked(edit, () => EditRequested?.Invoke()), GtkSignals.OnClicked(sync, () => SynchronizeRequested?.Invoke())];
        _localOnly = Gtk.Label.New(Translator.VirtualFolderList_LocalOnly);
        _localOnly.AddCssClass("caption");
        _localOnly.AddCssClass("dim-label");
        _localOnly.SetWrap(true);
        _localOnly.SetJustify(Gtk.Justification.Center);
        _localOnly.SetMaxWidthChars(36);
        _localOnly.SetVisible(false);
        _root.Append(_virtualActions);
        _root.Append(_localOnly);
    }

    public void Dispose()
    {
        foreach (var signal in _signals) signal.Dispose();
        _illustration.Dispose();
        EditRequested = null;
        SynchronizeRequested = null;
    }

    public event Action? EditRequested;

    public event Action? SynchronizeRequested;

    /// <summary>What the open virtual folder searches, shown in its empty state.</summary>
    public void SetVirtualDescription(string? text)
    {
        _virtualDescription = text ?? string.Empty;
        if (_shown == MailListEmptyState.VirtualFolderEmpty) Show(MailListEmptyState.VirtualFolderEmpty, force: true);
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
            MailListEmptyState.VirtualFolderEmpty => (WinoIconGlyph.Find, Translator.VirtualFolderList_EmptyTitle),
            _ => (WinoIconGlyph.Inbox, Translator.NoMessageEmptyFolder),
        };
        _icon.SetIcon(glyph);
        _illustration.Root.SetVisible(state == MailListEmptyState.FolderEmpty);
        _icon.Root.SetVisible(state != MailListEmptyState.FolderEmpty);
        _text.SetText(text);
        var description = state switch
        {
            MailListEmptyState.SnoozedEmpty => Translator.MailSnooze_EmptyDescription,
            MailListEmptyState.VirtualFolderEmpty => _virtualDescription,
            _ => string.Empty,
        };
        _description.SetText(description);
        _description.SetVisible(description.Length > 0);
        var isVirtual = state == MailListEmptyState.VirtualFolderEmpty;
        _virtualActions.SetVisible(isVirtual);
        _localOnly.SetVisible(isVirtual);
        WinoA11y.Label(_root, description.Length > 0 ? $"{text}, {description}" : text);
    }

    /// <summary>Shows the current state again with the texts of the current language.</summary>
    public void Relocalize()
    {
        if (_shown is { } state) Show(state, force: true);
    }
}

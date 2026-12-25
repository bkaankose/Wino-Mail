using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.AccountIcon;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// The frame of the purchase window and of the window after a store purchase: a flat header, a scrolling body and the
/// buttons below it, which stay in view on a small tile. Unlike <see cref="FormDialog"/> the title is part of the body
/// and the button texts wrap, because they carry a price. Build it on the main thread, then present it once.
/// </summary>
internal sealed class PurchaseDialogFrame
{
    private const int TileSize = 52;

    /// <summary>An account icon draws its glyph at 0.8 of its size, so this one is 28 px large.</summary>
    private const int TileIconSize = 35;

    private readonly Gtk.Button _primary = Gtk.Button.NewWithMnemonic(string.Empty);
    private readonly Gtk.Button _secondary = Gtk.Button.NewWithMnemonic(string.Empty);
    private readonly List<IDisposable> _owned = [];
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _confirmed;

    public PurchaseDialogFrame(int contentWidth)
    {
        Dialog.SetContentWidth(contentWidth);

        var header = Adw.HeaderBar.New();
        header.SetShowTitle(false);

        Body.SetMarginStart(24);
        Body.SetMarginEnd(24);
        Body.SetMarginBottom(12);
        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroll.SetPropagateNaturalHeight(true);
        scroll.SetChild(Body);

        var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        buttons.SetHomogeneous(true);
        buttons.SetMarginTop(12);
        buttons.SetMarginBottom(24);
        buttons.SetMarginStart(24);
        buttons.SetMarginEnd(24);
        foreach (var button in (Gtk.Button[])[_secondary, _primary])
        {
            button.SetHexpand(true);
            if (button.GetChild() is Gtk.Label label)
            {
                label.SetWrap(true);
                label.SetWrapMode(Pango.WrapMode.WordChar);
                label.SetJustify(Gtk.Justification.Center);
            }
            buttons.Append(button);
        }
        _primary.AddCssClass("suggested-action");

        var view = Adw.ToolbarView.New();
        view.AddTopBar(header);
        view.SetContent(scroll);
        view.AddBottomBar(buttons);
        Dialog.SetChild(view);
        Dialog.SetDefaultWidget(_primary);
        Dialog.SetFocus(_primary);

        _owned.Add(GtkSignals.OnClicked(_primary, () =>
        {
            _confirmed = true;
            Dialog.Close();
        }));
        _owned.Add(GtkSignals.OnClicked(_secondary, () => Dialog.Close()));
        _owned.Add(GtkSignals.Connect<Adw.Dialog>(h => Dialog.OnClosed += h, h => Dialog.OnClosed -= h, (_, _) => Closed()));
    }

    public Adw.Dialog Dialog { get; } = Adw.Dialog.New();

    public Gtk.Box Body { get; } = Gtk.Box.New(Gtk.Orientation.Vertical, 12);

    /// <summary>Disposed when the dialog closed.</summary>
    public T Own<T>(T subscription) where T : IDisposable
    {
        _owned.Add(subscription);
        return subscription;
    }

    /// <summary>An empty <paramref name="secondary"/> leaves one button.</summary>
    public void SetButtons(string primary, string secondary)
    {
        var used = new HashSet<char>();
        _secondary.SetVisible(secondary.Length > 0);
        _secondary.SetLabel(Mnemonics.Assign(secondary, used));
        _primary.SetLabel(Mnemonics.Assign(primary, used));
    }

    /// <summary>
    /// Adw.Dialog measures its content once, when a content size is set, so a height that changed later would leave a
    /// gap or a scroll bar.
    /// </summary>
    public void FitHeight() => Dialog.SetContentHeight(-1);

    /// <summary>Main thread only, once. True when the primary button closed the dialog.</summary>
    public Task<bool> PresentAsync(Gtk.Widget owner)
    {
        Dialog.Present(owner);
        return _completion.Task;
    }

    /// <summary>The provider icons of <paramref name="accounts"/>, then <paramref name="last"/>.</summary>
    public static Gtk.Box Tiles(IReadOnlyList<MailAccount> accounts, Gtk.Widget last)
    {
        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        foreach (var account in accounts)
        {
            var icon = new WinoAccountIcon(TileIconSize)
            {
                Account = account.IsLocalOnly
                    ? new AccountIconInfo(AccountIconProvider.Local)
                    : MailAccountIconInfoFactory.CreateProviderFallback(account.ProviderType, account.SpecialImapProvider),
                AccessibleName = account.Name,
            };
            row.Append(Tile(icon.Root));
        }
        row.Append(last);
        return row;
    }

    /// <summary>A decorative tile; <paramref name="cssClass"/> gives it its border and colour.</summary>
    public static Gtk.Widget GlyphTile(WinoIconGlyph glyph, string cssClass)
    {
        var tile = Tile(WinoIcons.Label(glyph, 24));
        // Hides the tile from screen readers; the texts say the same.
        tile.AccessibleRole = Gtk.AccessibleRole.Presentation;
        tile.AddCssClass(cssClass);
        return tile;
    }

    public static Gtk.Label Text(string text, params ReadOnlySpan<string> cssClasses)
    {
        var label = Gtk.Label.New(text);
        label.SetXalign(0);
        label.SetWrap(true);
        label.SetWrapMode(Pango.WrapMode.WordChar);
        foreach (var cssClass in cssClasses) label.AddCssClass(cssClass);
        return label;
    }

    private static Adw.Bin Tile(Gtk.Widget child)
    {
        var tile = Adw.Bin.New();
        tile.AddCssClass("wino-purchase-tile");
        tile.SetSizeRequest(TileSize, TileSize);
        tile.SetHalign(Gtk.Align.Start);
        tile.SetValign(Gtk.Align.Start);
        child.SetHalign(Gtk.Align.Center);
        child.SetValign(Gtk.Align.Center);
        tile.SetChild(child);
        return tile;
    }

    private void Closed()
    {
        foreach (var subscription in _owned) subscription.Dispose();
        _owned.Clear();
        _completion.TrySetResult(_confirmed);
    }
}

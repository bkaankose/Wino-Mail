using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.MailList;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Views.Contacts;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// The reader's To, Cc and Bcc rows (Windows MailRenderingPage InternetAddressTemplate): every recipient
/// is a link that opens the person hub (<see cref="PersonHubPresenter"/>); its menu copies the address
/// through <c>CopyClipboardCommand</c>. The sender opens the same hub.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private MailRecipientRows _recipientRows = null!;

    private NSView BuildRecipientRows()
    {
        _recipientRows = new MailRecipientRows();
        _recipientRows.ContactInvoked += (_, args) => ShowContactCard(args.Name, args.Address, args.Anchor, args.Contact);
        _recipientRows.CopyRequested += (_, address) => CopyAddress(address);
        return _recipientRows;
    }

    /// <summary>A transparent link over the sender's name and address that opens the sender's card.</summary>
    private void AttachSenderLink(NSView nameLine)
    {
        var link = new MailLinkButton(string.Empty) { Transparent = true };
        // The overlay follows the labels' size; it must not pull the line narrower.
        link.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        link.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Vertical);
        link.Activated += (_, _) => ShowContactCard(ViewModel.FromName, ViewModel.FromAddress, link);
        link.Menu = new NSMenu { AutoEnablesItems = false };
        link.Menu.AddItem(new NSMenuItem(Translator.MacOS_Reader_CopyAddress, (_, _) => CopyAddress(ViewModel.FromAddress))
        {
            Image = WinoIcons.Image(WinoIconGlyph.Copy, 16)
        });
        WinoAccessibility.Label(link, Translator.ComposerFrom.Trim());
        WinoLayout.Fill(link, nameLine);
        _senderLink = link;
    }

    private MailLinkButton? _senderLink;

    /// <summary>
    /// Follows accent changes for the reader's links through the page's binding scope, so the static
    /// event never outlives the page (the links themselves do not subscribe).
    /// </summary>
    private void BindRecipientAccent()
    {
        EventHandler handler = (_, _) => _ = Dispatcher.ExecuteOnUIThread(() =>
        {
            if (Bindings.IsDisposed) return;
            _senderLink?.RefreshAccent();
            _recipientRows.RefreshAccent();
        });
        WinoStyle.AccentChanged += handler;
        Bindings.Own(new ActionDisposable(() => WinoStyle.AccentChanged -= handler));
    }

    private void UpdateRecipientRows()
    {
        _recipientRows.SetRecipients(MailRecipientRows.To, Translator.ComposerTo.Trim(), ViewModel.ToItems.ToArray());
        // "Cc:" and "Bcc:" are the protocol labels; Windows shows them untranslated too.
        _recipientRows.SetRecipients(MailRecipientRows.Cc, "Cc:", ViewModel.CcItems.ToArray());
        _recipientRows.SetRecipients(MailRecipientRows.Bcc, "Bcc:", ViewModel.BccItems.ToArray());
        if (_senderLink is not null)
        {
            var sender = string.IsNullOrWhiteSpace(ViewModel.FromName) ? ViewModel.FromAddress : $"{ViewModel.FromName} <{ViewModel.FromAddress}>";
            WinoAccessibility.Label(_senderLink, $"{Translator.ComposerFrom.Trim()} {sender}");
        }
    }

    private void CopyAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return;
        Observe(ViewModel.CopyClipboardCommand.ExecuteAsync(address));
    }

    /// <summary>Opens the person hub for the sender or a recipient (Windows InternetAddressTemplate flyout).</summary>
    private void ShowContactCard(string? name, string? address, NSView anchor, AccountContactViewModel? contact = null)
    {
        if (string.IsNullOrWhiteSpace(address) || anchor.Window is null) return;
        _personHub.Show(anchor, address, name, contact?.SourceContact, ViewModel.CurrentMailAccountId);
    }

    /// <summary>Closes the hub when this reader opened it.</summary>
    private void CloseContactCard() => _personHub.CloseIfAnchoredIn(View);
}

/// <summary>
/// To, Cc and Bcc rows: a wrapping row that starts with its caption, then the recipient links. The
/// caption is a borderless button like the links, so both share one baseline. A row shows at most
/// <see cref="TokenLimit"/> recipients and a "{0} more" link that expands it in place until the next message.
/// </summary>
internal sealed class MailRecipientRows : NSView
{
    public const int To = 0;
    public const int Cc = 1;
    public const int Bcc = 2;
    private const int TokenLimit = 8;

    private readonly Row[] _rows;

    private sealed class Row
    {
        public required WinoFlowView Flow { get; init; }
        public required MailRecipientCaption Caption { get; init; }
        public AccountContactViewModel[] Contacts { get; set; } = [];
        public bool Expanded { get; set; }
    }

    public sealed record ContactInvokedArgs(string Name, string Address, NSView Anchor, AccountContactViewModel Contact);

    public MailRecipientRows()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        _rows = new Row[3];
        var stack = WinoLayout.VStack(4);
        for (int index = 0; index < _rows.Length; index++)
        {
            var flow = new WinoFlowView { Spacing = 4, LineSpacing = 2, Hidden = true };
            stack.AddArrangedSubview(flow);
            flow.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor).Active = true;
            _rows[index] = new Row { Flow = flow, Caption = new MailRecipientCaption() };
        }
        WinoLayout.Fill(stack, this);
        Hidden = true;
    }

    /// <summary>A recipient link was clicked; the anchor is the link, for the contact card.</summary>
    public event EventHandler<ContactInvokedArgs>? ContactInvoked;

    /// <summary>"Copy address" was chosen from a recipient's menu.</summary>
    public event EventHandler<string>? CopyRequested;

    public void SetRecipients(int row, string label, IReadOnlyList<AccountContactViewModel> contacts)
    {
        var target = _rows[row];
        target.Caption.Text = label;
        if (!SameContacts(target.Contacts, contacts))
        {
            target.Contacts = contacts.ToArray();
            Rebuild(target);
        }
        target.Flow.Hidden = target.Contacts.Length == 0;
        Hidden = _rows.All(static candidate => candidate.Flow.Hidden);
    }

    /// <summary>Re-applies the accent to the links (the owner follows the accent event).</summary>
    public void RefreshAccent()
    {
        foreach (var row in _rows)
            foreach (var link in row.Flow.Subviews.OfType<MailLinkButton>()) link.RefreshAccent();
    }

    /// <summary>Collapses expanded rows again, for the next message.</summary>
    public void ResetExpansion()
    {
        foreach (var row in _rows)
        {
            if (!row.Expanded) continue;
            row.Expanded = false;
            Rebuild(row);
        }
    }

    private static bool SameContacts(IReadOnlyList<AccountContactViewModel> current, IReadOnlyList<AccountContactViewModel> next)
    {
        if (current.Count != next.Count) return false;
        for (int index = 0; index < current.Count; index++)
            if (!ReferenceEquals(current[index], next[index])) return false;
        return true;
    }

    private void Rebuild(Row row)
    {
        var views = new List<NSView> { row.Caption };
        var shown = row.Expanded ? row.Contacts : row.Contacts.Take(TokenLimit).ToArray();
        foreach (var contact in shown) views.Add(Token(contact));
        int hidden = row.Contacts.Length - shown.Length;
        if (hidden > 0)
        {
            var more = new MailLinkButton(string.Format(Translator.MacOS_Reader_MoreRecipients, hidden), NSFont.SystemFontOfSize(12, NSFontWeight.Medium));
            more.Activated += (_, _) =>
            {
                row.Expanded = true;
                Rebuild(row);
            };
            views.Add(more);
        }
        var previous = row.Flow.Subviews;
        row.Flow.SetItems(views);
        foreach (var old in previous) if (!ReferenceEquals(old, row.Caption)) old.Dispose();
    }

    private MailLinkButton Token(AccountContactViewModel contact)
    {
        // Windows ShortNameOrYou without its ";" separator: each recipient is its own link here.
        var text = contact.ShortNameOrYouLabel;
        var token = new MailLinkButton(text ?? string.Empty, NSFont.SystemFontOfSize(12)) { ToolTip = contact.DisplayName };
        WinoAccessibility.Label(token, contact.DisplayName);
        var name = contact.Name ?? string.Empty;
        var address = contact.Address ?? string.Empty;
        token.Activated += (_, _) => ContactInvoked?.Invoke(this, new ContactInvokedArgs(name, address, token, contact));
        token.Menu = new NSMenu { AutoEnablesItems = false };
        token.Menu.AddItem(new NSMenuItem(Translator.MacOS_Reader_CopyAddress, (_, _) => CopyRequested?.Invoke(this, address))
        {
            Image = WinoIcons.Image(WinoIconGlyph.Copy, 16),
            Enabled = address.Length > 0
        });
        return token;
    }

#if DEBUG
    /// <summary>Debug: the rows with their visible tokens.</summary>
    public string Dump()
        => string.Join(" | ", _rows.Select(static row => $"{row.Caption.Text} hidden={row.Flow.Hidden} expanded={row.Expanded} count={row.Contacts.Length} tokens=[" +
            string.Join(", ", row.Flow.Subviews.OfType<MailLinkButton>().Select(static token => token.Text)) + "]"));
#endif

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ContactInvoked = null;
            CopyRequested = null;
            foreach (var row in _rows) row.Caption.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// The "To:", "Cc:" or "Bcc:" caption at the start of a recipient row: a borderless button drawn
/// like the recipient links (same cell, same baseline) that takes no clicks or focus.
/// </summary>
internal sealed class MailRecipientCaption : NSButton
{
    public MailRecipientCaption()
    {
        Bordered = false;
        TranslatesAutoresizingMaskIntoConstraints = false;
        SetButtonType(NSButtonType.MomentaryChange);
        AccessibilityRole = NSAccessibilityRoles.StaticTextRole;
    }

    public string Text
    {
        get => Title;
        set => AttributedTitle = new Foundation.NSAttributedString(value ?? string.Empty, new NSStringAttributes
        {
            ForegroundColor = WinoStyle.SecondaryText,
            Font = NSFont.SystemFontOfSize(12, NSFontWeight.Semibold)
        });
    }

    public override bool AcceptsFirstResponder() => false;

    public override NSView? HitTest(CGPoint point) => null;
}

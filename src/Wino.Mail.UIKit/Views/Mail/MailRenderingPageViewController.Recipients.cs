using Microsoft.Extensions.DependencyInjection;
using UIKit;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.MailList;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>
/// The reader's To, Cc and Bcc rows and the person hub (Mac MailRenderingPageViewController.Recipients, Windows
/// InternetAddressTemplate): every recipient is a link that opens the person hub (<see cref="PersonHubPresenter"/>), a
/// popover on iPad and a sheet with medium and large detents on iPhone. The sender opens the same hub. A long press on
/// a link offers Copy address through <c>CopyClipboardCommand</c>.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private MailRecipientRows _recipientRows = new();
    private bool _contactCardShown;
    private UIButton? _senderLink;

    private UIView BuildRecipientRows()
    {
        _recipientRows.IsOwnAddress = IsOwnAccountAddress;
        _recipientRows.ContactInvoked += (_, args) => ShowContactCard(args.Name, args.Address, args.Anchor, args.Contact);
        _recipientRows.CopyRequested += (_, address) => CopyAddress(address);
        return _recipientRows;
    }

    /// <summary>A transparent button over the sender's name and address that opens the sender's card.</summary>
    private void AttachSenderLink(UIView nameLines)
    {
        var link = new UIButton(UIButtonType.Custom) { TranslatesAutoresizingMaskIntoConstraints = false };
        link.PrimaryActionTriggered += (_, _) => ShowContactCard(ViewModel.FromName, ViewModel.FromAddress, link);
        link.AddInteraction(new UIContextMenuInteraction(new MenuInteraction(() => string.IsNullOrWhiteSpace(ViewModel.FromAddress) ? null : UIMenu.Create(
        [
            UIAction.Create(Translator.MacOS_Reader_CopyAddress, WinoIcons.Image(WinoIconGlyph.Copy, 18), null, _ => CopyAddress(ViewModel.FromAddress))
        ]))));
        link.AccessibilityTraits = UIAccessibilityTrait.Link;
        WinoAccessibility.Label(link, Translator.ComposerFrom.Trim());
        WinoLayout.Fill(link, nameLines);
        _senderLink = link;
    }

    private void UpdateRecipientRows()
    {
        _recipientRows.SetRecipients(MailRecipientRows.To, Translator.Mobile_Reader_To, ViewModel.ToItems.ToArray());
        _recipientRows.SetRecipients(MailRecipientRows.Cc, Translator.Mobile_Reader_Cc, ViewModel.CcItems.ToArray());
        _recipientRows.SetRecipients(MailRecipientRows.Bcc, Translator.Mobile_Reader_Bcc, ViewModel.BccItems.ToArray());
        if (_senderLink is not null)
        {
            var sender = string.IsNullOrWhiteSpace(ViewModel.FromName) ? ViewModel.FromAddress : $"{ViewModel.FromName} <{ViewModel.FromAddress}>";
            WinoAccessibility.Label(_senderLink, $"{Translator.ComposerFrom.Trim()} {sender}");
        }
    }

    /// <summary>The address of the account the open message arrived in; it reads as "me" and "You" in the reader.</summary>
    private bool IsOwnAccountAddress(string? address)
    {
        var account = _currentItem?.MailCopy?.AssignedAccount?.Address;
        return !string.IsNullOrWhiteSpace(address) && !string.IsNullOrWhiteSpace(account)
            && string.Equals(address.Trim(), account.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private void CopyAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return;
        Observe(ViewModel.CopyClipboardCommand.ExecuteAsync(address));
    }

    /// <summary>Opens the person hub for the sender or a recipient, anchored to the tapped name.</summary>
    private void ShowContactCard(string? name, string? address, UIView anchor, AccountContact? contact = null)
    {
        if (string.IsNullOrWhiteSpace(address) || anchor.Window is null) return;
        _services.GetRequiredService<PersonHubPresenter>().Show(this, anchor, address, name, contact, _currentItem?.MailCopy?.AssignedAccount?.Id);
        _contactCardShown = true;
    }

    /// <summary>Closes the hub if this reader opened it and it is still on screen.</summary>
    private void CloseContactCard()
    {
        if (!_contactCardShown) return;
        _contactCardShown = false;
        _services.GetRequiredService<PersonHubPresenter>().Close(this);
    }
}

/// <summary>
/// To, Cc and Bcc rows of the reader's details card: a 44 pt label column and a wrapping list of recipient names,
/// each one a link to its contact card. A row shows at most <see cref="TokenLimit"/> recipients and a "{0} more" link
/// that expands it in place until the next message.
/// </summary>
internal sealed class MailRecipientRows : UIView
{
    public const int To = 0;
    public const int Cc = 1;
    public const int Bcc = 2;
    private const int TokenLimit = 8;

    private readonly Row[] _rows;

    private sealed class Row
    {
        public required UIView Container { get; init; }
        public required UILabel Label { get; init; }
        public required WinoFlowView Flow { get; init; }
        public AccountContactViewModel[] Contacts { get; set; } = [];
        public bool Expanded { get; set; }
    }

    public sealed record ContactInvokedArgs(string Name, string Address, UIView Anchor, AccountContact? Contact);

    public Func<string?, bool> IsOwnAddress { get; set; } = static _ => false;

    public MailRecipientRows()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        _rows = new Row[3];
        var stack = WinoLayout.VStack(12);
        stack.Alignment = UIStackViewAlignment.Fill;
        for (int index = 0; index < _rows.Length; index++)
        {
            var label = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText);
            label.WidthAnchor.ConstraintEqualTo((nfloat)44).Active = true;
            label.SetContentHuggingPriority(750, UILayoutConstraintAxis.Horizontal);
            label.SetContentCompressionResistancePriority(1000, UILayoutConstraintAxis.Horizontal);
            var flow = new WinoFlowView { Spacing = 4, LineSpacing = 0 };
            var container = new UIView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
            container.AddSubview(label);
            container.AddSubview(flow);
            NSLayoutConstraint.ActivateConstraints(
            [
                label.LeadingAnchor.ConstraintEqualTo(container.LeadingAnchor),
                label.TopAnchor.ConstraintEqualTo(container.TopAnchor, 3),
                label.BottomAnchor.ConstraintLessThanOrEqualTo(container.BottomAnchor),
                flow.LeadingAnchor.ConstraintEqualTo(label.TrailingAnchor, 12),
                flow.TrailingAnchor.ConstraintEqualTo(container.TrailingAnchor),
                flow.TopAnchor.ConstraintEqualTo(container.TopAnchor),
                flow.BottomAnchor.ConstraintEqualTo(container.BottomAnchor)
            ]);
            stack.AddArrangedSubview(container);
            _rows[index] = new Row { Container = container, Label = label, Flow = flow };
        }
        WinoLayout.Fill(stack, this);
        Hidden = true;
    }

    public event EventHandler<ContactInvokedArgs>? ContactInvoked;

    public event EventHandler<string>? CopyRequested;

    public void SetRecipients(int row, string label, IReadOnlyList<AccountContactViewModel> contacts)
    {
        var target = _rows[row];
        target.Label.Text = label;
        if (!SameContacts(target.Contacts, contacts))
        {
            target.Contacts = contacts.ToArray();
            Rebuild(target);
        }
        target.Container.Hidden = target.Contacts.Length == 0;
        Hidden = _rows.All(static candidate => candidate.Container.Hidden);
    }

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
        var views = new List<UIView>();
        var shown = row.Expanded ? row.Contacts : row.Contacts.Take(TokenLimit).ToArray();
        int hidden = row.Contacts.Length - shown.Length;
        for (int index = 0; index < shown.Length; index++)
            views.Add(Token(shown[index], index < shown.Length - 1 || hidden > 0));
        if (hidden > 0)
        {
            var more = new MailLinkButton(string.Format(Translator.MacOS_Reader_MoreRecipients, hidden), WinoStyle.Fixed(13, UIFontWeight.Medium));
            more.PrimaryActionTriggered += (_, _) =>
            {
                row.Expanded = true;
                Rebuild(row);
            };
            views.Add(more);
        }
        var previous = row.Flow.Subviews;
        row.Flow.SetItems(views);
        foreach (var old in previous) old.Dispose();
    }

    private MailLinkButton Token(AccountContactViewModel contact, bool separated)
    {
        var name = IsOwnAddress(contact.Address) ? Translator.AccountContactNameYou : contact.ShortDisplayName ?? string.Empty;
        var token = new MailLinkButton(separated ? $"{name}," : name, WinoStyle.Subheadline, WinoStyle.PrimaryText);
        WinoAccessibility.Label(token, contact.DisplayName);
        var displayName = contact.Name ?? string.Empty;
        var address = contact.Address ?? string.Empty;
        token.PrimaryActionTriggered += (_, _) => ContactInvoked?.Invoke(this, new ContactInvokedArgs(displayName, address, token, contact.SourceContact));
        if (address.Length > 0)
        {
            token.AddInteraction(new UIContextMenuInteraction(new MenuInteraction(() => UIMenu.Create(
            [
                UIAction.Create(Translator.MacOS_Reader_CopyAddress, WinoIcons.Image(WinoIconGlyph.Copy, 18), null, _ => CopyRequested?.Invoke(this, address))
            ]))));
        }
        return token;
    }

#if DEBUG
    public string Dump()
        => string.Join(" | ", _rows.Select(static row => $"{row.Label.Text} hidden={row.Container.Hidden} expanded={row.Expanded} count={row.Contacts.Length} tokens=[" +
            string.Join(", ", row.Flow.Subviews.OfType<MailLinkButton>().Select(static token => token.Text)) + "]"));
#endif

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ContactInvoked = null;
            CopyRequested = null;
        }
        base.Dispose(disposing);
    }
}

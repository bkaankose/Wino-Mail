using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Contacts;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.UIKit.Views.Contacts;

/// <summary>
/// Selecting several contacts (the table's own editing with multiple selection) and the vCard actions: Share hands the
/// card file to the system share sheet, Send starts a new message with it attached (Mac 8e3ebee76).
/// </summary>
public abstract partial class ContactsPageViewController
{
    /// <summary>True where the idiom's page shows a selection bar for several contacts.</summary>
    protected virtual bool SupportsSelection => false;

    protected bool IsSelecting => _table.Editing;

    /// <summary>The contacts selected while selecting, once each.</summary>
    protected IReadOnlyList<AccountContactViewModel> SelectedTargets => ViewModel.SelectedContacts.DistinctBy(contact => contact.Id).ToList();

    /// <summary>Selection mode started or ended; the page swaps its bars.</summary>
    protected virtual void SelectionModeChanged(bool selecting) { }

    /// <summary>The number of selected contacts changed while selecting.</summary>
    protected virtual void SelectionCountChanged() { }

    protected void SetSelecting(bool selecting, AccountContactViewModel? first = null)
    {
        if (_table.Editing == selecting) return;
        _table.AllowsMultipleSelectionDuringEditing = true;
        ViewModel.SelectedContacts.Clear();
        _restoringSelection = true;
        try
        {
            foreach (var path in _table.IndexPathsForSelectedRows ?? []) _table.DeselectRow(path, false);
            _table.SetEditing(selecting, true);
            if (selecting && first is not null && IndexPathOf(first) is { } firstPath)
            {
                _table.SelectRow(firstPath, false, UITableViewScrollPosition.None);
                ViewModel.SelectedContacts.Add(first);
            }
        }
        finally { _restoringSelection = false; }
        SelectionModeChanged(selecting);
        SelectionCountChanged();
    }

    private void SyncSelectionFromTable()
    {
        ViewModel.SelectedContacts.Clear();
        foreach (var path in _table.IndexPathsForSelectedRows ?? [])
            if (ContactAt(path) is { } contact) ViewModel.SelectedContacts.Add(contact);
        SelectionCountChanged();
    }

    private void RestoreEditingSelection()
    {
        var kept = SelectedTargets;
        ViewModel.SelectedContacts.Clear();
        foreach (var contact in kept)
        {
            if (IndexPathOf(contact) is not { } path) continue;
            _table.SelectRow(path, false, UITableViewScrollPosition.None);
            ViewModel.SelectedContacts.Add(contact);
        }
        SelectionCountChanged();
    }

    /// <summary>"vCard" with Share and Send for <paramref name="targets"/>.</summary>
    private UIMenu VCardMenu(IReadOnlyList<AccountContactViewModel> targets)
        => ModeBarItems.Submenu(Translator.ContactAction_VCard, WinoIconGlyph.ContactCard,
            ModeBarItems.Action(Translator.Buttons_Share, WinoIconGlyph.ArrowUpload, () => Observe(ShareVCardAsync(targets, null))),
            ModeBarItems.Action(Translator.Buttons_Send, WinoIconGlyph.Send, () => Observe(ViewModel.SendVCardAsync(targets))));

    /// <summary>The system share sheet with the contacts' card file, anchored to <paramref name="anchor"/> or the first contact's row on iPad.</summary>
    protected Task ShareVCardAsync(IReadOnlyList<AccountContactViewModel> targets, UIView? anchor)
        => targets.Count == 0 ? Task.CompletedTask : ViewModel.ShareVCardAsync(targets, card => PresentVCardAsync(card, targets[0], anchor));

    private async Task PresentVCardAsync(ContactVCardFile card, AccountContactViewModel first, UIView? anchor)
    {
        if (IsReleased) return;

        var folder = Path.Combine(Path.GetTempPath(), "wino-vcard");
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Path.GetFileName(card.FileName));
        await File.WriteAllTextAsync(path, card.Content);

        var sheet = new UIActivityViewController([NSUrl.FromFilename(path)], null);
        if (sheet.PopoverPresentationController is { } popover)
        {
            if (anchor is not null)
            {
                popover.SourceView = anchor;
                popover.SourceRect = anchor.Bounds;
            }
            else if (IndexPathOf(first) is { } row && _table.CellAt(row) is { } cell)
            {
                popover.SourceView = cell;
                popover.SourceRect = cell.Bounds;
            }
            else if (View is { } view)
            {
                popover.SourceView = view;
                popover.SourceRect = new CoreGraphics.CGRect(view.Bounds.GetMidX(), view.Bounds.GetMidY(), 1, 1);
            }
        }
        var presenter = (UIViewController)this;
        while (presenter.PresentedViewController is { IsBeingDismissed: false } presented) presenter = presented;
        presenter.PresentViewController(sheet, true, null);
    }
}

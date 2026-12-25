using Android.Content;
using Android.Views;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Contacts;

/// <summary>
/// Multi-select (the mail list's selection mode): Select in the overflow turns the search bar into the contextual bar,
/// a tap or long press toggles a contact, and the bar offers Send mail and the vCard actions for the selection.
/// </summary>
public sealed partial class ContactsFragment
{
    private const int MenuSelect = 5;
    private const int MenuSelectionSendMail = 20;
    private const int MenuSelectionVCard = 21;
    private const int MenuSelectionShare = 22;
    private const int MenuSelectionSend = 23;
    private const int VCardMenuId = 100;
    private const int NormalGroup = 0;
    private const int SelectionGroup = 1;

    private bool _selecting;

    private void StartSelection()
    {
        if (_selecting || ViewModel is not { } viewModel || _toolbar?.Menu is not { } menu || _toolbar.Context is not { } context) return;
        _selecting = true;
        viewModel.SelectedContacts.Clear();
        _searchBar?.BeginContextual(string.Empty, EndSelection);
        menu.SetGroupVisible(NormalGroup, false);
        var glyph = WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph);
        menu.Add(SelectionGroup, MenuSelectionSendMail, 0, Translator.ContactAction_SendMail)?
            .SetIcon(WinoIcons.Drawable(context, Core.Domain.Enums.WinoIconGlyph.Mail, glyph, WinoColors.PrimaryText(context)))?
            .SetShowAsAction(ShowAsAction.Always);
        if (menu.AddSubMenu(SelectionGroup, MenuSelectionVCard, 1, Translator.ContactAction_VCard) is { } vCard)
        {
            vCard.Item?.SetIcon(WinoIcons.Drawable(context, Core.Domain.Enums.WinoIconGlyph.ContactCard, glyph, WinoColors.PrimaryText(context)))?
                .SetShowAsAction(ShowAsAction.Always);
            vCard.Add(0, MenuSelectionShare, 0, Translator.Buttons_Share);
            vCard.Add(0, MenuSelectionSend, 1, Translator.Buttons_Send);
        }
        ShowContactsFab(false);
        _adapter?.SetChecked([]);
        UpdateSelection();
    }

    private void EndSelection()
    {
        if (!_selecting) return;
        _selecting = false;
        _searchBar?.EndContextual();
        if (_toolbar?.Menu is { } menu)
        {
            menu.RemoveItem(MenuSelectionSendMail);
            menu.RemoveItem(MenuSelectionVCard);
            menu.SetGroupVisible(NormalGroup, true);
            if (ViewModel is { } viewModel)
            {
                menu.FindItem(MenuNewList)?.SetVisible(viewModel.HasListDestinations);
                Extras.DailyBriefingToolbarAction.Update(_toolbar, MainApplication.Services?.GetService<Extras.AndroidDailyBriefingPresenter>());
            }
        }
        ShowContactsFab(true);
        _adapter?.SetChecked(null);
        ViewModel?.SelectedContacts.Clear();
    }

    private void ShowContactsFab(bool show)
    {
        if (View?.FindViewById(Resource.Id.contacts_fab) is not { } fab) return;
        fab.Visibility = show && Chrome?.NavigationPinned != true ? ViewStates.Visible : ViewStates.Gone;
    }

    private void ToggleSelected(AccountContactViewModel contact)
    {
        if (ViewModel is not { } viewModel) return;
        var existing = viewModel.SelectedContacts.FirstOrDefault(item => item.Id == contact.Id);
        if (existing is not null) viewModel.SelectedContacts.Remove(existing);
        else viewModel.SelectedContacts.Add(contact);
        _adapter?.SetChecked(viewModel.SelectedContacts.Select(item => item.Id));
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        if (!_selecting || ViewModel is not { } viewModel || _toolbar?.Menu is not { } menu) return;
        int count = viewModel.SelectedContacts.Count;
        _searchBar?.SetContextualTitle(string.Format(System.Globalization.CultureInfo.CurrentCulture, Translator.Android_MailList_SelectedCount, count));
        menu.FindItem(MenuSelectionSendMail)?.SetEnabled(viewModel.SelectedContacts.Any(item => item.CanSendMail));
        menu.FindItem(MenuSelectionVCard)?.SetEnabled(count > 0);
    }

    private void SelectionMenuClicked(int id)
    {
        if (ViewModel is not { } viewModel) return;
        var targets = viewModel.SelectedContacts.ToList();
        switch (id)
        {
            case MenuSelect:
                StartSelection();
                break;
            case MenuSelectionSendMail when targets.Count > 0:
                viewModel.ComposeToContacts(targets);
                EndSelection();
                break;
            case MenuSelectionShare when targets.Count > 0 && _toolbar?.Context is { } context:
                ShareVCard(context, targets);
                break;
            case MenuSelectionSend when targets.Count > 0:
                SendVCard(targets);
                EndSelection();
                break;
        }
    }

    private void ShareVCard(Context context, IReadOnlyList<AccountContactViewModel> targets)
    {
        if (ViewModel is not { } viewModel) return;
        PeopleViews.Observe(viewModel.ShareVCardAsync(targets, card =>
            AndroidShareSheet.ShareFileAsync(context, card.FileName, System.Text.Encoding.UTF8.GetBytes(card.Content), "text/x-vcard", Translator.ContactAction_VCard)), ReportError);
    }

    private void SendVCard(IReadOnlyList<AccountContactViewModel> targets)
    {
        if (ViewModel is not { } viewModel) return;
        PeopleViews.Observe(viewModel.SendVCardAsync(targets), ReportError);
    }
}

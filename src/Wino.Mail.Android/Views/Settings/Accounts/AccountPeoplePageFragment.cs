using Android.Views;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// The People app of an account (iOS AccountPeoplePageViewController, Windows AccountPeopleSettingsPage): the address
/// books the account provides and the contact categories. The source and the switch sit above, as on every app page.
/// </summary>
public sealed class AccountPeoplePageFragment : AccountAppPageFragment<AccountPeopleSettingsPageViewModel>
{
    private WinoSettingsGroup? _books;

    protected override void BuildAppSettings()
    {
        var vm = VM;
        _books = Group(Translator.Mobile_AccountPeople_AddressBooks);
        Add(_books);
        Bind.Collection(vm.AddressBooks, RebuildBooks);

        AddGroup(null, CommandCard(Translator.SettingsMailCategories_Title, Translator.SettingsMailCategories_Description, WinoIconGlyph.Tag, vm.EditCategoriesCommand));
    }

    private void RebuildBooks()
    {
        if (_books is null) return;
        _books.Clear();
        foreach (var book in VM.AddressBooks.ToList())
            _books.Add(new WinoSettingsCard(Ctx, book.Title, book.Detail, WinoIconGlyph.People));
        _books.Visibility = _books.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
    }
}

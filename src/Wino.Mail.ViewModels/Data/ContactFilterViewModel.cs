using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels.Data;

public enum ContactFilterKind
{
    All,
    Favorites,
    Account,
    AddressBook,
    List,
    Category,
    Directory,
    DirectoryGroup
}

/// <summary>
/// A single selectable entry in the contacts navigation pane: a filter, an account, an
/// address book, a list or a category. Produces the
/// <see cref="ContactQueryFilter"/> the contact list is loaded with, and for list entries
/// also accepts contacts dropped onto it.
/// </summary>
public partial class ContactFilterViewModel : MenuItemBase, IMenuItemDropTarget, IAccountNavigationMenuItem
{
    /// <summary>
    /// Supplied by <see cref="ContactsPageViewModel"/> so the item can service a drop
    /// without the view knowing which view model owns the operation.
    /// </summary>
    internal Func<ContactList, IReadOnlyList<Guid>, Task> DropHandler { get; set; }

    /// <summary>Raised when the rename or delete command is invoked on a list entry.</summary>
    internal Action<ContactFilterViewModel> RenameRequested { get; set; }

    internal Action<ContactFilterViewModel> DeleteRequested { get; set; }
    internal Func<ContactFilterViewModel, Task> NewCategoryRequested { get; set; }
    internal Func<Guid, Task> SynchronizeAccountRequested { get; set; }

    public ContactFilterKind Kind { get; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountName))]
    public partial string Name { get; set; }
    public string Glyph { get; init; }
    public Guid? AddressBookId { get; init; }
    public Guid? AccountId { get; init; }
    public MailAccount Account { get; private set; }
    public ContactList List { get; init; }
    public ContactAddressBook AddressBook { get; init; }
    public MailCategory Category { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnreadItemCount))]
    public partial int Count { get; set; }
    [ObservableProperty] public partial bool IsDraggingItemOver { get; set; }

    #region Account navigation presentation

    // Account entries are drawn by the shell's shared account row, so they read the
    // same as an account does in mail and tasks, including the Fix account button while
    // the account waits for a sign-in. The mail-only context actions stay hidden.

    public string AccountName => Name;
    public string AccountAddress => Account?.DisplayAddress ?? string.Empty;
    public int UnreadItemCount => Count;
    public bool IsSynchronizationProgressVisible => false;
    public bool IsProgressIndeterminate => false;
    public double SynchronizationProgressValue => 0;
    public bool IsAttentionRequired => HasAccountIcon && Account.RequiresAttention(WinoApplicationMode.Contacts);
    public bool SupportsMailAccountActions => false;
    public AccountDetailsTab AccountDetailsTab => global::Wino.Core.Domain.Models.Navigation.AccountDetailsTab.People;

    // A pending sign-in can only fail, so the row offers Fix instead of Sync.
    public bool SupportsAccountSynchronization => HasAccountIcon && Account.IsContactAccessGranted && !IsAttentionRequired;

    /// <summary>An account shows all of its contacts, so invoking it is a selection.</summary>
    public bool SelectsOnInvoked => true;

    /// <summary>Follows <see cref="MenuItemBase.IsEnabled"/>, so the editor disables account rows too.</summary>
    public bool IsNavigationEnabled => IsEnabled;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName == nameof(IsEnabled))
            OnPropertyChanged(nameof(IsNavigationEnabled));
    }

    public Task SynchronizeAccountAsync()
        => SupportsAccountSynchronization && SynchronizeAccountRequested is not null
            ? SynchronizeAccountRequested(Account.Id)
            : Task.CompletedTask;

    #endregion

    /// <summary>
    /// Takes the latest copy of the owning account, so a finished sign-in clears the Fix
    /// account button without rebuilding the pane.
    /// </summary>
    public void UpdateAccount(MailAccount account)
    {
        if (account is null || Account is null || account.Id != Account.Id)
            return;

        Account = account;
        Name = account.Name;
        OnPropertyChanged(nameof(Account));
        OnPropertyChanged(nameof(AccountAddress));
        OnPropertyChanged(nameof(IsAttentionRequired));
        OnPropertyChanged(nameof(SupportsAccountSynchronization));
    }

    public bool IsList => Kind == ContactFilterKind.List;
    public bool IsDirectory => Kind is ContactFilterKind.Directory or ContactFilterKind.DirectoryGroup;
    public Guid? DirectoryGroupId { get; init; }
    public bool IsCategory => Kind == ContactFilterKind.Category;
    public Guid? CategoryId => Category?.Id;
    public string CategoryColorHex => Category?.BackgroundColorHex;
    public bool CanManageRemoteAddressBook => AddressBook?.SourceKind == ContactSourceKind.CardDav && !AddressBook.IsReadOnly;
    public bool CanManageLocalAddressBook => AddressBook?.SourceKind == ContactSourceKind.Local;
    public bool CanRenameOrDelete => IsList || IsCategory || CanManageRemoteAddressBook || CanManageLocalAddressBook;

    /// <summary>The default local address book receives contacts saved without a chosen one, so it can only be renamed.</summary>
    public bool CanDelete => CanRenameOrDelete && !(CanManageLocalAddressBook && AddressBook.IsDefault);
    public bool HasAccountIcon => Kind == ContactFilterKind.Account && Account is not null;
    public Guid? ListId => List?.Id;

    private ContactFilterViewModel(ContactFilterKind kind) => Kind = kind;

    public static ContactFilterViewModel CreateAll(string name)
        => new(ContactFilterKind.All) { Name = name, Glyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.People) };

    public static ContactFilterViewModel CreateFavorites(string name)
        => new(ContactFilterKind.Favorites) { Name = name, Glyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.Star) };

    public static ContactFilterViewModel CreateAccount(MailAccount account)
        => new(ContactFilterKind.Account) { Name = account.Name, AccountId = account.Id, Account = account };

    public static ContactFilterViewModel CreateAddressBook(ContactAddressBook book, MailAccount account)
        => new(ContactFilterKind.AddressBook)
        {
            Name = string.IsNullOrWhiteSpace(book.DisplayName) ? account?.Name ?? AccountContactViewModel.SourceDisplayName(book.SourceKind) : book.DisplayName,
            Glyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.Library),
            AddressBookId = book.Id,
            AccountId = book.MailAccountId,
            AddressBook = book
        };

    public static ContactFilterViewModel CreateList(ContactList list)
        => new(ContactFilterKind.List) { Name = list.Name, Glyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.List), List = list };

    public static ContactFilterViewModel CreateCategory(MailCategory category)
        => new(ContactFilterKind.Category)
        {
            Name = category.Name,
            Glyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.Tag),
            AccountId = category.MailAccountId,
            Category = category
        };

    /// <summary>Wino Business: every colleague in the organization's directory, read-only and held in memory.</summary>
    public static ContactFilterViewModel CreateDirectory(string name, int count)
        => new(ContactFilterKind.Directory) { Name = name, Glyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.People), Count = count };

    /// <summary>Wino Business: the members of one organization group, read-only and held in memory.</summary>
    public static ContactFilterViewModel CreateDirectoryGroup(Guid groupId, string name, int count)
        => new(ContactFilterKind.DirectoryGroup) { Name = name, Glyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.List), DirectoryGroupId = groupId, Count = count };

    /// <summary>Takes the latest copy of the category, so an edit shows without rebuilding the pane.</summary>
    public void UpdateCategory(MailCategory category)
    {
        Category = category;
        Name = category.Name;
        OnPropertyChanged(nameof(Category));
        OnPropertyChanged(nameof(CategoryColorHex));
    }

    public ContactQueryFilter ToQueryFilter(string searchQuery) => Kind switch
    {
        ContactFilterKind.Category => new ContactQueryFilter(CategoryId: CategoryId, SearchQuery: searchQuery, ExcludeRootContacts: true),
        ContactFilterKind.Favorites => new ContactQueryFilter(FavoritesOnly: true, SearchQuery: searchQuery, ExcludeRootContacts: true),
        ContactFilterKind.Account => new ContactQueryFilter(AccountId: AccountId, SearchQuery: searchQuery, ExcludeRootContacts: true),
        ContactFilterKind.AddressBook => new ContactQueryFilter(AddressBookId: AddressBookId, SearchQuery: searchQuery, ExcludeRootContacts: true),
        ContactFilterKind.List => new ContactQueryFilter(ListId: ListId, SearchQuery: searchQuery, ExcludeRootContacts: true),
        _ => new ContactQueryFilter(SearchQuery: searchQuery, ExcludeRootContacts: true)
    };

    #region Drag and drop

    public bool CanAccept(IReadOnlyDictionary<string, object> dataProperties)
        => IsList &&
           DropHandler is not null &&
           TryGetPackage(dataProperties, out var package) &&
           package.ContactIds.Count > 0;

    public string GetDropCaption(IReadOnlyDictionary<string, object> dataProperties)
        => string.Format(Translator.ContactDrag_AddToListCaption, Name);

    public Task HandleDropAsync(IReadOnlyDictionary<string, object> dataProperties)
        => TryGetPackage(dataProperties, out var package) && DropHandler is not null
            ? DropHandler(List, package.ContactIds)
            : Task.CompletedTask;

    private static bool TryGetPackage(IReadOnlyDictionary<string, object> dataProperties, out ContactDragPackage package)
    {
        package = dataProperties.TryGetValue(ContactDragPackage.DataPropertyName, out var value)
            ? value as ContactDragPackage
            : null;

        return package is not null;
    }

    #endregion

    #region Commands

    private bool CanModifyList() => CanRenameOrDelete;

    [RelayCommand(CanExecute = nameof(CanModifyList))]
    private void RenameList() => RenameRequested?.Invoke(this);

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void DeleteList() => DeleteRequested?.Invoke(this);

    [RelayCommand]
    private Task NewCategory() => NewCategoryRequested?.Invoke(this) ?? Task.CompletedTask;

    #endregion
}

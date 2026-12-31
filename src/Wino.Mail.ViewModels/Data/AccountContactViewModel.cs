using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.ViewModels.Data;

public partial class AccountContactViewModel : ObservableObject, IMailItemDisplayInformation
{
    private readonly ContactNameDisplayFormat _displayFormat;
    private readonly ContactSortOrder _sortOrder;
    public ContactNameDisplayFormat DisplayFormat => _displayFormat;
    public ContactSortOrder SortOrder => _sortOrder;
    public AccountContact SourceContact { get; private set; }
    public string Address { get; set; }
    public string Name { get; set; }
    public Guid? ContactPictureFileId { get; set; }
    public bool IsRootContact { get; set; }
    public bool IsOverridden { get; set; }
    public Guid Id => SourceContact.Id;
    public string SecondaryValue => SourceContact.PrimaryEmailAddress ?? SourceContact.PrimaryPhoneNumber ?? string.Empty;
    public string PrimaryEmailAddress => SourceContact.PrimaryEmailAddress ?? string.Empty;
    public string PrimaryPhoneNumber => SourceContact.PrimaryPhoneNumber ?? string.Empty;

    /// <summary>"Email · phone", or whichever of the two is present.</summary>
    public string EmailAndPhone => string.Join(" · ", new[] { PrimaryEmailAddress, PrimaryPhoneNumber }
        .Where(value => !string.IsNullOrWhiteSpace(value)));

    /// <summary>What says most about the contact in one line: job and company, else the email address, else the phone number.</summary>
    public string Summary => string.IsNullOrWhiteSpace(JobTitleOrCompany) ? SecondaryValue : JobTitleOrCompany;

    public string SourceLabel { get; }

    /// <summary>False where every contact on screen comes from the same account, so naming it on each row says nothing.</summary>
    public bool IsSourceLabelVisible { get; init; } = true;

    /// <summary>The account by its own name, or the source for a contact without an account.</summary>
    public string AccountLabel { get; }

    /// <summary>The color the user gave the account. Empty when there is none.</summary>
    public string AccountLabelColorHex { get; init; } = string.Empty;

    /// <summary>The work address is the better hint next to a company, so its city comes first.</summary>
    public string City => (SourceContact.PostalAddresses ?? [])
        .Where(address => !string.IsNullOrWhiteSpace(address.City))
        .OrderByDescending(address => address.Kind == ContactPostalAddressKind.Business)
        .Select(address => address.City.Trim())
        .FirstOrDefault() ?? string.Empty;

    public string CompanyName => SourceContact.CompanyName ?? string.Empty;

    /// <summary>Second line below the company: the department, else the city. Empty without a company.</summary>
    public string CompanyDetail => string.IsNullOrWhiteSpace(CompanyName)
        ? string.Empty
        : string.IsNullOrWhiteSpace(SourceContact.Department) ? City : SourceContact.Department;

    /// <summary>Line below the name where the company has its own column.</summary>
    public string JobTitleOrCity => !string.IsNullOrWhiteSpace(SourceContact.JobTitle)
        ? SourceContact.JobTitle
        : string.IsNullOrWhiteSpace(CompanyName) ? City : string.Empty;

    /// <summary>Line below the name where the company has no column of its own.</summary>
    public string JobTitleCompanyOrCity => string.IsNullOrWhiteSpace(JobTitleOrCompany) ? City : JobTitleOrCompany;

    public string OtherEmailAddresses => string.Join(Environment.NewLine, GetOtherEmailAddresses());
    public string OtherEmailAddressesCountText => FormatHiddenCount(GetOtherEmailAddresses().Count);
    public string OtherPhoneNumbers => string.Join(Environment.NewLine, GetOtherPhoneNumbers());
    public string OtherPhoneNumbersCountText => FormatHiddenCount(GetOtherPhoneNumbers().Count);

    /// <summary>Categories that fit in a list row with columns.</summary>
    public MailCategory[] RowCategories => TakeCategories(2);
    public string RowHiddenCategoriesText => FormatHiddenCount((SourceContact.Categories?.Count ?? 0) - 2);

    /// <summary>Categories that fit in a narrow list row.</summary>
    public MailCategory[] NarrowRowCategories => TakeCategories(1);
    public string NarrowRowHiddenCategoriesText => FormatHiddenCount((SourceContact.Categories?.Count ?? 0) - 1);

    public string CategoryNames => string.Join(", ", (SourceContact.Categories ?? []).Select(category => category.Name));
    public bool IsEditable { get; }
    public bool CanEdit => IsEditable;
    public bool CanDelete => IsEditable;
    public bool CanSendMail => !string.IsNullOrWhiteSpace(SourceContact.PrimaryEmailAddress);
    public bool CanCall => !string.IsNullOrWhiteSpace(SourceContact.PrimaryPhoneNumber);
    public string FavoriteActionText => IsFavorite ? Translator.ContactAction_Unfavorite : Translator.ContactAction_Favorite;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread))]
    [NotifyPropertyChangedFor(nameof(UnreadCountText))]
    public partial int UnreadCount { get; set; }

    public bool HasUnread => UnreadCount > 0;
    public string UnreadCountText => UnreadCount > 9 ? "9+" : UnreadCount.ToString();

    /// <summary>
    /// Local-only favorite marker. Writes through to the underlying contact so that a
    /// toggle is reflected without reloading the page.
    /// </summary>
    public bool IsFavorite
    {
        get => SourceContact.IsFavorite;
        set
        {
            if (SourceContact.IsFavorite == value) return;
            SourceContact.IsFavorite = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FavoriteActionText));
        }
    }

    /// <summary>
    /// "Job title · Company", or whichever of the two is present.
    /// </summary>
    public string JobTitleOrCompany
        => string.Join(" · ", new[] { SourceContact.JobTitle, SourceContact.CompanyName }
            .Where(value => !string.IsNullOrWhiteSpace(value)));

    /// <summary>
    /// First name of the contact. Falls back to the first word of the display name,
    /// or to the local part of the address when no name is known.
    /// </summary>
    public string FirstName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(SourceContact.GivenName))
                return SourceContact.GivenName.Trim();

            var source = (string.IsNullOrWhiteSpace(Name) ? SourceContact.DisplayValue : Name)?.Trim();
            if (string.IsNullOrWhiteSpace(source))
                return string.Empty;

            var separatorIndex = source.IndexOfAny([' ', ',']);
            if (separatorIndex > 0)
                return source[..separatorIndex];

            var addressIndex = source.IndexOf('@');
            return addressIndex > 0 ? source[..addressIndex] : source;
        }
    }

    /// <summary>
    /// Alphabetical section key. Non-letters collapse into a single "#" section.
    /// </summary>
    public string InitialLetter
    {
        get
        {
            var source = GetSortValue(SourceContact, _sortOrder);
            if (string.IsNullOrWhiteSpace(source))
                source = SourceContact.DisplayValue;

            var first = source?.TrimStart().FirstOrDefault() ?? '#';
            return char.IsLetter(first) ? char.ToUpperInvariant(first).ToString() : "#";
        }
    }

    public AccountContactViewModel(AccountContact contact, string accountName = null, bool isAuthorized = true,
        ContactNameDisplayFormat displayFormat = ContactNameDisplayFormat.ProviderDisplayName,
        ContactSortOrder sortOrder = ContactSortOrder.ProviderDisplayName)
    {
        _displayFormat = displayFormat;
        _sortOrder = sortOrder;
        SourceContact = contact;
        Address = contact.Address;
        Name = GetDisplayName(contact, displayFormat);
        ContactPictureFileId = contact.ContactPictureFileId;
        IsRootContact = contact.IsRootContact;
        IsOverridden = contact.IsOverridden;
        var sourceName = SourceDisplayName(contact.SourceKind);
        AccountLabel = string.IsNullOrWhiteSpace(accountName) ? sourceName : accountName;
        SourceLabel = string.IsNullOrWhiteSpace(accountName) ? sourceName : $"{accountName} · {sourceName}";
        IsEditable = contact.SourceKind == ContactSourceKind.Local || isAuthorized;
    }

    /// <summary>The contact source as people read it ("CardDAV", not the enum's "CardDav").</summary>
    public static string SourceDisplayName(ContactSourceKind kind)
        => kind == ContactSourceKind.CardDav ? Translator.ProviderSelection_SourceCardDav : kind.ToString();

    /// <summary>Replaces the presentation snapshot and raises the dependent binding notifications.</summary>
    public void ApplySnapshot(AccountContact contact)
    {
        ArgumentNullException.ThrowIfNull(contact);

        SourceContact = contact;
        Address = contact.Address;
        Name = GetDisplayName(contact, _displayFormat);
        ContactPictureFileId = contact.ContactPictureFileId;
        IsRootContact = contact.IsRootContact;
        IsOverridden = contact.IsOverridden;

        OnPropertyChanged(nameof(SourceContact));
        OnPropertyChanged(nameof(Categories));
        OnPropertyChanged(nameof(HasCategories));
        OnPropertyChanged(nameof(Address));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(ContactPictureFileId));
        OnPropertyChanged(nameof(SecondaryValue));
        OnPropertyChanged(nameof(PrimaryEmailAddress));
        OnPropertyChanged(nameof(PrimaryPhoneNumber));
        OnPropertyChanged(nameof(EmailAndPhone));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(CanSendMail));
        OnPropertyChanged(nameof(CanCall));
        OnPropertyChanged(nameof(IsFavorite));
        OnPropertyChanged(nameof(FavoriteActionText));
        OnPropertyChanged(nameof(FirstName));
        OnPropertyChanged(nameof(JobTitleOrCompany));
        OnPropertyChanged(nameof(City));
        OnPropertyChanged(nameof(CompanyName));
        OnPropertyChanged(nameof(CompanyDetail));
        OnPropertyChanged(nameof(JobTitleOrCity));
        OnPropertyChanged(nameof(JobTitleCompanyOrCity));
        OnPropertyChanged(nameof(OtherEmailAddresses));
        OnPropertyChanged(nameof(OtherEmailAddressesCountText));
        OnPropertyChanged(nameof(OtherPhoneNumbers));
        OnPropertyChanged(nameof(OtherPhoneNumbersCountText));
        OnPropertyChanged(nameof(RowCategories));
        OnPropertyChanged(nameof(RowHiddenCategoriesText));
        OnPropertyChanged(nameof(NarrowRowCategories));
        OnPropertyChanged(nameof(NarrowRowHiddenCategoriesText));
        OnPropertyChanged(nameof(CategoryNames));
        OnPropertyChanged(nameof(InitialLetter));
        OnPropertyChanged(nameof(ShortDisplayName));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(SenderContact));
    }

    private List<string> GetOtherEmailAddresses()
        => GetOtherValues((SourceContact.EmailAddresses ?? []).Select(item => item.Address), PrimaryEmailAddress);

    private List<string> GetOtherPhoneNumbers()
        => GetOtherValues((SourceContact.PhoneNumbers ?? []).Select(item => item.Number), PrimaryPhoneNumber);

    private static List<string> GetOtherValues(IEnumerable<string> values, string primary)
        => values
            .Where(value => !string.IsNullOrWhiteSpace(value) && !string.Equals(value, primary, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private MailCategory[] TakeCategories(int count) => (SourceContact.Categories ?? []).Take(count).ToArray();

    private static string FormatHiddenCount(int count) => count > 0 ? $"+{count}" : string.Empty;

    private static string GetDisplayName(AccountContact contact, ContactNameDisplayFormat format)
    {
        var structured = format switch
        {
            ContactNameDisplayFormat.FirstNameFirst => string.Join(" ", new[] { contact.GivenName, contact.MiddleName, contact.Surname }.Where(value => !string.IsNullOrWhiteSpace(value))),
            ContactNameDisplayFormat.LastNameFirst => string.Join(" ", new[] { contact.Surname, contact.GivenName, contact.MiddleName }.Where(value => !string.IsNullOrWhiteSpace(value))),
            _ => contact.DisplayName
        };
        return string.IsNullOrWhiteSpace(structured) ? contact.DisplayValue : structured;
    }

    private static string GetSortValue(AccountContact contact, ContactSortOrder order)
        => order switch
        {
            ContactSortOrder.FirstName => contact.GivenName ?? contact.Surname ?? contact.SortKey,
            ContactSortOrder.LastName => contact.Surname ?? contact.GivenName ?? contact.SortKey,
            _ => contact.SortKey
        };

    /// <summary>
    /// Gets or sets whether the contact is the current account.
    /// </summary>
    public bool IsMe { get; set; }

    /// <summary>
    /// Gets or sets whether the ShortNameOrYOu should have semicolon.
    /// </summary>
    public bool IsSemicolon { get; set; } = true;

    /// <summary>
    /// Provides a short name of the contact followed by the separator.
    /// <see cref="ShortDisplayName"/> or "You &lt;address&gt;"
    /// </summary>
    public string ShortNameOrYou => ShortNameOrYouLabel + (IsSemicolon ? ";" : string.Empty);

    /// <summary>
    /// <see cref="ShortDisplayName"/>, or "You &lt;address&gt;" for the receiving account. The address is kept because a
    /// linked inbox, aliases and forwarding all deliver to "you" through different mailboxes.
    /// </summary>
    public string ShortNameOrYouLabel => !IsMe
        ? ShortDisplayName
        : string.IsNullOrWhiteSpace(Address)
            ? Translator.AccountContactNameYou
            : string.Format(Translator.AccountContactNameYouWithAddressFormat, Address.ToLowerInvariant());

    /// <summary>
    /// Short display name of the contact.
    /// Either Name or Address.
    /// </summary>
    public string ShortDisplayName => Address == Name || string.IsNullOrWhiteSpace(Name) ? Address?.ToLowerInvariant() ?? SourceContact.DisplayValue : Name;

    /// <summary>
    /// Display name of the contact in a format: Name <Address>.
    /// </summary>
    public string DisplayName => Address == Name || string.IsNullOrWhiteSpace(Name) ? Address?.ToLowerInvariant() ?? SourceContact.DisplayValue : string.IsNullOrWhiteSpace(Address) ? Name : $"{Name} <{Address.ToLowerInvariant()}>";

    [ObservableProperty]
    public partial bool ThumbnailUpdatedEvent { get; set; }

    // IMailItemDisplayInformation implementation for avatar-only rendering.
    public string Subject => string.Empty;
    public string FromName => Name ?? string.Empty;
    public string FromAddress => Address ?? string.Empty;
    public string PreviewText => string.Empty;
    public bool IsRead => true;
    public bool IsDraft => false;
    public bool IsLocalDraft => false;
    public bool IsDraftSyncFailed => false;
    public bool ShouldShowDraftSyncWarning => false;
    public string DraftSyncTooltip => string.Empty;
    public bool HasAttachments => false;
    public bool IsCalendarEvent => false;
    public bool IsFlagged => false;
    public DateTime CreationDate => default;
    public bool IsBusy => false;
    public bool IsThreadExpanded => false;
    public bool HasReadReceiptTracking => false;
    public bool IsReadReceiptAcknowledged => false;
    public string ReadReceiptDisplayText => string.Empty;
    public string AccountNickname => string.Empty;
    public string AccountColorHex => string.Empty;
    public AccountNicknamePosition AccountNicknamePosition => Wino.Core.Domain.Enums.AccountNicknamePosition.None;
    public ObservableCollection<MailCategory> Categories => new(SourceContact.Categories ?? []);
    public bool HasCategories => Categories.Count > 0;
    public AccountContact SenderContact => SourceContact;
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.MenuItems;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Wino Business: the organization's directory as read-only entries in People. They come from the in-memory
/// directory only; nothing is written to the contacts database.
/// </summary>
public partial class ContactsPageViewModel
{
    // Marks the transient contacts built from the directory; no address book has this id.
    private static readonly Guid DirectoryAddressBookId = new("8d3a0f6e-2b47-4f1c-9a52-6c7e1b0d4a93");

    private readonly IOrganizationDirectory _organizationDirectory;
    private readonly ContactFilterGroup _organizationFilterGroup;
    private ShellSectionHeaderMenuItem _organizationHeader;

    private string DirectoryOrganizationName => _organizationDirectory?.OrganizationName ?? string.Empty;

    private static bool IsDirectoryContact(AccountContact contact)
        => contact is not null && contact.MailAccountId == Guid.Empty && contact.AddressBookId == DirectoryAddressBookId;

    /// <summary>Builds the organization section: the whole directory, then each group with visible members.</summary>
    private void ReconcileOrganizationFilters()
    {
        var entries = _organizationDirectory?.Entries ?? Array.Empty<OrganizationDirectoryEntryDto>();
        var groups = _organizationDirectory?.Groups ?? Array.Empty<OrganizationDirectoryGroup>();
        var organizationName = DirectoryOrganizationName;

        if (entries.Count == 0 || string.IsNullOrWhiteSpace(organizationName))
        {
            _organizationFilterGroup.Clear();
            _organizationHeader = null;
            return;
        }

        if (_organizationHeader is null || !string.Equals(_organizationHeader.Title, organizationName, StringComparison.Ordinal))
            _organizationHeader = new ShellSectionHeaderMenuItem(organizationName);

        var directory = _organizationFilterGroup.FirstOrDefault(item => item.Kind == ContactFilterKind.Directory);
        if (directory is null)
        {
            directory = ContactFilterViewModel.CreateDirectory(Translator.Business_People_Directory, entries.Count);
            _organizationFilterGroup.Insert(0, directory);
        }
        else
        {
            directory.Count = entries.Count;
        }

        var desiredGroups = groups.Where(group => group.Members.Count > 0).ToList();
        for (var index = _organizationFilterGroup.Count - 1; index >= 0; index--)
        {
            var item = _organizationFilterGroup[index];
            if (item.Kind == ContactFilterKind.DirectoryGroup && desiredGroups.All(group => group.Id != item.DirectoryGroupId))
                _organizationFilterGroup.RemoveAt(index);
        }

        for (var targetIndex = 0; targetIndex < desiredGroups.Count; targetIndex++)
        {
            var group = desiredGroups[targetIndex];
            var existing = _organizationFilterGroup.FirstOrDefault(item => item.Kind == ContactFilterKind.DirectoryGroup && item.DirectoryGroupId == group.Id);
            if (existing is null)
            {
                existing = ContactFilterViewModel.CreateDirectoryGroup(group.Id, group.Name, group.Members.Count);
                _organizationFilterGroup.Insert(Math.Min(targetIndex + 1, _organizationFilterGroup.Count), existing);
            }
            else
            {
                existing.Name = group.Name;
                existing.Count = group.Members.Count;
                var currentIndex = _organizationFilterGroup.IndexOf(existing);
                if (currentIndex != targetIndex + 1)
                    _organizationFilterGroup.Move(currentIndex, Math.Min(targetIndex + 1, _organizationFilterGroup.Count - 1));
            }
        }
    }

    /// <summary>A page from the contacts database, or from the in-memory directory while a directory filter is selected.</summary>
    private Task<PagedContactsResult> GetContactsPageAsync(ContactQueryFilter filter, int offset, int pageSize)
    {
        if (SelectedFilter?.IsDirectory == true)
            return Task.FromResult(GetDirectoryPage(SelectedFilter, filter?.SearchQuery, offset, pageSize));

        return _contactService.GetContactsPageAsync(filter, offset, pageSize, _preferencesService?.ContactSortOrder ?? ContactSortOrder.ProviderDisplayName);
    }

    private PagedContactsResult GetDirectoryPage(ContactFilterViewModel selected, string searchQuery, int offset, int pageSize)
    {
        IEnumerable<OrganizationDirectoryEntryDto> source = selected.Kind == ContactFilterKind.DirectoryGroup
            ? (_organizationDirectory?.Groups ?? Array.Empty<OrganizationDirectoryGroup>()).FirstOrDefault(group => group.Id == selected.DirectoryGroupId)?.Members
              ?? Array.Empty<OrganizationDirectoryEntryDto>()
            : _organizationDirectory?.Entries ?? Array.Empty<OrganizationDirectoryEntryDto>();

        var query = searchQuery?.Trim();
        var matching = source
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Email))
            .Where(entry => string.IsNullOrEmpty(query)
                            || Contains(entry.DisplayName, query)
                            || Contains(entry.Email, query)
                            || Contains(entry.JobTitle, query)
                            || Contains(entry.Department, query))
            .OrderBy(entry => string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.Email : entry.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var organizationName = DirectoryOrganizationName;
        var page = matching
            .Skip(Math.Max(0, offset))
            .Take(Math.Max(1, pageSize))
            .Select(entry => ToDirectoryContact(entry, organizationName))
            .ToList();

        return new PagedContactsResult(page, matching.Count, offset + page.Count < matching.Count, offset, pageSize);
    }

    private static bool Contains(string value, string query)
        => !string.IsNullOrEmpty(value) && value.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    private static AccountContact ToDirectoryContact(OrganizationDirectoryEntryDto entry, string organizationName)
    {
        var name = string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.Email : entry.DisplayName.Trim();
        var contact = new AccountContact
        {
            Id = entry.Id,
            MailAccountId = Guid.Empty,
            AddressBookId = DirectoryAddressBookId,
            SourceKind = ContactSourceKind.Local,
            DisplayName = name,
            JobTitle = entry.JobTitle,
            Department = entry.Department,
            CompanyName = organizationName,
            SortKey = name,
            EmailAddresses =
            [
                new ContactEmailAddress
                {
                    ContactId = entry.Id,
                    Address = entry.Email,
                    NormalizedAddress = ContactEmailAddress.Normalize(entry.Email),
                    IsPrimary = true
                }
            ]
        };

        if (!string.IsNullOrWhiteSpace(entry.Phone))
        {
            contact.PhoneNumbers =
            [
                new ContactPhoneNumber { ContactId = entry.Id, Number = entry.Phone, Kind = ContactPhoneKind.Work, IsPrimary = true }
            ];
        }

        return contact;
    }

    private AccountContactViewModel CreateDirectoryContactViewModel(AccountContact contact)
        => new(
            contact,
            accountName: null,
            isAuthorized: false,
            _preferencesService?.ContactNameDisplayFormat ?? ContactNameDisplayFormat.ProviderDisplayName,
            _preferencesService?.ContactSortOrder ?? ContactSortOrder.ProviderDisplayName,
            isDirectoryEntry: true,
            sourceLabel: string.Format(Translator.Business_People_SourceLabel, DirectoryOrganizationName));

    /// <summary>
    /// Opens the contact editor prefilled from a directory entry. The user picks the address book and saves; the
    /// directory entry itself stays as it is.
    /// </summary>
    [RelayCommand]
    private async Task SaveDirectoryEntryAsync(AccountContactViewModel contact)
    {
        if (contact?.IsDirectoryEntry != true || contact.SourceContact is not { } source)
            return;

        var destinations = await _contactService.GetCreateDestinationsAsync();
        if (destinations.Count == 0)
        {
            await ExecuteUIThread(() => _dialogService.InfoBarMessage(
                Translator.FileActivation_ImportFailedTitle,
                Translator.FileActivation_NoContactDestinationMessage,
                InfoBarMessageType.Warning));
            return;
        }

        var copy = new AccountContact
        {
            DisplayName = source.DisplayName,
            JobTitle = source.JobTitle,
            Department = source.Department,
            CompanyName = source.CompanyName,
            EmailAddresses = source.EmailAddresses
                .Select(email => new ContactEmailAddress { Id = Guid.NewGuid(), Address = email.Address, NormalizedAddress = email.NormalizedAddress, IsPrimary = email.IsPrimary })
                .ToList(),
            PhoneNumbers = source.PhoneNumbers
                .Select(phone => new ContactPhoneNumber { Id = Guid.NewGuid(), Number = phone.Number, Kind = phone.Kind, IsPrimary = phone.IsPrimary })
                .ToList()
        };

        await ExecuteUIThread(() => _navigationService.Navigate(WinoPage.ContactEditPage,
            new ContactEditNavigationParameter(ImportDraft: new ContactImportDraft(copy))));
    }

    public async void Receive(OrganizationDirectoryChangedMessage message)
    {
        if (!_isPageActive)
            return;

        try
        {
            // BuildFiltersAsync can move the selection off a directory filter without reloading, so the
            // previous selection decides whether directory rows are still on screen.
            var wasDirectory = SelectedFilter?.IsDirectory == true;

            await BuildFiltersAsync();

            if (wasDirectory || SelectedFilter?.IsDirectory == true)
                await ReloadContactsAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Failed to apply the organization directory change to People.");
        }
    }
}

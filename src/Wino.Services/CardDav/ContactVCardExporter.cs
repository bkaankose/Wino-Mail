using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.CardDav;
using Wino.Core.Domain.Models.Contacts;

namespace Wino.Services.CardDav;

public sealed class ContactVCardExporter(
    IContactQueryService contactQueryService,
    IVCardCodec codec,
    IPictureStorageService pictureStorageService) : IContactVCardExporter
{
    private const string Version = "3.0";
    private const string FileExtension = ".vcf";
    private const string DefaultFileName = "contacts";

    public async Task<ContactVCardFile> ExportAsync(IEnumerable<Guid> contactIds)
    {
        ArgumentNullException.ThrowIfNull(contactIds);

        var content = new StringBuilder();
        var names = new List<string>();
        foreach (var contactId in contactIds.Distinct())
        {
            var contact = await contactQueryService.GetContactAsync(contactId).ConfigureAwait(false);
            if (contact is null)
                continue;

            content.Append(codec.Serialize(await CreateCardAsync(contact).ConfigureAwait(false)));
            names.Add(contact.DisplayValue);
        }

        return names.Count == 0 ? null : new ContactVCardFile(GetFileName(names), content.ToString());
    }

    private async Task<VCardDocument> CreateCardAsync(AccountContact contact)
    {
        foreach (var im in contact.ImAddresses)
        {
            // IMPP holds a URI, while Outlook and imported contacts keep the protocol apart from the address.
            if (!string.IsNullOrWhiteSpace(im.Address) && !im.Address.Contains(':') && Uri.CheckSchemeName(im.Protocol))
                im.Address = $"{im.Protocol.ToLowerInvariant()}:{im.Address.Trim()}";
        }

        var document = codec.Create(contact, Version, contact.Id.ToString("D"));

        // RFC 2426 requires FN and N on every card, also when the contact has no value for them.
        EnsureProperty(document, "FN", string.Empty);
        EnsureProperty(document, "N", ";;;;");

        if (!string.IsNullOrWhiteSpace(contact.OfficeLocation))
            EnsureProperty(document, "X-OFFICE-LOCATION", VCardCodec.EscapeText(contact.OfficeLocation.Trim()));

        WriteBirthdayWithoutYear(document, contact);

        if (contact.ContactPictureFileId is Guid pictureId &&
            pictureStorageService.GetPicturePath(PictureKind.Contact, pictureId) is { } picturePath)
        {
            codec.SetPhoto(document, await File.ReadAllBytesAsync(picturePath).ConfigureAwait(false));
        }

        return document;
    }

    /// <summary>vCard 3.0 has no date without a year. Apple's placeholder year keeps the value a valid date.</summary>
    private static void WriteBirthdayWithoutYear(VCardDocument document, AccountContact contact)
    {
        if (contact.BirthdayYear.HasValue || document.Properties.Find(property => property.Name == "BDAY") is not { } birthday)
            return;

        var omitYear = new VCardParameter { Name = "X-APPLE-OMIT-YEAR" };
        omitYear.Values.Add("1604");
        birthday.Parameters.Add(omitYear);
        birthday.Value = $"1604-{contact.BirthdayMonth:00}-{contact.BirthdayDay:00}";
    }

    private static void EnsureProperty(VCardDocument document, string name, string value)
    {
        if (!document.Properties.Exists(property => property.Name == name))
            document.Properties.Add(new VCardProperty { Name = name, Value = value });
    }

    private static string GetFileName(List<string> names)
    {
        var name = names.Count == 1 ? names[0]?.Replace('/', '_').Replace('\\', '_').Trim() : null;
        return AttachmentFileService.SanitizeFileName((string.IsNullOrEmpty(name) ? DefaultFileName : name) + FileExtension);
    }
}

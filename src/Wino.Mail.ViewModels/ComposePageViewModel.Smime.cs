#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using MimeKit;
using MimeKit.Cryptography;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.ViewModels;

/// <summary>S/MIME encryption: every To and Cc person and the sender can open the message.</summary>
public partial class ComposePageViewModel
{
    private async Task<bool> ValidateSmimeEncryptionAsync()
    {
        if (!IsSmimeEncryptionEnabled || !IsSmimeAvailable)
            return true;

        if (BCCItems.Count > 0)
        {
            await _dialogService.ShowMessageAsync(Translator.Smime_BccNotSupported, Translator.DialogMessage_ComposerValidationFailedTitle, WinoCustomMessageDialogIcon.Warning);
            return false;
        }

        var missing = ToItems.Concat(CCItems)
            .Select(static item => item.Address)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(address => !HasEncryptionCertificate(address))
            .ToList();

        if (missing.Count == 0)
            return true;

        await _dialogService.ShowMessageAsync(string.Format(Translator.Smime_MissingCertificates_Message, string.Join(", ", missing)),
            Translator.Smime_MissingCertificates_Title, WinoCustomMessageDialogIcon.Warning);
        return false;
    }

    private bool HasEncryptionCertificate(string address)
    {
        var owned = new List<X509Certificate2>();

        try
        {
            return FindEncryptionCertificate(address, owned) != null;
        }
        finally
        {
            foreach (var certificate in owned) certificate.Dispose();
        }
    }

    /// <summary>The certificates that were read are added to <paramref name="owned"/>; the caller disposes them after use.</summary>
    private X509Certificate2? FindEncryptionCertificate(string address, List<X509Certificate2> owned)
    {
        // The certificate services match an empty address with every certificate.
        if (string.IsNullOrWhiteSpace(address))
            return null;

        foreach (var purpose in (SmimeCertificatePurpose[])[SmimeCertificatePurpose.Personal, SmimeCertificatePurpose.Recipient])
        {
            var certificates = _smimeCertificateService.GetCertificates(purpose, address);
            owned.AddRange(certificates);

            // The search also matches a part of an address, so ann@ can find joann@; an exact address wins.
            if (certificates.Count > 0)
                return certificates
                    .OrderByDescending(certificate => string.Equals(certificate.GetNameInfo(X509NameType.EmailName, false), address, StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(static certificate => certificate.NotAfter)
                    .First();
        }

        return null;
    }

    private CmsRecipientCollection GetEncryptionRecipients(MimeMessage message, string senderAddress, List<X509Certificate2> owned)
    {
        var recipients = new CmsRecipientCollection();
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var address in message.To.Mailboxes.Concat(message.Cc.Mailboxes).Select(static mailbox => mailbox.Address))
        {
            var certificate = FindEncryptionCertificate(address, owned)
                ?? throw new InvalidOperationException(string.Format(Translator.Smime_MissingCertificates_Message, address));

            if (added.Add(certificate.Thumbprint))
                recipients.Add(new CmsRecipient(certificate));
        }

        // Without the sender's own certificate, the copy in the Sent folder cannot be opened.
        if (FindEncryptionCertificate(senderAddress, owned) is { } own && added.Add(own.Thumbprint))
            recipients.Add(new CmsRecipient(own));

        return recipients;
    }
}

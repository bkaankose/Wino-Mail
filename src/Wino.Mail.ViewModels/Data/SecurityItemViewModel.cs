#nullable enable
using System;
using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Security;

namespace Wino.Mail.ViewModels.Data;

/// <summary>One S/MIME certificate or OpenPGP key of the signature and encryption page.</summary>
public sealed partial class SecurityItemViewModel : ObservableObject
{
    /// <summary>How long before its end an item asks for attention.</summary>
    private static readonly TimeSpan ExpiryNotice = TimeSpan.FromDays(30);

    private SecurityItemViewModel(SecurityItemGroupViewModel group, string identifier)
    {
        Group = group;
        Identifier = identifier;
    }

    public SecurityItemGroupViewModel Group { get; }

    /// <summary>The thumbprint of a certificate or the fingerprint of a key, without spaces.</summary>
    public string Identifier { get; }

    public string DisplayIdentifier { get; private init; } = string.Empty;

    public string Name { get; private init; } = string.Empty;

    public string Address { get; private init; } = string.Empty;

    public string Issuer { get; private init; } = string.Empty;

    public string StartText { get; private init; } = string.Empty;

    public string ExpiresText { get; private init; } = string.Empty;

    public string Summary { get; private init; } = string.Empty;

    public string StatusText { get; private init; } = string.Empty;

    public StatusTone Tone { get; private init; }

    /// <summary>The certificate as it is exported, or empty for a key.</summary>
    public byte[] CertificateData { get; private init; } = [];

    public bool IsCertificate { get; private init; }

    public bool HasIssuer => Issuer.Length > 0;

    public bool HasAddress => Address.Length > 0;

    /// <summary>A certificate's private key is not exported; only an OpenPGP key of the user can be backed up here.</summary>
    public bool CanBackUp => !IsCertificate && Group.IsOwn;

    public string StartLabel => IsCertificate ? Translator.SecurityItems_ValidFrom : Translator.SecurityItems_Created;

    public string IdentifierLabel => IsCertificate ? Translator.SecurityItems_Thumbprint : Translator.SecurityItems_Fingerprint;

    public string ExportText => IsCertificate ? Translator.SecurityItems_ExportCertificate : Translator.SecurityItems_ExportPublicKey;

    public string CopyText => IsCertificate ? Translator.SecurityItems_CopyThumbprint : Translator.SecurityItems_CopyFingerprint;

    public string AutomationName => $"{Name}, {Address}, {StatusText}, {Summary}";

    public string MoreActionsName => string.Format(CultureInfo.CurrentCulture, Translator.SecurityItems_MoreActionsFor, Name);

    public ICommand ExportCommand => Group.ExportItemCommand;

    public ICommand BackUpCommand => Group.BackUpItemCommand;

    public ICommand CopyCommand => Group.CopyItemCommand;

    public ICommand RemoveCommand => Group.RemoveItemCommand;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    partial void OnIsSelectedChanged(bool value) => Group.OnSelectionChanged();

    public static SecurityItemViewModel FromCertificate(SecurityItemGroupViewModel group, X509Certificate2 certificate, DateTime now)
    {
        var simpleName = certificate.GetNameInfo(X509NameType.SimpleName, false);
        var address = certificate.GetNameInfo(X509NameType.EmailName, false);
        var issuer = certificate.GetNameInfo(X509NameType.SimpleName, true);
        var name = string.IsNullOrWhiteSpace(simpleName) ? certificate.Subject : simpleName;
        var expires = FormatDate(certificate.NotAfter);
        var expiry = GetExpirySummary(certificate.NotAfter <= now, expires);
        var (status, tone) = certificate.NotBefore > now
            ? (Translator.SecurityItems_Status_NotYetValid, StatusTone.Caution)
            : GetStatus(false, certificate.NotAfter, now);

        return new SecurityItemViewModel(group, certificate.Thumbprint)
        {
            IsCertificate = true,
            CertificateData = certificate.RawData,
            DisplayIdentifier = Group4(certificate.Thumbprint),
            Name = name,
            Address = address == name ? string.Empty : address,
            Issuer = string.IsNullOrWhiteSpace(issuer) ? certificate.Issuer : issuer,
            StartText = FormatDate(certificate.NotBefore),
            ExpiresText = expires,
            Summary = string.IsNullOrWhiteSpace(issuer) ? expiry : $"{issuer} · {expiry}",
            StatusText = status,
            Tone = tone
        };
    }

    public static SecurityItemViewModel FromKey(SecurityItemGroupViewModel group, OpenPgpKeyInfo key, DateTime now)
    {
        var (name, address) = SplitUserId(key);
        var (status, tone) = GetStatus(key.IsRevoked, key.ExpiresUtc?.ToLocalTime(), now);

        return new SecurityItemViewModel(group, key.Fingerprint)
        {
            DisplayIdentifier = key.DisplayFingerprint,
            Name = name,
            Address = address,
            StartText = FormatDate(key.CreatedUtc.ToLocalTime()),
            ExpiresText = key.ExpiresText,
            Summary = GetExpirySummary(key.IsExpired, key.ExpiresText),
            StatusText = status,
            Tone = tone
        };
    }

    private static (string Name, string Address) SplitUserId(OpenPgpKeyInfo key)
    {
        var name = key.DisplayName;
        var address = key.Addresses.Count > 0 ? key.Addresses[0] : string.Empty;
        var bracket = name.LastIndexOf('<');

        if (bracket > 0) name = name[..bracket].Trim();

        return string.Equals(name.Trim('<', '>'), address, StringComparison.OrdinalIgnoreCase) ? (address, string.Empty) : (name, address);
    }

    private static (string Text, StatusTone Tone) GetStatus(bool isRevoked, DateTime? expires, DateTime now)
    {
        if (isRevoked) return (Translator.SecurityItems_Status_Revoked, StatusTone.Critical);
        if (expires <= now) return (Translator.SecurityItems_Status_Expired, StatusTone.Critical);
        if (expires - now <= ExpiryNotice) return (Translator.SecurityItems_Status_ExpiresSoon, StatusTone.Caution);
        return (Translator.SecurityItems_Status_Valid, StatusTone.Success);
    }

    private static string GetExpirySummary(bool isExpired, string date)
        => string.Format(CultureInfo.CurrentCulture, isExpired ? Translator.SecurityItems_ExpiredOn : Translator.SecurityItems_ExpiresOn, date);

    private static string FormatDate(DateTime date) => date.ToString("d", CultureInfo.CurrentCulture);

    private static string Group4(string value) => new OpenPgpKeyInfo(value, [], [], default, null, false, false, false, false).DisplayFingerprint;
}

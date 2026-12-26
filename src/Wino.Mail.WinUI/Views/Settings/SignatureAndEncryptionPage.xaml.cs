using System.Linq;
using System.Security.Cryptography.X509Certificates;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Security;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class SignatureAndEncryptionPage : SignatureAndEncryptionPageAbstract
{
    public SignatureAndEncryptionPage()
    {
        InitializeComponent();
    }

    public static string GetKeyStatus(bool hasPrivateKey, bool isRevoked, string expiresText)
    {
        var kind = hasPrivateKey ? Translator.OpenPgp_Settings_YourKey : Translator.OpenPgp_Settings_ContactKey;
        return $"{kind} · {(isRevoked ? Translator.OpenPgp_Settings_Revoked : string.Format(Translator.OpenPgp_Settings_Expires, expiresText))}";
    }

    private void ExportOpenPgpPublicKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: OpenPgpKeyInfo key })
            ViewModel.ExportOpenPgpPublicKeyCommand.Execute(key);
    }

    private void ExportOpenPgpPrivateKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: OpenPgpKeyInfo key })
            ViewModel.ExportOpenPgpPrivateKeyCommand.Execute(key);
    }

    private void RemoveOpenPgpKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: OpenPgpKeyInfo key })
            ViewModel.RemoveOpenPgpKeyCommand.Execute(key);
    }

    private void PersonalCertList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var item in e.RemovedItems.OfType<X509Certificate2>())
        {
            ViewModel.SelectedPersonalCertificates.Remove(item);
        }

        ViewModel.SelectedPersonalCertificates.AddRange(e.AddedItems.OfType<X509Certificate2>());
    }

    private void RecipientCertList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var item in e.RemovedItems.OfType<X509Certificate2>())
        {
            ViewModel.SelectedRecipientCertificates.Remove(item);
        }

        ViewModel.SelectedRecipientCertificates.AddRange(e.AddedItems.OfType<X509Certificate2>());
    }
}

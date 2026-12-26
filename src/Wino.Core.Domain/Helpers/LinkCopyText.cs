#nullable enable
using System;

namespace Wino.Core.Domain.Helpers;

/// <summary>What a "copy" command on a link puts on the clipboard: the bare address of a mailto: link, else the link.</summary>
public static class LinkCopyText
{
    private const string MailToScheme = "mailto:";

    public static bool IsMailAddress(string? url) => MailAddressOf(url) is not null;

    public static string For(string url) => MailAddressOf(url) ?? url;

    private static string? MailAddressOf(string? url)
    {
        if (url is null || !url.StartsWith(MailToScheme, StringComparison.OrdinalIgnoreCase))
            return null;

        var addresses = url[MailToScheme.Length..];
        var query = addresses.IndexOf('?');
        if (query >= 0)
            addresses = addresses[..query];

        try
        {
            addresses = Uri.UnescapeDataString(addresses);
        }
        catch (UriFormatException)
        {
            // A malformed escape: the address is copied as written.
        }

        addresses = addresses.Trim();
        return addresses.Length == 0 ? null : addresses;
    }
}

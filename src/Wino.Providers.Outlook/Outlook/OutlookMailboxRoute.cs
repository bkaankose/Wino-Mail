using System;
using Microsoft.Kiota.Abstractions;

namespace Wino.Providers.Outlook.Outlook;

/// <summary>
/// Sends a request built from the <c>Me</c> request builders to another mailbox the signed-in user can open, as
/// <c>/users/{address}/...</c>. An id from another mailbox never works through <c>/me</c>, so every mail and mail
/// folder request of a shared mailbox goes through here.
/// </summary>
public static class OutlookMailboxRoute
{
    public const string UserIdParameter = "user%2Did";

    private const string MeTemplatePrefix = "{+baseurl}/me/";
    private const string UserTemplatePrefix = "{+baseurl}/users/{" + UserIdParameter + "}/";

    /// <summary>
    /// Rewrites <paramref name="request"/> to target the mailbox at <paramref name="mailboxAddress"/>. A null or empty
    /// address leaves the request untouched, and a request already routed to the same mailbox is returned as it is.
    /// </summary>
    /// <exception cref="ArgumentException">The request was not built from a <c>Me</c> request builder.</exception>
    /// <exception cref="InvalidOperationException">The request already targets another mailbox.</exception>
    public static RequestInformation ToMailbox(RequestInformation request, string mailboxAddress)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(mailboxAddress))
            return request;

        var address = mailboxAddress.Trim();
        var template = request.UrlTemplate;

        if (template != null && template.StartsWith(UserTemplatePrefix, StringComparison.Ordinal))
        {
            if (request.PathParameters.TryGetValue(UserIdParameter, out var routedAddress)
                && string.Equals(routedAddress as string, address, StringComparison.OrdinalIgnoreCase))
            {
                return request;
            }

            throw new InvalidOperationException("The request already targets another mailbox.");
        }

        if (template == null || !template.StartsWith(MeTemplatePrefix, StringComparison.Ordinal))
            throw new ArgumentException("Only requests built from the Me request builders can be sent to another mailbox.", nameof(request));

        request.UrlTemplate = string.Concat(UserTemplatePrefix, template.AsSpan(MeTemplatePrefix.Length));
        request.PathParameters[UserIdParameter] = address;

        return request;
    }

    /// <summary>Whether <paramref name="request"/> targets a mailbox other than the signed-in user's own.</summary>
    public static bool TargetsOtherMailbox(RequestInformation request)
    {
        if (request == null)
            return false;

        if (request.UrlTemplate?.StartsWith(UserTemplatePrefix, StringComparison.Ordinal) == true)
            return true;

        return request.PathParameters.TryGetValue("request-raw-url", out var rawUrl)
               && rawUrl is string url
               && url.Contains("/users/", StringComparison.OrdinalIgnoreCase);
    }
}

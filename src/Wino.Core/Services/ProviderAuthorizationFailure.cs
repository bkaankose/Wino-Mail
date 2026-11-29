using System;
using System.Net;
using System.Net.Http;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Exceptions;
using Wino.Services.Interfaces;

namespace Wino.Core.Services;

/// <summary>Tells whether a provider call failed because an opt-in permission is missing or no longer valid.</summary>
internal static class ProviderAuthorizationFailure
{
    public static bool Is(IMailProviderRegistry providers, MailAccount account, Exception exception)
        => exception is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
            or AuthenticationAttentionException
           || providers.Find(account.ProviderType)?.IsAuthorizationFailure(exception) == true;
}

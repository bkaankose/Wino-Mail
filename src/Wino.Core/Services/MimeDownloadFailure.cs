#nullable enable
using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using MailKit;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Exceptions;
using Wino.Services.Interfaces;

namespace Wino.Core.Services;

/// <summary>Sorts a failed MIME download into a failure of the connection and a failure of the message.</summary>
internal static class MimeDownloadFailure
{
    /// <summary>Whether the server refused the account's sign-in, password or token.</summary>
    public static bool IsAuthenticationFailure(IMailProviderRegistry providers, MailAccount account, Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is MailKit.Security.AuthenticationException or Wino.Core.Domain.Exceptions.AuthenticationException or AccountAttentionRequiredException
                || ProviderAuthorizationFailure.Is(providers, account, current))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Whether the download failed before the server could answer about the message: no route, name resolution,
    /// a dropped socket, a timeout, or an HTTP request that never got a status. Such a failure says nothing about
    /// the message itself.
    /// </summary>
    public static bool IsConnectionFailure(Exception exception, CancellationToken cancellationToken)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            switch (current)
            {
                case SocketException:
                case TimeoutException:
                case IOException:
                case ServiceNotConnectedException:
                case HttpRequestException { StatusCode: null }:
                    return true;
                case OperationCanceledException when !cancellationToken.IsCancellationRequested:
                    return true;
                case AggregateException aggregate:
                    foreach (var inner in aggregate.InnerExceptions)
                    {
                        if (IsConnectionFailure(inner, cancellationToken))
                            return true;
                    }

                    return false;
            }
        }

        return false;
    }
}

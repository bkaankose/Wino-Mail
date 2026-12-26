using System;
using System.IO;
using Wino.Core.Domain.Interfaces;

namespace Wino.Core.Domain.Models.Authentication;

public static class AuthenticationTokenStorePaths
{
    public const string OutlookTokenCacheFileName = "OutlookCache.bin";
    public const string GmailTokenStoreFolderName = "WinoMailGmailTokenStore";

    public static string GetOutlookTokenCachePath(IApplicationConfiguration configuration)
        => Path.Combine(GetLocalStatePath(configuration), OutlookTokenCacheFileName);

    public static string GetGmailTokenStorePath(IApplicationConfiguration configuration)
        => Path.Combine(GetLocalStatePath(configuration), GmailTokenStoreFolderName);

    public static string GetGmailTokenPath(IApplicationConfiguration configuration, Guid accountId)
        => Path.Combine(GetGmailTokenStorePath(configuration), $"{accountId:N}.json");

    private static string GetLocalStatePath(IApplicationConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (string.IsNullOrWhiteSpace(configuration.ApplicationDataFolderPath))
            throw new InvalidOperationException("The application LocalState path is not initialized.");

        return configuration.ApplicationDataFolderPath;
    }
}
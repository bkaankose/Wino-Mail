#nullable enable
using System;
using System.IO;
using Wino.Core.Domain.Interfaces;

namespace Wino.Core.Domain.Models.AdvancedSearch;

/// <summary>Where the MIME store keeps a message: one folder per account and file id, the message as mail.eml.</summary>
public static class MimeStoragePaths
{
    public const string MessageFileName = "mail.eml";

    public static string GetAccountDirectory(IApplicationConfiguration configuration, Guid accountId)
        => Path.Combine(configuration.MimeStorageFolderPath, accountId.ToString());

    public static string GetMessageDirectory(IApplicationConfiguration configuration, Guid accountId, Guid fileId)
        => Path.Combine(configuration.MimeStorageFolderPath, accountId.ToString(), fileId.ToString());

    public static string GetMessagePath(IApplicationConfiguration configuration, Guid accountId, Guid fileId)
        => Path.Combine(GetMessageDirectory(configuration, accountId, fileId), MessageFileName);
}

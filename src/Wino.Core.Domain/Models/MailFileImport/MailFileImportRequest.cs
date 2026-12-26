#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.MailFileImport;

/// <param name="FolderIds">The folders of the file to import. A child folder is imported only when it is listed itself.</param>
/// <param name="RootFolderName">The folder of the account that receives the folders of the file.</param>
public sealed record MailFileImportRequest(string FilePath, IReadOnlyCollection<uint> FolderIds, Guid AccountId, string RootFolderName);

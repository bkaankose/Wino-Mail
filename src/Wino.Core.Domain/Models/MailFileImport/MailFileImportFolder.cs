#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.MailFileImport;

/// <summary>A folder of a mail file, with the mail that is directly in it.</summary>
/// <param name="OldestMailUtc">The received time of the oldest mail in the folder; null when it has none.</param>
public sealed record MailFileImportFolder(
    uint Id,
    string Name,
    int MailCount,
    DateTime? OldestMailUtc,
    bool IsDeletedItems,
    IReadOnlyList<MailFileImportFolder> Children);

#nullable enable
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.MailFileImport;

/// <summary>What a mail file holds.</summary>
/// <param name="OtherItemCount">Contacts, appointments, tasks and notes, which are not imported.</param>
public sealed record MailFileImportContent(string FilePath, IReadOnlyList<MailFileImportFolder> Folders, int OtherItemCount);

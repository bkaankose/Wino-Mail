#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Models.AdvancedSearch;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Read-only access to the mail identity in the main database for a component that keeps its own store (Advanced
/// Search): which MIME files exist, which accounts exist, and which mail copies a MIME file has. Every call opens its
/// own read-only connection, so it can run on any thread and never waits for the app's connection. It never writes.
/// </summary>
public interface IMainDatabaseMailReader
{
    /// <summary>The full path of the main database file, for a read-only ATTACH.</summary>
    string DatabasePath { get; }

    bool DatabaseExists { get; }

    /// <summary>Every message the main database knows, one entry per account and MIME file id, newest first.</summary>
    IReadOnlyList<StoredMailFile> ListMailFiles();

    IReadOnlySet<Guid> ListAccountIds();

    /// <summary>The unique ids of the mail copies of the given MIME files, limited to the folders when any are given.</summary>
    IReadOnlyDictionary<(Guid AccountId, Guid FileId), IReadOnlyList<Guid>> ResolveCopies(IReadOnlyList<(Guid AccountId, Guid FileId)> files, IReadOnlyCollection<Guid> folderIds);
}

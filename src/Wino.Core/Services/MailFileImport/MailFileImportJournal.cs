#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Wino.Core.Services.MailFileImport;

/// <summary>
/// Remembers which messages of a mail file an account already stored, so an import that was cancelled or cut off
/// continues instead of storing the same mail twice. There is one file for each
/// receiving folder, so an import into a new folder starts over.
/// </summary>
internal sealed class MailFileImportJournal : IDisposable
{
    private readonly HashSet<uint> _stored = [];
    private readonly StreamWriter _writer;

    private MailFileImportJournal(StreamWriter writer) => _writer = writer;

    public static MailFileImportJournal Open(string folderPath, string storeKey, Guid accountId, Guid rootFolderId)
    {
        Directory.CreateDirectory(folderPath);

        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{storeKey}|{accountId:N}|{rootFolderId:N}")).AsSpan(0, 16));
        var path = Path.Combine(folderPath, name + ".txt");

        var stored = File.Exists(path) ? File.ReadAllLines(path) : [];
        var journal = new MailFileImportJournal(new StreamWriter(path, append: true) { AutoFlush = true });

        foreach (var line in stored)
        {
            if (line.Length == 8 && uint.TryParse(line, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var nodeId))
                journal._stored.Add(nodeId);
        }

        // A cut-off last line must not merge with the next one.
        if (stored.Length > 0)
            journal._writer.WriteLine();

        return journal;
    }

    public bool Contains(uint nodeId) => _stored.Contains(nodeId);

    public void Add(uint nodeId)
    {
        if (_stored.Add(nodeId))
            _writer.WriteLine(nodeId.ToString("X8", CultureInfo.InvariantCulture));
    }

    public void Dispose() => _writer.Dispose();
}

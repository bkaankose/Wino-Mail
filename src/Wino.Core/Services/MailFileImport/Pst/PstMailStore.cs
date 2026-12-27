#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>A message as its folder lists it.</summary>
internal readonly record struct PstMessageEntry(uint NodeId, DateTime? ReceivedUtc);

internal sealed class PstFolder
{
    public required uint NodeId { get; init; }

    public required string Name { get; set; }

    /// <summary>The mail of the folder. Contacts, appointments, tasks and notes are left out.</summary>
    public required IReadOnlyList<PstMessageEntry> Messages { get; init; }

    /// <summary>The items of the folder that are no mail.</summary>
    public required int OtherItemCount { get; init; }

    public required IReadOnlyList<PstFolder> Children { get; init; }
}

/// <summary>The messaging layer of a PST or OST file (MS-PST 2.4): the folder tree, and one message as MIME.</summary>
internal sealed class PstMailStore : IDisposable
{
    private const int MaxFolderDepth = 64;
    private const int MessagesPerFolderForEncoding = 5;
    private const int MaxMessagesForEncoding = 100;

    private static readonly string[] MailClasses = ["IPM.Note", "IPM.Schedule", "IPM.Post", "IPM.Recall", "IPM.Outlook.Recall", "REPORT"];

    private readonly PstFile _file;

    private PstMailStore(PstFile file, string? recordKey)
    {
        _file = file;
        RecordKey = recordKey;
    }

    /// <summary>The unique key Outlook gave the store when it made the file. A copy of the file keeps it.</summary>
    public string? RecordKey { get; }

    public static PstMailStore Open(string path)
    {
        // Outlook may still have the file open.
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.RandomAccess);

        try
        {
            var file = new PstFile(stream);
            var store = file.FindNode(PstNodeId.MessageStore) ?? throw new PstFormatException("The file has no message store.");
            var key = PstPropertyContext.Read(file, store).GetBytes(PstPropertyId.RecordKey);

            return new PstMailStore(file, key is { Length: > 0 } ? Convert.ToHexString(key) : null);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public IReadOnlyList<PstFolder> ReadFolders(CancellationToken cancellationToken)
    {
        var folders = ReadChildren(FindRootNodeId(), [], 0, cancellationToken);

        // An ANSI file does not say which code page its folder names use; its messages do.
        if (!_file.IsUnicode && FindMessageEncoding(folders, cancellationToken) is { } encoding)
            ReadNames(folders, encoding);

        return folders;
    }

    /// <summary>The message as MIME with its read and flagged state.</summary>
    public PstMessage ReadMessage(uint nodeId)
    {
        var node = _file.FindNode(nodeId) ?? throw new PstFormatException("A message is missing.");
        return new PstMessageReader(_file).Read(node);
    }

    public void Dispose() => _file.Dispose();

    /// <summary>The Deleted Items folder of the store, when it has one.</summary>
    public uint? DeletedItemsNodeId => ReadFolderEntryId(PstPropertyId.WastebasketEntryId);

    /// <summary>The folder above the ones the user sees ("Top of Outlook data file").</summary>
    private uint FindRootNodeId() => ReadFolderEntryId(PstPropertyId.IpmSubTreeEntryId) ?? PstNodeId.RootFolder;

    private uint? ReadFolderEntryId(ushort propertyId)
    {
        // ENTRYID (MS-PST 2.4.3.2): four flag bytes, the store's id, then the node id.
        if (_file.FindNode(PstNodeId.MessageStore) is not { } store
            || PstPropertyContext.Read(_file, store).GetBytes(propertyId) is not { Length: >= 24 } entryId)
            return null;

        var nodeId = BinaryPrimitives.ReadUInt32LittleEndian(entryId.AsSpan(20));
        return PstNodeId.GetType(nodeId) == PstNodeId.TypeFolder && _file.FindNode(nodeId) != null ? nodeId : null;
    }

    private List<PstFolder> ReadChildren(uint parentNodeId, HashSet<uint> visited, int depth, CancellationToken cancellationToken)
    {
        var folders = new List<PstFolder>();

        if (depth > MaxFolderDepth || _file.FindNode(PstNodeId.WithType(parentNodeId, PstNodeId.TypeHierarchyTable)) is not { } hierarchy)
            return folders;

        foreach (var (nodeId, _) in PstTableContext.Read(_file, hierarchy))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Search folders have another node type; their mail is in the real folders.
            if (PstNodeId.GetType(nodeId) != PstNodeId.TypeFolder || !visited.Add(nodeId) || _file.FindNode(nodeId) is not { } node)
                continue;

            var (messages, otherItemCount) = ReadMessages(nodeId);

            folders.Add(new PstFolder
            {
                NodeId = nodeId,
                Name = ReadName(node, PstText.DefaultEncoding),
                Messages = messages,
                OtherItemCount = otherItemCount,
                Children = ReadChildren(nodeId, visited, depth + 1, cancellationToken)
            });
        }

        return folders;
    }

    private string ReadName(PstNode folder, Encoding encoding)
    {
        var properties = PstPropertyContext.Read(_file, folder);
        properties.TextEncoding = encoding;

        return properties.GetString(PstPropertyId.DisplayName) is { } name && !string.IsNullOrWhiteSpace(name) ? name.Trim() : "?";
    }

    private void ReadNames(IReadOnlyList<PstFolder> folders, Encoding encoding)
    {
        foreach (var folder in folders)
        {
            if (_file.FindNode(folder.NodeId) is { } node)
                folder.Name = ReadName(node, encoding);

            ReadNames(folder.Children, encoding);
        }
    }

    /// <summary>The code page most of the first messages of the folders were written with.</summary>
    private Encoding? FindMessageEncoding(IReadOnlyList<PstFolder> folders, CancellationToken cancellationToken)
    {
        var codePages = new List<int>();

        foreach (var entry in Flatten(folders).SelectMany(folder => folder.Messages.Take(MessagesPerFolderForEncoding)).Take(MaxMessagesForEncoding))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (_file.FindNode(entry.NodeId) is { } node
                    && PstPropertyContext.Read(_file, node).GetInteger(PstPropertyId.MessageCodepage) is { } codePage)
                    codePages.Add(codePage);
            }
            catch (PstFormatException)
            {
                // A damaged message says nothing about the others.
            }
        }

        return codePages.GroupBy(codePage => codePage)
            .OrderByDescending(group => group.Count())
            .Select(group => PstText.GetEncoding(group.Key))
            .FirstOrDefault(encoding => encoding != null);
    }

    private static IEnumerable<PstFolder> Flatten(IReadOnlyList<PstFolder> folders)
        => folders.SelectMany(folder => Flatten(folder.Children).Prepend(folder));

    private (List<PstMessageEntry> Messages, int OtherItemCount) ReadMessages(uint folderNodeId)
    {
        var messages = new List<PstMessageEntry>();
        var otherItemCount = 0;

        if (_file.FindNode(PstNodeId.WithType(folderNodeId, PstNodeId.TypeContentsTable)) is not { } contents)
            return (messages, 0);

        foreach (var (nodeId, values) in PstTableContext.Read(_file, contents))
        {
            if (PstNodeId.GetType(nodeId) != PstNodeId.TypeMessage)
                continue;

            if (IsMail(values.GetString(PstPropertyId.MessageClass)))
                messages.Add(new PstMessageEntry(nodeId, values.GetTimeUtc(PstPropertyId.MessageDeliveryTime) ?? values.GetTimeUtc(PstPropertyId.ClientSubmitTime)));
            else
                otherItemCount++;
        }

        return (messages, otherItemCount);
    }

    // An item without a class is a message (MS-OXCMSG 2.2.1.3).
    private static bool IsMail(string? messageClass)
        => string.IsNullOrEmpty(messageClass)
           || MailClasses.Any(mailClass => messageClass.StartsWith(mailClass, StringComparison.OrdinalIgnoreCase)
                                           && (messageClass.Length == mailClass.Length || messageClass[mailClass.Length] == '.'));
}

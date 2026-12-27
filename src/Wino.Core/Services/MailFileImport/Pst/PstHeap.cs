#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>
/// The heap inside a node and the B-tree inside a heap (MS-PST 2.3.1 and 2.3.2). Property and table contexts keep
/// their items here; an item that does not fit is a subnode of the node.
/// </summary>
internal sealed class PstHeap
{
    private const byte HeapSignature = 0xEC;
    private const byte TreeSignature = 0xB5;
    private const int MaxTreeDepth = 16;

    private readonly PstFile _file;
    private readonly List<byte[]> _blocks;
    private readonly ulong _subnodeBlockId;
    private Dictionary<uint, PstNode>? _subnodes;

    public PstHeap(PstFile file, PstNode node)
    {
        _file = file;
        _blocks = file.ReadBlocks(node.DataBlockId);
        _subnodeBlockId = node.SubnodeBlockId;

        if (_blocks.Count == 0 || _blocks[0].Length < 12 || _blocks[0][2] != HeapSignature)
            throw new PstFormatException("A heap is damaged.");

        ClientSignature = _blocks[0][3];
        RootItemId = BinaryPrimitives.ReadUInt32LittleEndian(_blocks[0].AsSpan(4));
    }

    public byte ClientSignature { get; }

    public uint RootItemId { get; }

    public Dictionary<uint, PstNode> Subnodes => _subnodes ??= _file.ReadSubnodes(_subnodeBlockId);

    /// <summary>An item of the heap. Empty for the id 0, which means "no data".</summary>
    public ReadOnlySpan<byte> GetItem(uint itemId)
    {
        if (itemId == 0)
            return default;

        var index = (int)(_file.HasLargePages ? (itemId >> 5) & 0x3FFF : (itemId >> 5) & 0x7FF);
        var blockIndex = (int)(_file.HasLargePages ? itemId >> 19 : itemId >> 16);

        if (index == 0 || blockIndex >= _blocks.Count)
            throw new PstFormatException("A heap item does not exist.");

        ReadOnlySpan<byte> block = _blocks[blockIndex];
        var map = BinaryPrimitives.ReadUInt16LittleEndian(block);

        if (map + 4 > block.Length || index > BinaryPrimitives.ReadUInt16LittleEndian(block[map..]) || map + 4 + index * 2 + 2 > block.Length)
            throw new PstFormatException("A heap item does not exist.");

        var start = BinaryPrimitives.ReadUInt16LittleEndian(block[(map + 4 + (index - 1) * 2)..]);
        var end = BinaryPrimitives.ReadUInt16LittleEndian(block[(map + 4 + index * 2)..]);

        if (end < start || end > block.Length)
            throw new PstFormatException("A heap item is damaged.");

        return block[start..end];
    }

    /// <summary>The data of an id that names a heap item or, when its type bits are set, a subnode.</summary>
    public byte[] GetData(uint id)
    {
        if (id == 0)
            return [];

        if (PstNodeId.GetType(id) == 0)
            return GetItem(id).ToArray();

        return Subnodes.TryGetValue(id, out var subnode)
            ? _file.ReadData(subnode.DataBlockId)
            : throw new PstFormatException("A subnode is missing.");
    }

    /// <summary>The same as <see cref="GetData"/>, as the blocks of the subnode.</summary>
    public List<byte[]> GetDataBlocks(uint id)
    {
        if (id == 0)
            return [];

        if (PstNodeId.GetType(id) == 0)
            return [GetItem(id).ToArray()];

        return Subnodes.TryGetValue(id, out var subnode)
            ? _file.ReadBlocks(subnode.DataBlockId)
            : throw new PstFormatException("A subnode is missing.");
    }

    /// <summary>Every record of a B-tree on this heap, key and value in one array.</summary>
    public List<byte[]> ReadTree(uint headerItemId, int keySize, int valueSize)
    {
        var header = GetItem(headerItemId);
        if (header.Length < 8 || header[0] != TreeSignature || header[1] != keySize || header[2] != valueSize)
            throw new PstFormatException("A heap tree is damaged.");

        var records = new List<byte[]>();
        CollectRecords(BinaryPrimitives.ReadUInt32LittleEndian(header[4..]), header[3], keySize, valueSize, records);
        return records;
    }

    private void CollectRecords(uint itemId, int level, int keySize, int valueSize, List<byte[]> records)
    {
        if (level > MaxTreeDepth)
            throw new PstFormatException("A heap tree is too deep.");

        var item = GetItem(itemId);
        var recordSize = keySize + (level == 0 ? valueSize : 4);

        for (var offset = 0; offset + recordSize <= item.Length; offset += recordSize)
        {
            if (level == 0)
                records.Add(item.Slice(offset, recordSize).ToArray());
            else
                CollectRecords(BinaryPrimitives.ReadUInt32LittleEndian(item[(offset + keySize)..]), level - 1, keySize, valueSize, records);
        }
    }
}

#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>
/// The node database layer of a PST or OST file (MS-PST 2.2): finds nodes and blocks through the two B-trees and
/// returns decoded block data. Reads the ANSI format (Outlook 97 to 2002), the Unicode format, and the Unicode format
/// with 4 KB pages that Outlook 2013 and newer use for OST files. The file is only read. Not thread-safe.
/// </summary>
internal sealed class PstFile : IDisposable
{
    private const int MaxCachedPages = 2048;
    private const int MaxTreeDepth = 32;
    private const int MaxNodeSize = 1 << 30;

    private readonly Stream _stream;
    private readonly bool _isUnicode;
    private readonly bool _hasLargePages;
    private readonly byte _encoding;
    private readonly long _nodeTreeOffset;
    private readonly long _blockTreeOffset;
    private readonly Dictionary<long, Page> _pages = new();

    private readonly record struct Page(byte[] Data, int EntryCount, int EntrySize, int Level);

    private readonly record struct BlockLocation(long Offset, int StoredSize, int Size);

    public PstFile(Stream stream)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));

        var header = new byte[564];
        _stream.Position = 0;
        var read = _stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);

        if (read < header.Length || !header.AsSpan(0, 4).SequenceEqual("!BDN"u8))
            throw new PstFormatException("The file has no PST header.");

        var version = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(10));

        // 14 and 15 are ANSI, 23 is Unicode, 36 is Unicode with 4 KB pages.
        _isUnicode = version >= 20;
        _hasLargePages = version >= 36;

        if (_isUnicode)
        {
            _nodeTreeOffset = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(224));
            _blockTreeOffset = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(240));
            _encoding = header[513];
        }
        else
        {
            _nodeTreeOffset = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(188));
            _blockTreeOffset = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(196));
            _encoding = header[461];
        }

        if (_encoding is not (PstBlockEncoding.None or PstBlockEncoding.Permute or PstBlockEncoding.Cyclic))
            throw new PstFormatException($"The file uses the unsupported encoding {_encoding}.");
    }

    /// <summary>OST files with 4 KB pages address the items of a heap differently.</summary>
    public bool HasLargePages => _hasLargePages;

    public bool IsUnicode => _isUnicode;

    public PstNode? FindNode(uint nodeId)
    {
        var entry = FindLeafEntry(_nodeTreeOffset, nodeId, isNodeTree: true);
        return entry.IsEmpty ? null : ReadNodeEntry(entry);
    }

    /// <summary>The data of a node as the blocks it is stored in; tables need the block boundaries.</summary>
    public List<byte[]> ReadBlocks(ulong blockId)
    {
        var blocks = new List<byte[]>();
        long total = 0;

        if (blockId != 0)
            CollectBlocks(blockId, blocks, ref total, 0);

        return blocks;
    }

    public byte[] ReadData(ulong blockId)
    {
        var blocks = ReadBlocks(blockId);
        if (blocks.Count == 0)
            return [];
        if (blocks.Count == 1)
            return blocks[0];

        var size = 0;
        foreach (var block in blocks)
            size += block.Length;

        var data = new byte[size];
        var position = 0;

        foreach (var block in blocks)
        {
            block.CopyTo(data, position);
            position += block.Length;
        }

        return data;
    }

    public Dictionary<uint, PstNode> ReadSubnodes(ulong blockId)
    {
        var subnodes = new Dictionary<uint, PstNode>();

        if (blockId != 0)
            CollectSubnodes(blockId, subnodes, 0);

        return subnodes;
    }

    public void Dispose() => _stream.Dispose();

    private void CollectBlocks(ulong blockId, List<byte[]> blocks, ref long total, int depth)
    {
        if (depth > 3)
            throw new PstFormatException("The data tree is too deep.");

        var data = ReadBlock(blockId);

        if (!IsInternal(blockId))
        {
            total += data.Length;
            if (total > MaxNodeSize)
                throw new PstFormatException("An item is larger than 1 GB.");

            blocks.Add(data);
            return;
        }

        // XBLOCK and XXBLOCK (MS-PST 2.2.2.8.3.2): a list of the blocks below.
        if (data.Length < 8 || data[0] != 0x01)
            throw new PstFormatException("A data tree block is damaged.");

        var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2));
        var idSize = _isUnicode ? 8 : 4;

        for (var i = 0; i < count; i++)
            CollectBlocks(ReadId(Slice(data, 8 + i * idSize, idSize)), blocks, ref total, depth + 1);
    }

    private void CollectSubnodes(ulong blockId, Dictionary<uint, PstNode> subnodes, int depth)
    {
        if (depth > 3)
            throw new PstFormatException("The subnode tree is too deep.");

        // SLBLOCK and SIBLOCK (MS-PST 2.2.2.8.3.3).
        var data = ReadBlock(blockId);
        if (data.Length < 4 || data[0] != 0x02)
            throw new PstFormatException("A subnode block is damaged.");

        var isLeaf = data[1] == 0;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2));
        var idSize = _isUnicode ? 8 : 4;
        var start = _isUnicode ? 8 : 4;
        var entrySize = isLeaf ? idSize * 3 : idSize * 2;

        for (var i = 0; i < count; i++)
        {
            var entry = Slice(data, start + i * entrySize, entrySize);
            var target = ReadId(entry[idSize..]);

            if (!isLeaf)
            {
                CollectSubnodes(target, subnodes, depth + 1);
                continue;
            }

            var nodeId = BinaryPrimitives.ReadUInt32LittleEndian(entry);
            subnodes[nodeId] = new PstNode(nodeId, target, ReadId(entry[(idSize * 2)..]), 0);
        }
    }

    private byte[] ReadBlock(ulong blockId)
    {
        var location = FindBlock(blockId) ?? throw new PstFormatException("A data block is missing.");

        var data = new byte[location.StoredSize];
        ReadAt(location.Offset, data);

        if (location.StoredSize != location.Size)
            data = Inflate(data, location.Size);

        if (!IsInternal(blockId))
            PstBlockEncoding.Decode(_encoding, data, blockId);

        return data;
    }

    private static byte[] Inflate(byte[] stored, int size)
    {
        var data = new byte[size];

        try
        {
            using var inflater = new ZLibStream(new MemoryStream(stored), CompressionMode.Decompress);
            inflater.ReadExactly(data);
            return data;
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new PstFormatException("A compressed data block is damaged.", ex);
        }
    }

    private BlockLocation? FindBlock(ulong blockId)
    {
        var entry = FindLeafEntry(_blockTreeOffset, WithoutReservedBit(blockId), isNodeTree: false);
        if (entry.IsEmpty)
            return null;

        if (!_isUnicode)
        {
            int size = BinaryPrimitives.ReadUInt16LittleEndian(entry[8..]);
            return new BlockLocation(BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]), size, size);
        }

        var offset = BinaryPrimitives.ReadInt64LittleEndian(entry[8..]);
        int storedSize = BinaryPrimitives.ReadUInt16LittleEndian(entry[16..]);

        return new BlockLocation(offset, storedSize, _hasLargePages ? BinaryPrimitives.ReadUInt16LittleEndian(entry[18..]) : storedSize);
    }

    private ReadOnlySpan<byte> FindLeafEntry(long pageOffset, ulong key, bool isNodeTree)
    {
        for (var depth = 0; depth < MaxTreeDepth; depth++)
        {
            var page = ReadPage(pageOffset);

            // The last entry whose key is not greater than the wanted one.
            int low = 0, high = page.EntryCount - 1, found = -1;
            while (low <= high)
            {
                var middle = (low + high) / 2;

                if (ReadKey(page.Data.AsSpan(middle * page.EntrySize), isNodeTree) <= key)
                {
                    found = middle;
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            if (found < 0)
                return default;

            var entry = page.Data.AsSpan(found * page.EntrySize, page.EntrySize);

            if (page.Level == 0)
                return ReadKey(entry, isNodeTree) == key ? entry : default;

            pageOffset = ReadChildOffset(entry);
        }

        throw new PstFormatException("A B-tree is too deep.");
    }

    private ulong ReadKey(ReadOnlySpan<byte> entry, bool isNodeTree)
        => isNodeTree ? BinaryPrimitives.ReadUInt32LittleEndian(entry) : WithoutReservedBit(ReadId(entry));

    // BTENTRY (MS-PST 2.2.2.7.7.2): the key, then the reference (block id and file offset) of the child page.
    private long ReadChildOffset(ReadOnlySpan<byte> entry)
        => _isUnicode ? BinaryPrimitives.ReadInt64LittleEndian(entry[16..]) : BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);

    private PstNode ReadNodeEntry(ReadOnlySpan<byte> entry)
        => _isUnicode
            ? new PstNode(BinaryPrimitives.ReadUInt32LittleEndian(entry), ReadId(entry[8..]), ReadId(entry[16..]), BinaryPrimitives.ReadUInt32LittleEndian(entry[24..]))
            : new PstNode(BinaryPrimitives.ReadUInt32LittleEndian(entry), ReadId(entry[4..]), ReadId(entry[8..]), BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]));

    private Page ReadPage(long offset)
    {
        if (_pages.TryGetValue(offset, out var cached))
            return cached;

        var data = new byte[_hasLargePages ? 4096 : 512];
        ReadAt(offset, data);

        // BTPAGE (MS-PST 2.2.2.7.7.1): the entries, then their count, their size and the level of the page.
        Page page;
        int capacity;

        if (_hasLargePages)
        {
            capacity = 4056;
            page = new Page(data, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4056)), data[4060], data[4061]);
        }
        else
        {
            capacity = _isUnicode ? 488 : 496;
            page = new Page(data, data[capacity], data[capacity + 2], data[capacity + 3]);
        }

        if (page.EntryCount > 0 && page.EntrySize < (_isUnicode ? 24 : 12) || page.EntryCount * page.EntrySize > capacity)
            throw new PstFormatException("A B-tree page is damaged.");

        if (_pages.Count >= MaxCachedPages)
            _pages.Clear();

        _pages[offset] = page;
        return page;
    }

    private void ReadAt(long offset, byte[] buffer)
    {
        if (offset <= 0 || offset > _stream.Length - buffer.Length)
            throw new PstFormatException("The file points to data after its end; it is damaged or not complete.");

        _stream.Position = offset;
        _stream.ReadExactly(buffer);
    }

    private ulong ReadId(ReadOnlySpan<byte> data)
        => _isUnicode ? BinaryPrimitives.ReadUInt64LittleEndian(data) : BinaryPrimitives.ReadUInt32LittleEndian(data);

    private static ReadOnlySpan<byte> Slice(byte[] data, int start, int length)
        => start + length <= data.Length ? data.AsSpan(start, length) : throw new PstFormatException("A block list is damaged.");

    private static bool IsInternal(ulong blockId) => (blockId & 0x2) != 0;

    private static ulong WithoutReservedBit(ulong blockId) => blockId & ~1UL;
}

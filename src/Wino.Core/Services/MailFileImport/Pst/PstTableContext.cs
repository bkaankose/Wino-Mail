#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>Reads the rows of a table context (MS-PST 2.3.4). The id of a row is the node id of the item it describes.</summary>
internal static class PstTableContext
{
    private const byte Signature = 0x7C;

    private readonly record struct Column(ushort Type, ushort Id, int Offset, int Size, int Bit);

    public static List<(uint RowId, PstPropertyBag Values)> Read(PstFile file, PstNode node)
    {
        var rows = new List<(uint, PstPropertyBag)>();

        var heap = new PstHeap(file, node);
        var info = heap.GetItem(heap.RootItemId);

        if (heap.ClientSignature != Signature || info.Length < 22 || info[0] != Signature)
            throw new PstFormatException("A table is damaged.");

        int columnCount = info[1];
        int bitmapOffset = BinaryPrimitives.ReadUInt16LittleEndian(info[6..]);
        int rowSize = BinaryPrimitives.ReadUInt16LittleEndian(info[8..]);
        var rowIndexId = BinaryPrimitives.ReadUInt32LittleEndian(info[10..]);
        var rowsId = BinaryPrimitives.ReadUInt32LittleEndian(info[14..]);

        if (info.Length < 22 + columnCount * 8 || rowSize < 4 || bitmapOffset > rowSize)
            throw new PstFormatException("A table is damaged.");

        if (rowsId == 0)
            return rows;

        var columns = new Column[columnCount];
        for (var i = 0; i < columnCount; i++)
        {
            var description = info.Slice(22 + i * 8, 8);
            columns[i] = new Column(
                BinaryPrimitives.ReadUInt16LittleEndian(description),
                BinaryPrimitives.ReadUInt16LittleEndian(description[2..]),
                BinaryPrimitives.ReadUInt16LittleEndian(description[4..]),
                description[6],
                description[7]);
        }

        // A row never spans two blocks, so the row number is resolved block by block.
        var blocks = heap.GetDataBlocks(rowsId);
        var rowsPerBlock = blocks.Count == 0 ? 0 : blocks[0].Length / rowSize;
        if (rowsPerBlock == 0)
            return rows;

        // The matrix keeps deleted rows; only the row index says which ones are in use.
        foreach (var record in heap.ReadTree(rowIndexId, 4, file.IsUnicode ? 4 : 2))
        {
            var rowId = BinaryPrimitives.ReadUInt32LittleEndian(record);
            var number = file.IsUnicode ? BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(4)) : BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(4));
            var blockIndex = number / rowsPerBlock;
            var start = number % rowsPerBlock * rowSize;

            if (number < 0 || blockIndex >= blocks.Count || start + rowSize > blocks[blockIndex].Length)
                throw new PstFormatException("A table row is missing.");

            rows.Add((rowId, ReadRow(heap, columns, blocks[blockIndex].AsMemory(start, rowSize), bitmapOffset)));
        }

        return rows;
    }

    private static PstPropertyBag ReadRow(PstHeap heap, Column[] columns, ReadOnlyMemory<byte> row, int bitmapOffset)
    {
        var bag = new PstPropertyBag();

        foreach (var column in columns)
        {
            var bitmapByte = bitmapOffset + column.Bit / 8;

            if (bitmapByte >= row.Length
                || column.Offset + column.Size > row.Length
                || (row.Span[bitmapByte] & (0x80 >> (column.Bit % 8))) == 0)
            {
                continue;
            }

            var cell = row.Slice(column.Offset, column.Size);

            bag.Add(column.Id, column.Type, PstValueType.GetFixedSize(column.Type) is > 0 || column.Size != 4
                ? cell.ToArray
                : () => heap.GetData(BinaryPrimitives.ReadUInt32LittleEndian(cell.Span)));
        }

        return bag;
    }
}

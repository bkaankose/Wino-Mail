#nullable enable
using System;
using System.Buffers.Binary;

namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>Reads the property context of a node (MS-PST 2.3.3). Values are read from the file when they are asked for.</summary>
internal static class PstPropertyContext
{
    private const byte Signature = 0xBC;

    public static PstPropertyBag Read(PstFile file, PstNode node)
    {
        var heap = new PstHeap(file, node);
        if (heap.ClientSignature != Signature)
            throw new PstFormatException("An item has no properties.");

        var bag = new PstPropertyBag();

        foreach (var record in heap.ReadTree(heap.RootItemId, 2, 6))
        {
            var type = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(2));
            var value = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(4));

            bag.Add(
                BinaryPrimitives.ReadUInt16LittleEndian(record),
                type,
                PstValueType.GetFixedSize(type) is > 0 and <= 4 ? () => record[4..8] : () => heap.GetData(value));
        }

        return bag;
    }
}

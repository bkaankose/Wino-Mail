#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>The properties of one item or one table row, with their raw values.</summary>
internal sealed class PstPropertyBag
{
    private const ushort TypeInteger16 = 0x0002;
    private const ushort TypeInteger32 = 0x0003;
    private const ushort TypeBoolean = 0x000B;
    private const ushort TypeObject = 0x000D;
    private const ushort TypeString8 = 0x001E;
    private const ushort TypeString = 0x001F;
    private const ushort TypeTime = 0x0040;

    private readonly Dictionary<ushort, (ushort Type, Func<byte[]> Read)> _values = new();

    public void Add(ushort id, ushort type, Func<byte[]> read) => _values[id] = (type, read);

    /// <summary>The code page of 8-bit text. ANSI files have it on the message, not on its recipients and attachments.</summary>
    public Encoding TextEncoding { get; set; } = PstText.DefaultEncoding;

    public bool Contains(ushort id) => _values.ContainsKey(id);

    public byte[]? GetBytes(ushort id) => _values.TryGetValue(id, out var value) ? value.Read() : null;

    public int? GetInteger(ushort id)
    {
        if (!_values.TryGetValue(id, out var value))
            return null;

        var data = value.Read();

        return value.Type switch
        {
            TypeInteger16 when data.Length >= 2 => BinaryPrimitives.ReadInt16LittleEndian(data),
            TypeInteger32 when data.Length >= 4 => BinaryPrimitives.ReadInt32LittleEndian(data),
            _ => null
        };
    }

    public bool GetBoolean(ushort id)
        => _values.TryGetValue(id, out var value) && value.Type == TypeBoolean && value.Read() is [not 0, ..];

    public DateTime? GetTimeUtc(ushort id)
    {
        if (!_values.TryGetValue(id, out var value) || value.Type != TypeTime)
            return null;

        var data = value.Read();
        if (data.Length < 8)
            return null;

        var ticks = BinaryPrimitives.ReadInt64LittleEndian(data);

        // Outlook writes the year 4501 for "no date".
        if (ticks <= 0 || ticks > DateTime.MaxValue.ToFileTimeUtc())
            return null;

        var time = DateTime.FromFileTimeUtc(ticks);
        return time.Year is > 1970 and < 4500 ? time : null;
    }

    public string? GetString(ushort id)
    {
        if (!_values.TryGetValue(id, out var value) || value.Type is not (TypeString or TypeString8))
            return null;

        var data = value.Read();
        var text = value.Type == TypeString ? Encoding.Unicode.GetString(data) : TextEncoding.GetString(data);

        return text.TrimEnd('\0');
    }

    /// <summary>The subnode that holds an embedded object, or null when the property is no object.</summary>
    public uint? GetObjectNodeId(ushort id)
        => _values.TryGetValue(id, out var value) && value.Type == TypeObject && value.Read() is { Length: >= 4 } data
            ? BinaryPrimitives.ReadUInt32LittleEndian(data)
            : null;

    public bool IsText(ushort id) => _values.TryGetValue(id, out var value) && value.Type is TypeString or TypeString8;
}

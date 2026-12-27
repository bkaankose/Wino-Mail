#nullable enable
namespace Wino.Core.Services.MailFileImport.Pst;

internal static class PstValueType
{
    /// <summary>The size of a fixed-size property type (MS-OXCDATA 2.11.1), or 0 for a type of variable size.</summary>
    public static int GetFixedSize(ushort type) => type switch
    {
        0x000B => 1,
        0x0002 => 2,
        0x0003 or 0x0004 or 0x000A => 4,
        0x0005 or 0x0006 or 0x0007 or 0x0014 or 0x0040 => 8,
        _ => 0
    };
}

#nullable enable
namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>Node identifiers of MS-PST 2.2.2.1: the low five bits are the type, the rest is the index.</summary>
internal static class PstNodeId
{
    public const uint TypeMask = 0x1F;
    public const uint TypeFolder = 0x02;
    public const uint TypeMessage = 0x04;
    public const uint TypeAttachment = 0x05;
    public const uint TypeHierarchyTable = 0x0D;
    public const uint TypeContentsTable = 0x0E;

    public const uint MessageStore = 0x21;
    public const uint RootFolder = 0x122;
    public const uint AttachmentTable = 0x671;
    public const uint RecipientTable = 0x692;

    public static uint GetType(uint nodeId) => nodeId & TypeMask;

    public static uint WithType(uint nodeId, uint type) => (nodeId & ~TypeMask) | type;
}

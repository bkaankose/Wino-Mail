#nullable enable
namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>The property identifiers (MS-OXPROPS) the mail import reads.</summary>
internal static class PstPropertyId
{
    public const ushort MessageClass = 0x001A;
    public const ushort Importance = 0x0017;
    public const ushort Subject = 0x0037;
    public const ushort ClientSubmitTime = 0x0039;
    public const ushort SentRepresentingName = 0x0042;
    public const ushort SentRepresentingAddressType = 0x0064;
    public const ushort SentRepresentingEmailAddress = 0x0065;
    public const ushort TransportMessageHeaders = 0x007D;
    public const ushort RecipientType = 0x0C15;
    public const ushort SenderName = 0x0C1A;
    public const ushort SenderAddressType = 0x0C1E;
    public const ushort SenderEmailAddress = 0x0C1F;
    public const ushort MessageDeliveryTime = 0x0E06;
    public const ushort MessageFlags = 0x0E07;
    public const ushort Body = 0x1000;
    public const ushort RtfCompressed = 0x1009;
    public const ushort Html = 0x1013;
    public const ushort InternetMessageId = 0x1035;
    public const ushort InternetReferences = 0x1039;
    public const ushort InReplyToId = 0x1042;
    public const ushort FlagStatus = 0x1090;
    public const ushort DisplayName = 0x3001;
    public const ushort AddressType = 0x3002;
    public const ushort EmailAddress = 0x3003;
    public const ushort CreationTime = 0x3007;
    public const ushort IpmSubTreeEntryId = 0x35E0;
    public const ushort WastebasketEntryId = 0x35E3;
    public const ushort ContainerClass = 0x3613;
    public const ushort AttachData = 0x3701;
    public const ushort AttachFileName = 0x3704;
    public const ushort AttachMethod = 0x3705;
    public const ushort AttachLongFileName = 0x3707;
    public const ushort AttachMimeTag = 0x370E;
    public const ushort AttachContentId = 0x3712;
    public const ushort AttachContentLocation = 0x3713;
    public const ushort AttachFlags = 0x3714;
    public const ushort SmtpAddress = 0x39FE;
    public const ushort InternetCodepage = 0x3FDE;
    public const ushort MessageCodepage = 0x3FFD;
    public const ushort RecordKey = 0x0FF9;
    public const ushort SenderSmtpAddress = 0x5D01;
    public const ushort SentRepresentingSmtpAddress = 0x5D02;
    public const ushort AttachmentHidden = 0x7FFE;
}

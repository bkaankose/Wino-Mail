
namespace Wino.Core.Domain.Enums;

public enum MailListDisplayMode
{
    Spacious,
    Medium,
    Compact,

    /// <summary>Sender, subject and date on one line. Only where <see cref="Interfaces.IPlatformCapabilities.SingleLineMailList"/> is set.</summary>
    SingleLine,
}

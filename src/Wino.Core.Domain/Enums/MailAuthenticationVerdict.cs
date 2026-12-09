namespace Wino.Core.Domain.Enums;

/// <summary>An SPF, DKIM or DMARC result (RFC 8601 section 2.7). The values are stored by number and must not be reordered.</summary>
public enum MailAuthenticationVerdict : byte
{
    None,
    Pass,
    Fail,
    SoftFail,
    Neutral,
    Policy,
    TempError,
    PermError,
    Other
}

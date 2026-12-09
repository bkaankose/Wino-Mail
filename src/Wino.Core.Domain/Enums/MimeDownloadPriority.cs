namespace Wino.Core.Domain.Enums;

/// <summary>Who asked for a MIME download: a person waiting for it, or the background download.</summary>
public enum MimeDownloadPriority
{
    OnDemand,
    Backfill
}

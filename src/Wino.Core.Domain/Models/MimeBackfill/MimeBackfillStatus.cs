using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.MimeBackfill;

/// <summary>
/// The background MIME download over every account. <see cref="Downloaded"/> counts what the download stored;
/// <see cref="Total"/> adds what is still waiting for it.
/// </summary>
public sealed record MimeBackfillStatus(MimeBackfillState State, int Downloaded, int Total)
{
    public static MimeBackfillStatus Disabled { get; } = new(MimeBackfillState.Disabled, 0, 0);
}

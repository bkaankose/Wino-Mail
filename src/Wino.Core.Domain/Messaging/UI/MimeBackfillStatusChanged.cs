using Wino.Core.Domain.Models.MimeBackfill;

namespace Wino.Core.Domain.Messaging.UI;

public sealed record MimeBackfillStatusChanged(MimeBackfillStatus Status) : UIMessageBase<MimeBackfillStatusChanged>;

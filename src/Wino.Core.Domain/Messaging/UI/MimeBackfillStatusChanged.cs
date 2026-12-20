using System;

namespace Wino.Core.Domain.Messaging.UI;

/// <summary>The background download state of the account changed (see <c>IMimeBackfillService.GetAccountStatusesAsync</c>).</summary>
public record MimeBackfillStatusChanged(Guid AccountId) : UIMessageBase<MimeBackfillStatusChanged>;

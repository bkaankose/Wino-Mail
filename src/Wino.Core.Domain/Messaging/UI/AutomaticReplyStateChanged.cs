using System;

namespace Wino.Core.Domain.Messaging.UI;

/// <summary>The known automatic reply state of an account changed or was dropped.</summary>
public record AutomaticReplyStateChanged(Guid AccountId) : UIMessageBase<AutomaticReplyStateChanged>;

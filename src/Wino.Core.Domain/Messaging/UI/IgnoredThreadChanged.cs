using System;

namespace Wino.Core.Domain.Messaging.UI;

/// <summary>A conversation was ignored, or the user stopped ignoring it.</summary>
public record IgnoredThreadChanged(Guid AccountId, string ThreadId, bool IsIgnored) : UIMessageBase<IgnoredThreadChanged>;

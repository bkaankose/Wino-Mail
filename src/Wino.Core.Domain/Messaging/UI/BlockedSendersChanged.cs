namespace Wino.Core.Domain.Messaging.UI;

/// <summary>The blocked senders were reloaded after a sender was blocked or unblocked, or a block filter changed.</summary>
public record BlockedSendersChanged : UIMessageBase<BlockedSendersChanged>;

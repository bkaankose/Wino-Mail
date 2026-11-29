using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Messaging.UI;

/// <summary>
/// A read-receipt request of the message with <paramref name="MessageId"/> was answered, or the answer was taken back
/// because sending failed (<see cref="EntityUpdateSource.ClientReverted"/>).
/// </summary>
public record ReadReceiptAnswerChanged(Guid AccountId, string MessageId, bool IsAnswered, EntityUpdateSource Source)
    : UIMessageBase<ReadReceiptAnswerChanged>;
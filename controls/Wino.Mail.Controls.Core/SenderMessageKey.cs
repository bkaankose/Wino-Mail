using System;

namespace Wino.Mail.Controls.Core;

/// <summary>
/// The message a sender picture is shown for. A brand logo (BIMI) belongs to one message that passed sender
/// verification, not to the address, so only a picture that carries this key can show one.
/// </summary>
public sealed record SenderMessageKey(Guid AccountId, Guid FileId);

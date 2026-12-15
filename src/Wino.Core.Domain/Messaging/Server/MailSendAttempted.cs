#nullable enable
using System;

namespace Wino.Core.Domain.Messaging.Server;

/// <summary>A synchronizer ran the send of a draft; <paramref name="Succeeded"/> says the server took it. Sent through the default messenger.</summary>
public record MailSendAttempted(Guid MailUniqueId, Guid AccountId, bool Succeeded);

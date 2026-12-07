using System;

namespace Wino.Core.Domain.Messaging.Client.Navigation;

/// <summary>Selects a contact on a People page that is already showing.</summary>
public sealed record ContactShowRequested(Guid ContactId);

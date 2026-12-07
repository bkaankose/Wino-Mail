using Wino.Core.Domain.Models.PersonHub;

namespace Wino.Core.Domain.Messaging.UI;

public sealed record PersonHubUpdated(string PersonKey, PersonHubSnapshot Snapshot) : UIMessageBase<PersonHubUpdated>;

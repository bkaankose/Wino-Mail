using Wino.Core.Domain.Models.Organizations;

namespace Wino.Core.Domain.Messaging.UI;

public record OrganizationStateChangedMessage(OrganizationState State) : UIMessageBase<OrganizationStateChangedMessage>;

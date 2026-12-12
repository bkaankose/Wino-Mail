using Wino.Core.Domain.Models.Organizations;

namespace Wino.Core.Domain.Messaging.UI;

public record OrganizationDeviceReportedMessage(OrganizationDeviceStatus Status) : UIMessageBase<OrganizationDeviceReportedMessage>;

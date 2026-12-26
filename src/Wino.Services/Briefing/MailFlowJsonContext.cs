using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Contracts.Flow;
using Wino.Mail.Contracts.Intelligence;

namespace Wino.Services.Briefing;

/// <summary>The mail flow route speaks the web defaults (camelCase) both ways, for the request and for the envelope plaintexts.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(MailFlowBatchRequest))]
[JsonSerializable(typeof(MailFlowBatchFrameDto))]
[JsonSerializable(typeof(ApiEnvelope<MailFlowEstimateDto>))]
[JsonSerializable(typeof(MailFlowInput))]
[JsonSerializable(typeof(MailFlowAction))]
[JsonSerializable(typeof(List<MailFlowAction>))]
[JsonSerializable(typeof(MailFlowRoute))]
[JsonSerializable(typeof(MailSmartLabel))]
[JsonSerializable(typeof(MailPriority))]
[JsonSerializable(typeof(BookingKind))]
[JsonSerializable(typeof(SecurityEventKind))]
[JsonSerializable(typeof(Dictionary<string, BriefingActionLink>))]
internal sealed partial class MailFlowJsonContext : JsonSerializerContext;

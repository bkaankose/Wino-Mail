using System.Text.Json;
using System.Text.Json.Serialization;
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Contracts.Briefing;

namespace Wino.Services.Briefing;

/// <summary>The briefing route speaks the web defaults (camelCase) both ways, for the request and for the envelope plaintexts.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(BriefingMailRequest))]
[JsonSerializable(typeof(ApiEnvelope<BriefingMailResponseDto>))]
[JsonSerializable(typeof(BriefingMailInput))]
[JsonSerializable(typeof(BriefingMailResult))]
internal sealed partial class BriefingJsonContext : JsonSerializerContext;

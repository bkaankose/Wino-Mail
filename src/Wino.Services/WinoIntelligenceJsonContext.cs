using System.Text.Json.Serialization;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Contracts.Content;

namespace Wino.Services;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(MailTranslationResult))]
internal sealed partial class WinoIntelligenceJsonContext : JsonSerializerContext;

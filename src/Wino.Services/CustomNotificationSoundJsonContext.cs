using System.Collections.Generic;
using System.Text.Json.Serialization;
using Wino.Core.Domain.Models.Notifications;

namespace Wino.Services;

[JsonSerializable(typeof(List<CustomNotificationSoundRule>))]
internal sealed partial class CustomNotificationSoundJsonContext : JsonSerializerContext;

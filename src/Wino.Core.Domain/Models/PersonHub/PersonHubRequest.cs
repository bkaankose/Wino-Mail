#nullable enable
using System;

namespace Wino.Core.Domain.Models.PersonHub;

public sealed record PersonHubRequest(string? Address, string? DisplayName, Guid? ContactId = null, Guid? PreferredAccountId = null);

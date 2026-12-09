using System;

namespace Wino.Core.Domain.Models.AdvancedSearch;

/// <summary>One MIME file of an account as the main database knows it, with the newest creation date of its copies.</summary>
public sealed record StoredMailFile(Guid AccountId, Guid FileId, DateTimeOffset Date);

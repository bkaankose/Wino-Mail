#nullable enable
using System;
using SQLite;

namespace Wino.Core.Domain.Entities.Shared;

/// <summary>
/// The outcome of the BIMI lookup of one sender domain: whether it enforces DMARC and publishes a logo that passed
/// the checks. A row without a logo file is a negative answer. Rows expire after a day and are rechecked.
/// </summary>
public class BrandIndicatorDomain
{
    [PrimaryKey]
    public string Domain { get; set; } = string.Empty;

    public string? LogoFileName { get; set; }

    /// <summary>The domain's DMARC record asks for strict DKIM alignment (adkim=s).</summary>
    public bool StrictDkimAlignment { get; set; }

    public DateTime CheckedUtc { get; set; }
}

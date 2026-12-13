namespace Wino.Core.Domain.Enums;

public enum SortingOptionType
{
    ReceiveDate,
    Sender,

    /// <summary>Flagged mail first, then the rest; each part by receive date.</summary>
    Flagged
}

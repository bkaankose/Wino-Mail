#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Reader;

/// <summary>
/// A value of the structured data a message carries (schema.org JSON-LD or microdata), as a generic tree. The reader
/// reads it from the sender's markup only; nothing in it is verified.
/// </summary>
public abstract record MailStructuredValue;

public sealed record MailStructuredText(string Value) : MailStructuredValue;

public sealed record MailStructuredNumber(double Value) : MailStructuredValue;

public sealed record MailStructuredBoolean(bool Value) : MailStructuredValue;

public sealed record MailStructuredList(IReadOnlyList<MailStructuredValue> Values) : MailStructuredValue;

/// <summary>An item with its schema.org type name ("FlightReservation"), empty when it declares none. Properties keep the sender's order.</summary>
public sealed record MailStructuredItem(string Type, IReadOnlyList<MailStructuredProperty> Properties) : MailStructuredValue;

public sealed record MailStructuredProperty(string Name, MailStructuredValue Value);

/// <summary>
/// A date, time or range the local model found in the shown text. <paramref name="Index"/> identifies it within the
/// analysis that found it. <paramref name="Date"/> to <paramref name="EndDate"/> are the days, both inclusive;
/// <paramref name="Time"/> and <paramref name="EndTime"/> are null for whole days. A time written next to a date belongs
/// to it, and a time written alone falls on the day the message was sent. Without a year in the text,
/// <paramref name="HasYear"/> is false and the year is the one the model inferred.
/// </summary>
public sealed record MailDetectedDate(int Index, string Text, DateOnly Date, TimeOnly? Time, DateOnly EndDate, TimeOnly? EndTime, bool HasYear, float Confidence)
{
    public bool IsRange => EndDate != Date || EndTime is not null;
}

/// <summary>What the reader found in a shown message after it was drawn.</summary>
public record MailReaderInsights(IReadOnlyList<MailStructuredItem> StructuredData, IReadOnlyList<MailDetectedDate> Dates)
{
    public static MailReaderInsights Empty { get; } = new(Array.Empty<MailStructuredItem>(), Array.Empty<MailDetectedDate>());
}

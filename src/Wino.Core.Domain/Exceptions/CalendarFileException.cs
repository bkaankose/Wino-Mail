#nullable enable
using System;

namespace Wino.Core.Domain.Exceptions;

/// <summary>A calendar file could not be read, or holds no events.</summary>
public sealed class CalendarFileException(bool isEmpty, Exception? innerException = null)
    : Exception(isEmpty ? "The calendar file has no events." : "The calendar file could not be read.", innerException)
{
    public bool IsEmpty { get; } = isEmpty;
}

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Tells whether a screen reader is running right now. The answer is only used to offer Accessibility mode; it is never
/// stored, logged or sent.
/// </summary>
public interface IScreenReaderDetector
{
    bool IsScreenReaderActive();
}

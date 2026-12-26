namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Hands a short result text to the running screen reader as a notification. It never speaks on its own.
/// </summary>
public interface IScreenReaderAnnouncer
{
    void Announce(string message);
}

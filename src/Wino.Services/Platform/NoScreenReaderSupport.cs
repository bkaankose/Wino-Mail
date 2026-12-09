using Wino.Core.Domain.Interfaces;

namespace Wino.Services.Platform;

/// <summary>
/// The screen reader services of a host without Accessibility mode: no screen reader is ever reported and nothing is announced.
/// </summary>
public sealed class NoScreenReaderSupport : IScreenReaderDetector, IScreenReaderAnnouncer
{
    public bool IsScreenReaderActive() => false;

    public void Announce(string message)
    {
    }
}

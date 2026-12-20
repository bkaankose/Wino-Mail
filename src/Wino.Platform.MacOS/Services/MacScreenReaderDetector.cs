using AppKit;
using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.MacOS.Services;

public sealed class MacScreenReaderDetector : IScreenReaderDetector
{
    public bool IsScreenReaderActive() => NSWorkspace.SharedWorkspace.VoiceOverEnabled;
}

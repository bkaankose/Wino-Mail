using Wino.Tuval.Platform;

namespace Wino.Mail.Rendering;

/// <summary>
/// Makes the platform backend of the process: Direct2D and DirectWrite on Windows, Core Graphics and Core Text on the
/// Apple heads. <see cref="MailEngineHost"/> calls it once, on first use.
/// </summary>
public interface IMailEngineBackendFactory
{
    IPlatformBackend Create();

    /// <summary>One line for the log: which backend draws.</summary>
    string Describe(IPlatformBackend backend);

    /// <summary>
    /// The backend is made and drawn with on the UI thread only (AppKit, UIKit and GTK read system settings and fonts
    /// there). Work outside a view, such as a logo drawn for a sender picture, is then moved to that thread.
    /// </summary>
    bool RequiresMainThread => false;
}

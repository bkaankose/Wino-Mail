using Wino.Mail.Rendering;
using Wino.Tuval.Platform;
using Wino.Tuval.Platform.Windows;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>Direct2D, DirectWrite and WIC: the Windows backend of the mail engine.</summary>
public sealed class WindowsMailEngineBackendFactory : IMailEngineBackendFactory
{
    public IPlatformBackend Create() => WindowsBackend.Create();

    public string Describe(IPlatformBackend backend) => WindowsBackend.Describe(backend);
}

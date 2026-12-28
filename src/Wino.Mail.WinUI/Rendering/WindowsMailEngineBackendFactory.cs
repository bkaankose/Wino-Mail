using Serilog;
using Wino.Mail.Rendering;
using Wino.Mail.WinUI.Services;
using Wino.Tuval.Platform;
using Wino.Tuval.Platform.Windows;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>Direct2D, DirectWrite and WIC: the Windows backend of the mail engine.</summary>
public sealed class WindowsMailEngineBackendFactory(WindowsShellPreferences preferences) : IMailEngineBackendFactory
{
    public IPlatformBackend Create()
    {
        var backend = WindowsBackend.Create(new WindowsBackendOptions { ForceSoftwareRendering = preferences.IsSoftwareRenderingEnabled });

        // Both singletons live as long as the process. Open mails draw again at once.
        preferences.SoftwareRenderingChanged += (_, _) => WindowsBackend.SetSoftwareRendering(backend, preferences.IsSoftwareRenderingEnabled);

        WindowsBackend.AddDeviceChangedHandler(backend, (_, _) => Log.Warning("The graphics device of the mail engine was removed or replaced"));

        return backend;
    }

    public string Describe(IPlatformBackend backend) => WindowsBackend.Describe(backend);
}

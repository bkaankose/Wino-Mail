using Wino.Mail.Rendering;
using Wino.Tuval.Gtk;
using Wino.Tuval.Platform;
using Wino.Tuval.Platform.Linux;

namespace Wino.Mail.Linux.Rendering;

internal sealed class LinuxMailEngineBackendFactory : IMailEngineBackendFactory
{
    private readonly LinuxEngineSystemSettings _settings;

    public LinuxMailEngineBackendFactory(LinuxEngineSystemSettings settings)
    {
        _settings = settings;
    }

    public IPlatformBackend Create() => GtkBackend.Create(settings: _settings.Settings);

    public string Describe(IPlatformBackend backend) => LinuxBackend.Describe(backend);

    public bool RequiresMainThread => true;
}

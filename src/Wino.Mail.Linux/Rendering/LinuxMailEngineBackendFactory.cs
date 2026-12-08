using Wino.Mail.Rendering;
using Wino.Tuval.Gtk;
using Wino.Tuval.Platform;
using Wino.Tuval.Platform.Linux;

namespace Wino.Mail.Linux.Rendering;

public sealed class LinuxMailEngineBackendFactory : IMailEngineBackendFactory
{
    public IPlatformBackend Create() => GtkBackend.Create();

    public string Describe(IPlatformBackend backend) => LinuxBackend.Describe(backend);
}

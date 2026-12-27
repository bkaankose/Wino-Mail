using Wino.Core.Domain.Enums;
using Wino.Mail.Linux.Views.Settings;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class LinuxPageRegistry
{
    partial void RegisterSettingsMcpServerPage()
        => Register<McpServerPage>(WinoPage.McpServerPage, LinuxPageHost.Settings);
}

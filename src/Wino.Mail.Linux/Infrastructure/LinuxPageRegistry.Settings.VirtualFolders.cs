using Wino.Core.Domain.Enums;
using Wino.Mail.Linux.Views.Settings;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class LinuxPageRegistry
{
    partial void RegisterSettingsVirtualFoldersPages()
    {
        Register<VirtualFoldersPage>(WinoPage.VirtualFoldersPage, LinuxPageHost.Settings);
        Register<VirtualFolderEditorPage>(WinoPage.VirtualFolderEditorPage, LinuxPageHost.Settings);
    }
}

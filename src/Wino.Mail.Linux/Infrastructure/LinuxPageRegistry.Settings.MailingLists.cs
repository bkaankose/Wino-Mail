using Wino.Core.Domain.Enums;
using Wino.Mail.Linux.Views.Settings;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class LinuxPageRegistry
{
    partial void RegisterSettingsMailingListsPage()
        => Register<MailingListsPage>(WinoPage.MailingListsPage, LinuxPageHost.Settings);
}

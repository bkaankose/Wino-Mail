using Wino.Core.Domain.Enums;
using Wino.Mail.MacOS.Views.Settings;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>Settings > App lock (PIN only on the Mac).</summary>
public sealed partial class MacPageRegistry
{
    partial void RegisterAppLockSettingsPages()
        => Register<AppLockPageViewController>(WinoPage.AppLockPage, MacPageHost.SettingsWindow);
}

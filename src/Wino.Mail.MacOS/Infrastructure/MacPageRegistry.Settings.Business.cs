using Wino.Core.Domain.Enums;
using Wino.Mail.MacOS.Views.Settings;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>Settings > Team and Business ("Wino Team" or "Wino Business" in an organization).</summary>
public sealed partial class MacPageRegistry
{
    partial void RegisterBusinessSettingsPages()
        => Register<BusinessPageViewController>(WinoPage.BusinessPage, MacPageHost.SettingsWindow);
}

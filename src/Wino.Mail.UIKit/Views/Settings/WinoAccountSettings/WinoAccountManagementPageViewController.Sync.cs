using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings.WinoAccountSettings;

/// <summary>
/// Management: Wino Account backups live on the Backup and restore page, next to the backup file
/// (Windows WinoAccountBackupRestoreCard); export and import there ask for the backup password through
/// the sync secret sheet. Account deletion opens the website's deletion page (WinoAccountDeleteAccountCard).
/// </summary>
public sealed partial class WinoAccountManagementPageViewController
{
    private static WinoIconView LeadingGlyph(WinoIconGlyph glyph, UIColor tint)
    {
        var icon = new WinoIconView(glyph, 20, tint);
        WinoLayout.Size(icon, 20, 20);
        return icon;
    }
}

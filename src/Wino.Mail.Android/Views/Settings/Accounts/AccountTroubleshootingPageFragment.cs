using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// Troubleshooting of an account (iOS and macOS AccountTroubleshootingPageViewController): protocol diagnostics, and the
/// save and upload of the protocol logs. The footer says when there are no logs yet.
/// </summary>
public sealed class AccountTroubleshootingPageFragment : SettingsPageFragment<AccountTroubleshootingPageViewModel>, ISettingsPageTitleSource
{
    public string? PageTitle => Translator.AccountHub_TroubleshootingTitle;

    protected override void BuildPage()
    {
        var vm = VM;
        var diagnostics = Card(Translator.ProtocolLog_EnableTitle, Translator.ProtocolLog_EnableDescription, WinoIconGlyph.Pulse,
            Bind.Switch(vm, nameof(vm.IsProtocolLogEnabled), s => s.IsProtocolLogEnabled, (s, v) => s.IsProtocolLogEnabled = v, Translator.ProtocolLog_EnableCheckbox));
        AddGroup(null, diagnostics);

        var logs = Group(null,
            ActionCard(Translator.ProtocolLog_ExportAction, vm.ExportProtocolLogsCommand),
            ActionCard(Translator.ProtocolLog_UploadAction, vm.UploadProtocolLogsCommand));
        logs.Footer = Translator.AccountTroubleshooting_NoLogsMessage;
        Add(logs);
    }
}

using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;

namespace Wino.Mail.WinUI.Dialogs;

public sealed partial class AccountLimitDialog : ContentDialog
{
    public string PlusText { get; } = $"{Translator.WinoAddOn_PLUS_Name}: {string.Format(Translator.WinoPlan_PlusUnownedSubtitle, Constants.FreeAccountLimit)}";

    public string ProText { get; } = $"{Translator.WinoAddOn_PRO_Name}: {Translator.WinoPlan_ProUnownedSubtitle}";

    public AccountLimitDialog()
    {
        InitializeComponent();
    }
}

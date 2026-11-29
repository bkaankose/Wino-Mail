using System.Globalization;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>
/// Confirms blocking a sender: where their new mail goes, whether the mail server or Wino runs the block, and whether
/// the sender's mail already in the Inbox moves as well.
/// </summary>
public sealed partial class BlockSenderDialog : ContentDialog
{
    public BlockSenderDialog(string address, string deletedFolderName, bool runsOnServer)
    {
        InitializeComponent();

        Title = string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DialogTitle, address);
        MessageText.Text = string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DialogMessage, deletedFolderName);
        ScopeText.Text = runsOnServer ? Translator.BlockSender_RunsOnServer : Translator.BlockSender_RunsInWino;
        MoveExistingCheckBox.Content = string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DeleteExisting, deletedFolderName);
    }

    public bool MoveExisting => MoveExistingCheckBox.IsChecked == true;
}

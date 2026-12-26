using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.ViewModels.Intelligence;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>
/// Sets up Wino Intelligence for a mail account in two steps: the folders it reads, then where it starts. Change
/// folders shows the folder step only.
/// </summary>
public sealed partial class IntelligenceSetupDialog : ContentDialog
{
    public IntelligenceSetupDialog(IntelligenceSetupWizard wizard)
    {
        Wizard = wizard;
        InitializeComponent();
    }

    public IntelligenceSetupWizard Wizard { get; }

    public IntelligenceSetupDialogResult? Result { get; private set; }

    private async void PrimaryButtonClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (Wizard.IsFoldersOnly)
        {
            if (Wizard.HasAnyChoice)
                Result = Wizard.BuildResult();
            else
                args.Cancel = true;
            return;
        }

        if (Wizard.IsFoldersStep)
        {
            args.Cancel = true;
            Wizard.GoToStartStep();
            return;
        }

        var deferral = args.GetDeferral();
        try
        {
            if (await Wizard.ConfirmStartAsync())
                Result = Wizard.BuildResult();
            else
                args.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void SecondaryButtonClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        Wizard.GoToFoldersStep();
    }
}

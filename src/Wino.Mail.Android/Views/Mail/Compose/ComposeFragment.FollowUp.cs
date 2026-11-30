using Android.Views;
using Wino.Core.Domain;
using Wino.Mail.ViewModels;

namespace Wino.Mail.Android.Views.Mail.Compose;

/// <summary>"Remind me" in the composer's More menu (Windows ComposePage FollowUpButton) as a single-choice submenu.</summary>
public sealed partial class ComposeFragment
{
    private const int FollowUpGroup = 3;
    private const int FollowUpFirstId = 20;
    private static readonly int[] FollowUpChoices = [0, 1, 3, 7];

    private static void AddFollowUpSubmenu(IMenu menu, int order, ComposePageViewModel viewModel)
    {
        if (menu.AddSubMenu(0, 0, order, Translator.Composer_FollowUp) is not { } followUp) return;
        followUp.SetHeaderTitle(Translator.Composer_FollowUp);
        for (int index = 0; index < FollowUpChoices.Length; index++)
        {
            var days = FollowUpChoices[index];
            followUp.Add(FollowUpGroup, FollowUpFirstId + index, index, FollowUpTitle(days))?.SetChecked(viewModel.FollowUpDays == days);
        }
        followUp.SetGroupCheckable(FollowUpGroup, true, true);
    }

    private static string FollowUpTitle(int days) => days switch
    {
        1 => Translator.MailFollowUp_PresetOneDay,
        3 => Translator.MailFollowUp_PresetThreeDays,
        7 => Translator.MailFollowUp_PresetOneWeek,
        _ => Translator.Composer_FollowUpOff
    };

    /// <summary>Runs a Remind me item; false when the id belongs to another item.</summary>
    private static bool HandleFollowUpMenuItem(int id, ComposePageViewModel viewModel)
    {
        if (id < FollowUpFirstId || id - FollowUpFirstId >= FollowUpChoices.Length) return false;
        viewModel.SetFollowUpDaysCommand.Execute(FollowUpChoices[id - FollowUpFirstId]);
        return true;
    }
}

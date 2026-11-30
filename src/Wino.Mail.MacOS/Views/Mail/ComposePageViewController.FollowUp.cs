using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.MacOS.Views.Mail.Compose;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// "Remind me" in the composer's Options segment (Windows ComposePage FollowUpButton): Off, 1 day, 3 days or 1 week,
/// armed when the message is sent or scheduled.
/// </summary>
public sealed partial class ComposePageViewController
{
    private NSButton _followUpButton = null!;

    private static readonly int[] FollowUpChoices = [0, 1, 3, 7];

    private EditorToolbarItem BuildFollowUpOption()
    {
        _followUpButton = ToggleButton(WinoIconGlyph.Reminder, Translator.Composer_FollowUp, Translator.Composer_FollowUpDescription, _ => { });
        _followUpButton.Activated += (_, _) =>
        {
            ApplyFollowUpState();
            FollowUpMenu().PopUpMenu(null, new CGPoint(0, _followUpButton.Bounds.Height + 4), _followUpButton);
        };
        return new EditorToolbarItem(_followUpButton, () => new NSMenuItem(Translator.Composer_FollowUp) { Submenu = FollowUpMenu() });
    }

    private NSMenu FollowUpMenu()
    {
        var menu = new NSMenu(Translator.Composer_FollowUp) { AutoEnablesItems = false };
        foreach (var days in FollowUpChoices)
        {
            var title = days switch
            {
                1 => Translator.MailFollowUp_PresetOneDay,
                3 => Translator.MailFollowUp_PresetThreeDays,
                7 => Translator.MailFollowUp_PresetOneWeek,
                _ => Translator.Composer_FollowUpOff
            };
            var choice = days;
            menu.AddItem(CheckItem(title, ViewModel.FollowUpDays == days, true, () => ViewModel.SetFollowUpDaysCommand.Execute(choice)));
        }
        return menu;
    }

    private void ApplyFollowUpState()
    {
        if (_followUpButton is null) return;
        _followUpButton.State = ViewModel.IsFollowUpEnabled ? NSCellStateValue.On : NSCellStateValue.Off;
    }

    private void BindFollowUp() => Bind(nameof(ViewModel.FollowUpDays), vm => vm.FollowUpDays, _ => ApplyFollowUpState());
}

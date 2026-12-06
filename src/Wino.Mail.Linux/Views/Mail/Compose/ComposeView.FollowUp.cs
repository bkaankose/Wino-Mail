using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail.Compose;

/// <summary>
/// "Remind me" in the toolbar's Options page (Windows ComposePage FollowUpButton, macOS
/// <c>ComposePageViewController.FollowUp</c>): Off, 1 day, 3 days or 1 week, armed when the message is sent or scheduled.
/// The toggle shows whether a reminder is set; a click opens the choices. In the row's More menu it is one submenu.
/// </summary>
internal sealed partial class ComposeView
{
    private static readonly int[] FollowUpChoices = [0, 1, 3, 7];
    private Gtk.ToggleButton? _followUpButton;

    partial void InitializeFollowUp()
    {
        if (FormatToolbar is not { } toolbar) return;
        var button = _followUpButton = WinoIcons.ToggleButton(WinoIconGlyph.Reminder, Translator.Composer_FollowUp);
        button.AddCssClass("wino-editor-tool");
        button.SetTooltipText(Translator.Composer_FollowUpDescription);
        WinoA11y.Description(button, Translator.Composer_FollowUpDescription);
        WinoA11y.HasPopup(button);
        // A click toggles the button before it opens the menu; the ViewModel's choice decides the state.
        Bindings.Own(GtkSignals.OnClicked(button, () =>
        {
            ApplyFollowUpState();
            var builder = WinoMenus.Create();
            AddFollowUpChoices(builder);
            ContextMenu.Show(button, builder.Build());
        }));
        Bind.Bind(nameof(ComposePageViewModel.FollowUpDays), static vm => vm.FollowUpDays, _ => ApplyFollowUpState());
        toolbar.AddOptionsItems(EditorToolbarItem.Divider(),
            new EditorToolbarItem(button, menu => menu.Submenu(Translator.Composer_FollowUp, AddFollowUpChoices, icon: WinoIconGlyph.Reminder)));
    }

    partial void DeactivateFollowUp() => _followUpButton = null;

    private void AddFollowUpChoices(WinoMenuBuilder menu)
    {
        foreach (var days in FollowUpChoices)
        {
            var title = days switch
            {
                1 => Translator.MailFollowUp_PresetOneDay,
                3 => Translator.MailFollowUp_PresetThreeDays,
                7 => Translator.MailFollowUp_PresetOneWeek,
                _ => Translator.Composer_FollowUpOff,
            };
            var choice = days;
            menu.Radio("compose-follow-up", title, ViewModel.FollowUpDays == days, () => ViewModel.SetFollowUpDaysCommand.Execute(choice));
        }
    }

    private void ApplyFollowUpState()
    {
        if (IsReleased || _followUpButton is not { } button) return;
        var enabled = ViewModel.IsFollowUpEnabled;
        if (button.GetActive() != enabled) button.SetActive(enabled);
    }

#if DEBUG
    internal string DebugFollowUp()
        => $"days={ViewModel.FollowUpDays} enabled={ViewModel.IsFollowUpEnabled} button={(_followUpButton is { } button ? $"{button.GetActive()}/{button.GetVisible()}" : "none")}";
#endif
}

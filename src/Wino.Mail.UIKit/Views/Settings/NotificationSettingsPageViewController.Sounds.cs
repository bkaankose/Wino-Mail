using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Notifications;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Alert sounds of Notifications. A sound is a pull-down of Default, None and the iOS alert sounds with an icon-only Play
/// button; choosing a sound saves it and plays it, as Settings › Sounds does.
/// </summary>
public sealed partial class NotificationSettingsPageViewController
{
    private WinoSettingsRow SoundRow(string title, NotificationSoundKind kind)
        => new(title) { Trailing = TypeSoundPicker(kind) };

    private UIView TypeSoundPicker(NotificationSoundKind kind)
        => SoundPicker(() => ViewModel.GetSound(kind), value => ViewModel.SetSound(kind, value), _soundRefreshers);

    private UIView AccountSoundPicker(AccountNotificationSettingsViewModel account)
        => SoundPicker(() => ViewModel.GetAccountSound(account.AccountId), value => ViewModel.SetAccountSound(account.AccountId, value), _accountSoundRefreshers);

    private UIView SoundPicker(Func<string> read, Action<string> write, List<Action> refreshers)
    {
        var configuration = UIButtonConfiguration.GrayButtonConfiguration;
        configuration.Indicator = UIButtonConfigurationIndicator.Popup;
        configuration.TitleLineBreakMode = UILineBreakMode.TailTruncation;
        var popUp = new UIButton { Configuration = configuration, ShowsMenuAsPrimaryAction = true, TranslatesAutoresizingMaskIntoConstraints = false };
        popUp.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        WinoAccessibility.Label(popUp, Translator.NotificationSound_Title);

        void Choose(string value)
        {
            try
            {
                write(value);
                _ = ViewModel.PlaySoundAsync(value);
            }
            catch (Exception exception) { ReportError(exception); }
            Render();
        }

        UIAction Item(NotificationSoundChoice choice, string current)
        {
            var value = choice.Id;
            var action = UIAction.Create(choice.DisplayName, null, null, _ => Choose(value));
            action.State = string.Equals(value, current, StringComparison.OrdinalIgnoreCase) ? UIMenuElementState.On : UIMenuElementState.Off;
            return action;
        }

        void Render()
        {
            var current = read();
            var choices = ViewModel.SoundChoices;
            var system = choices.Where(choice => !choice.IsDefaultOrNone).Select(choice => (UIMenuElement)Item(choice, current)).ToArray();
            var elements = choices.Where(choice => choice.IsDefaultOrNone).Select(choice => (UIMenuElement)Item(choice, current)).ToList();
            elements.Add(UIMenu.Create(string.Empty, null, UIMenuIdentifier.None, UIMenuOptions.DisplayInline, system));
            popUp.Menu = UIMenu.Create([.. elements]);
            if (popUp.Configuration is { } updated)
            {
                updated.Title = SoundTitle(current);
                popUp.Configuration = updated;
            }
        }

        Render();
        refreshers.Add(Render);

        var play = SettingsBinder.CreateButton(string.Empty, icon: WinoIconGlyph.Play);
        WinoLayout.Size(play, WinoStyle.MinimumHitTarget, WinoStyle.MinimumHitTarget);
        WinoAccessibility.Label(play, Translator.NotificationSound_Play);
        Bind.OnActivated(play, () => _ = ViewModel.PlaySoundAsync(read()));

        var row = WinoLayout.HStack(WinoStyle.Space2, popUp, play);
        row.Alignment = UIStackViewAlignment.Center;
        WinoLayout.Priorities(popUp, UILayoutConstraintAxis.Horizontal, 1, 250);
        return row;
    }

    private string SoundTitle(string id)
        => ViewModel.SoundChoices.FirstOrDefault(choice => string.Equals(choice.Id, id, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? id;
}

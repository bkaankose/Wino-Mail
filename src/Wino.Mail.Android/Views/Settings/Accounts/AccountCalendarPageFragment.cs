using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// The Calendar app of an account (iOS AccountCalendarPageViewController, Windows AccountCalendarSettingsPage): the
/// primary calendar, then one row per calendar that opens that calendar's own page.
/// </summary>
public sealed class AccountCalendarPageFragment : AccountAppPageFragment<AccountCalendarSettingsPageViewModel>
{
    private WinoSettingsGroup? _calendars;
    private BindingScope? _calendarScope;

    protected override void BuildAppSettings()
    {
        var vm = VM;
        Bindings.Own(new ActionDisposable(() => _calendarScope?.Dispose()));

        var primary = Card(Translator.Mobile_AccountCalendar_Primary, null, WinoIconGlyph.Star,
            Bind.PopUp<AccountCalendarSettingsPageViewModel, AccountCalendar>(vm, s => s.AccountCalendars.ToList(), calendar => calendar.Name,
                nameof(vm.SelectedPrimaryCalendar), s => s.SelectedPrimaryCalendar, (s, v) => s.SelectedPrimaryCalendar = v,
                itemsCollection: vm.AccountCalendars));
        AddGroup(null, primary);

        _calendars = Group(Translator.Mobile_CalendarPrefs_Calendars);
        Add(_calendars);
        Bind.Collection(vm.CalendarItems, RebuildCalendars);
    }

    private void RebuildCalendars()
    {
        if (_calendars is null) return;
        _calendarScope?.Dispose();
        var scope = new BindingScope();
        _calendarScope = scope;
        var rows = Bind.Child(scope);
        _calendars.Clear();
        foreach (var item in VM.CalendarItems.ToList())
        {
            var card = NavigationCard(item.Name, null, WinoIconGlyph.Calendar, () => Navigate(WinoPage.CalendarAccountSettingsPage, item.Calendar));
            card.LeadingView = Dot(item.BackgroundColorHex);
            rows.Bind(item, nameof(item.IsSynchronizationEnabled), s => s.IsSynchronizationEnabled,
                on => card.Description = on ? Translator.Mobile_AccountCalendar_Syncing : Translator.Android_Settings_Off);
            _calendars.Add(card);
        }
        _calendars.Visibility = _calendars.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
    }

    private View Dot(string? hex)
    {
        var dot = new View(Ctx);
        var size = WinoTokens.Px(Ctx, Resource.Dimension.wino_accounts_calendar_dot);
        dot.LayoutParameters = new FrameLayout.LayoutParams(size, size, GravityFlags.Center);
        var drawable = new GradientDrawable();
        drawable.SetShape(ShapeType.Oval);
        drawable.SetColor(WinoColors.FromHexString(hex) ?? WinoColors.Accent(Ctx));
        dot.Background = drawable;
        return dot;
    }
}

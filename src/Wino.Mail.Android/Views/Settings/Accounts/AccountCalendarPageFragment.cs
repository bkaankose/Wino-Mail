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
/// primary calendar, one row per calendar that opens that calendar's own page, Add additional calendar, and a
/// destructive row per added calendar that removes it (the Windows Remove calendar card of its expander).
/// </summary>
public sealed class AccountCalendarPageFragment : AccountAppPageFragment<AccountCalendarSettingsPageViewModel>
{
    private WinoSettingsGroup? _calendars;
    private WinoSettingsGroup? _added;
    private const string ReloadStateKey = "account-calendar-built";
    private BindingScope? _calendarScope;

    protected override void BuildAppSettings()
    {
        var vm = VM;
        Bindings.Own(new ActionDisposable(() => _calendarScope?.Dispose()));

        var primary = Card(Translator.Mobile_AccountCalendar_Primary, null, WinoIconGlyph.Star,
            Bind.PopUp<AccountCalendarSettingsPageViewModel, AccountCalendar>(vm, s => s.AccountCalendars.ToList(), calendar => calendar.Name,
                nameof(vm.SelectedPrimaryCalendar), s => s.SelectedPrimaryCalendar, (s, v) => s.SelectedPrimaryCalendar = v,
                itemsCollection: vm.AccountCalendars));
        Bind.Visible(AddGroup(null, primary), vm, nameof(vm.HasPrimaryChoice), s => s.HasPrimaryChoice);

        _calendars = Group(Translator.Mobile_CalendarPrefs_Calendars);
        Add(_calendars);

        var add = CommandCard(Translator.AdditionalCalendars_Title, null, WinoIconGlyph.Add, vm.AddCalendarCommand);
        AddGroup(null, add).Footer = Translator.AdditionalCalendars_Description;

        _added = Group(Translator.AdditionalCalendars_RemoveTitle);
        _added.Footer = Translator.AdditionalCalendars_RemoveDescription;
        Add(_added);
        Bind.Collection(vm.CalendarItems, RebuildCalendars);

        // The entry outlives its view: a view built again after Add additional calendar shows the calendars added there.
        if (Entry is { } entry && !entry.State.TryAdd(ReloadStateKey, true))
            ReloadAfterReturn(vm, entry.Parameter);
    }

    private async void ReloadAfterReturn(AccountCalendarSettingsPageViewModel vm, object? parameter)
    {
        try { await vm.InitializeAsync(Wino.Core.Domain.Models.Navigation.NavigationMode.Back, parameter); }
        catch (Exception exception) { ReportError(exception); }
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
            if (!item.IsAdded)
                rows.Bind(item, nameof(item.IsSynchronizationEnabled), s => s.IsSynchronizationEnabled,
                    on => card.Description = on ? Translator.Mobile_AccountCalendar_Syncing : Translator.Android_Settings_Off);
            _calendars.Add(card);
        }
        _calendars.Visibility = _calendars.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;

        if (_added is null) return;
        _added.Clear();
        foreach (var item in VM.CalendarItems.Where(item => item.IsAdded).ToList())
        {
            var remove = ActionCard(item.Name, VM.RemoveCalendarCommand, () => item, destructive: true);
            remove.ContentDescription = $"{Translator.AdditionalCalendars_RemoveTitle}, {item.Name}";
            _added.Add(remove);
        }
        _added.Visibility = _added.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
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

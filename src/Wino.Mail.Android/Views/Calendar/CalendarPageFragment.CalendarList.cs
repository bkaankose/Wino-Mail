using System.Collections.Specialized;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.Android.Views.Calendar;

/// <summary>
/// Calendars added or removed in Settings (holidays, imported files) change only the calendar list; the shared page
/// reloads its range on selection changes. The page reloads the shown range when the list changes, also when it
/// changed while this view was away.
/// </summary>
public sealed partial class CalendarPageFragment
{
    private const string CalendarListStateKey = "calendar-list";

    private readonly List<GroupedAccountCalendarViewModel> _watchedGroups = [];
    private bool _calendarListReloadQueued;

    private void WatchCalendarList(CalendarPageViewModel viewModel)
    {
        var state = viewModel.AccountCalendarStateService;
        if (state.GroupedAccountCalendars is not INotifyCollectionChanged groups) return;

        NotifyCollectionChangedEventHandler changed = (_, _) => QueueCalendarListReload(viewModel);
        void Attach()
        {
            foreach (var group in _watchedGroups) group.AccountCalendars.CollectionChanged -= changed;
            _watchedGroups.Clear();
            foreach (var group in state.GroupedAccountCalendars)
            {
                group.AccountCalendars.CollectionChanged += changed;
                _watchedGroups.Add(group);
            }
        }
        NotifyCollectionChangedEventHandler groupsChanged = (_, _) =>
        {
            Attach();
            QueueCalendarListReload(viewModel);
        };
        groups.CollectionChanged += groupsChanged;
        Attach();
        Bindings.Own(new ActionDisposable(() =>
        {
            groups.CollectionChanged -= groupsChanged;
            foreach (var group in _watchedGroups) group.AccountCalendars.CollectionChanged -= changed;
            _watchedGroups.Clear();
        }));

        if (Entry is { } entry)
        {
            var current = CalendarListSignature(viewModel);
            if (entry.State.TryGetValue(CalendarListStateKey, out var seen) && seen is string previous && previous != current)
                _ = viewModel.ReloadCurrentVisibleRangeAsync();
            entry.State[CalendarListStateKey] = current;
        }
    }

    private void QueueCalendarListReload(CalendarPageViewModel viewModel)
    {
        if (_calendarListReloadQueued || View is not { } view) return;
        _calendarListReloadQueued = true;
        view.Post(() =>
        {
            _calendarListReloadQueued = false;
            if (View is null) return;
            if (Entry is { } entry) entry.State[CalendarListStateKey] = CalendarListSignature(viewModel);
            _ = viewModel.ReloadCurrentVisibleRangeAsync();
        });
    }

    private static string CalendarListSignature(CalendarPageViewModel viewModel)
        => string.Join(',', viewModel.AccountCalendarStateService.AllCalendars.Select(calendar => calendar.Id).Order());
}

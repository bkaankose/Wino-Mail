using Android.Content;
using Android.Views;
using Android.Widget;
using CommunityToolkit.Mvvm.Messaging;
using Google.Android.Material.Button;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Calendar;
using Wino.Presentation.Android;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.Android.Views.Calendar;

/// <summary>
/// Medium and expanded widths (canvas board CalendarTablet; Windows CalendarPage and its title bar): the top app bar with
/// New event and Print in the overflow, the period header (previous, next, the range text, Today, Day · Week · Month · Year) and
/// the Windows calendar surface. The Week segment opens the remembered week view (Week or Work week) and carries a menu that
/// switches between them: a tap while a week view shows, or a long press, opens it. A tile tap opens the details in the shell's details pane; a tap on empty time opens the event
/// composer for that slot through the shared quick event range (the Windows quick event's "More details").
/// </summary>
public sealed partial class CalendarPageFragment
{
    private static readonly CalendarDisplayType[] SurfaceTypes = [CalendarDisplayType.Day, CalendarDisplayType.Week, CalendarDisplayType.Month, CalendarDisplayType.Year];
    private const int MenuNewEvent = 20;
    private const int MenuWeek = 21;
    private const int MenuWorkWeek = 22;

    private WinoCalendarSurfaceView? _surface;
    private MaterialButtonToggleGroup? _types;
    private MaterialButton? _weekButton;
    private CalendarDisplayType _surfaceType = CalendarDisplayType.Week;
    private bool _applyingTypes;
    private bool _weekJustChecked;

    private void BuildSurface(View view, Context context, CalendarPageViewModel viewModel)
    {
        BuildSurfaceCore(view, context);
        _types = view.FindViewById<MaterialButtonToggleGroup>(Resource.Id.calendar_types);
        if (_surface is null) return;
        _refresh?.SetOnChildScrollUpCallback(new ScrollUpCallback(() => _surface?.CanScrollUp ?? false));

        if (_toolbar is not null)
        {
            _toolbar.Menu.Clear();
            var add = _toolbar.Menu.Add(0, MenuNewEvent, 0, Translator.CalendarEventCompose_NewEventButton);
            add?.SetIcon(WinoIcons.Drawable(context, WinoIconGlyph.Add, WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph), WinoColors.SecondaryText(context)));
            add?.SetShowAsAction(ShowAsAction.Always);
            if (viewModel.CanPrintCalendar) _toolbar.Menu.Add(0, MenuPrint, 1, Translator.MailOperation_Print);
            _toolbar.MenuItemClick += (_, args) =>
            {
                switch (args.Item?.ItemId)
                {
                    case MenuNewEvent: NewEvent(); break;
                    case MenuPrint: PrintCalendar(); break;
                }
            };
        }

        ConfigureHeaderButton(view, context, Resource.Id.calendar_previous, WinoIconGlyph.ArrowLeft, Translator.Accessibility_PreviousCalendarPeriod, () => NavigatePeriods(-1));
        ConfigureHeaderButton(view, context, Resource.Id.calendar_next, WinoIconGlyph.ArrowRight, Translator.Accessibility_NextCalendarPeriod, () => NavigatePeriods(1));
        if (view.FindViewById<MaterialButton>(Resource.Id.calendar_today) is { } today)
        {
            today.Text = Translator.Today;
            today.Click += (_, _) => GoToday();
        }

        if (_types is not null)
        {
            var inflater = LayoutInflater.From(context);
            foreach (var type in SurfaceTypes)
            {
                if (inflater?.Inflate(Resource.Layout.mail_pivot_segment, _types, false) is not MaterialButton button) continue;
                button.Id = View.GenerateViewId();
                button.Text = type switch
                {
                    CalendarDisplayType.Day => Translator.CalendarTypeSelector_Day,
                    CalendarDisplayType.Month => Translator.CalendarTypeSelector_Month,
                    CalendarDisplayType.Year => Translator.CalendarTypeSelector_Year,
                    _ => Translator.CalendarTypeSelector_Week
                };
                button.Tag = (int)type;
                WinoMaterialAccent.TintM3Segment(button);
                if (type == CalendarDisplayType.Week) ConfigureWeekButton(context, button);
                _types.AddView(button);
            }
            var listener = new TypeListener(this);
            _types.AddOnButtonCheckedListener(listener);
            Bindings.Own(new ActionDisposable(() => _types?.RemoveOnButtonCheckedListener(listener)));
        }

    }

    /// <summary>The Week segment keeps a trailing chevron for its menu, so it shows its selection by the fill alone.</summary>
    private void ConfigureWeekButton(Context context, MaterialButton button)
    {
        _weekButton = button;
        button.IconGravity = MaterialButton.IconGravityTextEnd;
        button.Icon = WinoIcons.Drawable(context, WinoIconGlyph.ChevronDown, WinoTokens.Dp(context, Resource.Dimension.wino_glyph_s), WinoColors.SecondaryText(context));
        EventHandler click = (_, _) => WeekButtonClicked();
        EventHandler<View.LongClickEventArgs> longClick = (_, args) =>
        {
            args.Handled = true;
            ShowWeekMenu();
        };
        button.Click += click;
        button.LongClick += longClick;
        Bindings.Own(new ActionDisposable(() =>
        {
            button.Click -= click;
            button.LongClick -= longClick;
        }));
        ApplyWeekButton();
    }

    private bool IsWeekTypeShown => _surfaceType is CalendarDisplayType.Week or CalendarDisplayType.WorkWeek;

    private CalendarDisplayType DisplayedWeekType
        => IsWeekTypeShown ? _surfaceType : ViewModel?.WeekViewType == CalendarDisplayType.WorkWeek ? CalendarDisplayType.WorkWeek : CalendarDisplayType.Week;

    private void WeekButtonClicked()
    {
        if (_weekJustChecked)
        {
            _weekJustChecked = false;
            return;
        }
        ShowWeekMenu();
    }

    private void ShowWeekMenu()
    {
        if (_weekButton?.Context is not { } context || _types is { Enabled: false }) return;
        var popup = new PopupMenu(context, _weekButton);
        if (popup.Menu is not { } menu) return;
        bool workWeek = DisplayedWeekType == CalendarDisplayType.WorkWeek;
        menu.Add(1, MenuWeek, 0, Translator.CalendarTypeSelector_Week)?.SetChecked(!workWeek);
        menu.Add(1, MenuWorkWeek, 1, Translator.CalendarTypeSelector_WorkWeek)?.SetChecked(workWeek);
        menu.SetGroupCheckable(1, true, true);
        popup.MenuItemClick += (_, args) =>
        {
            var type = args.Item?.ItemId == MenuWorkWeek ? CalendarDisplayType.WorkWeek : CalendarDisplayType.Week;
            if (ViewModel is { } viewModel) viewModel.WeekViewType = type;
            RequestDisplayType(type);
            ApplyWeekButton();
        };
        popup.Show();
    }

    private void ApplyWeekButton()
    {
        if (_weekButton is null) return;
        var text = DisplayedWeekType == CalendarDisplayType.WorkWeek ? Translator.CalendarTypeSelector_WorkWeek : Translator.CalendarTypeSelector_Week;
        _weekButton.Text = text;
        _weekButton.ContentDescription = text;
    }

    /// <summary>The calendar surface every width shares: tiles, today, tile taps (details) and empty-slot taps.</summary>
    private void BuildSurfaceCore(View view, Context context)
    {
        _surface = view.FindViewById<WinoCalendarSurfaceView>(Resource.Id.calendar_surface);
        if (_surface is null) return;
        _surface.TileFactory = (item, date) => CalendarTiles.Map(context, item, date, ViewModel?.CurrentSettings);
        _surface.Today = () => TodayDate;
        _surface.ItemClicked += (_, args) => { if (args.Item is CalendarItemViewModel item) SelectItem(item); };
        _surface.SlotClicked += (_, args) =>
        {
            if (IsPhone) PhoneSlotClicked(args);
            else OpenComposerAt(args.Start, args.IsAllDay);
        };
        _surface.PeriodSettled += SurfacePeriodSettled;
        _surface.ViewportPeriodChanged += SurfaceViewportPeriodChanged;
    }

    /// <summary>Glides the rail by whole periods; before the surface shows a period the shell steps instead.</summary>
    private void NavigatePeriods(int direction)
    {
        if (!IsYear && _surface?.NavigatePeriods(direction) == true) return;
        if (direction < 0) GoPrevious();
        else GoNext();
    }

    /// <summary>
    /// The rail settled on a period the view model has not loaded; the view model answers through CurrentVisibleRange,
    /// which confirms the position without moving the rail again.
    /// </summary>
    private void SurfacePeriodSettled(object? sender, CalendarPeriodEventArgs args)
        => WeakReferenceMessenger.Default.Send(new LoadCalendarMessage(new CalendarDisplayRequest(args.DisplayType, args.AnchorDate)));

    /// <summary>While the rail moves the title names the period nearest to the viewport; the view model writes the same text once it loads.</summary>
    private void SurfaceViewportPeriodChanged(object? sender, CalendarPeriodEventArgs args)
    {
        if (ViewModel is { } viewModel) ShowRangeText(viewModel.FormatRangeText(args.DisplayType, args.AnchorDate), viewModel.FormatWeekNumberText(args.DisplayType, args.AnchorDate));
    }

    private void ConfigureHeaderButton(View view, Context context, int id, WinoIconGlyph glyph, string description, Action action)
    {
        if (view.FindViewById<WinoIconView>(id) is not { } button) return;
        button.Icon = glyph;
        button.GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_glyph_m);
        button.ContentDescription = description;
        button.Clickable = true;
        button.Click += (_, _) => action();
    }

    /// <summary>The Windows quick event's "More details": the slot's range goes to the full composer.</summary>
    private void OpenComposerAt(DateTime start, bool isAllDay)
    {
        if (ViewModel is not { } viewModel || !viewModel.CanBeginQuickEvent) return;
        viewModel.BeginQuickEvent(start, null, isAllDay);
        if (viewModel.GoToEventComposePageCommand.CanExecute(null)) viewModel.GoToEventComposePageCommand.Execute(null);
    }

    private void SurfaceRangeChanged(VisibleDateRange? range)
    {
        if (_surface is null || !FilterSurfaceRange(range)) return;
        _surface.VisibleRange = range;
    }

    private void SurfaceSettingsChanged(CalendarSettings? settings)
    {
        if (_surface is not null) _surface.Settings = settings;
    }

    private void SurfaceRangeTextChanged(Java.Lang.ICharSequence text, string description)
    {
        // The range leads the period header (the search bar took the app bar title's place).
        if (View?.FindViewById<TextView>(Resource.Id.calendar_range) is not { } range) return;
        range.TextFormatted = text;
        range.ContentDescription = description;
    }

    private void SurfaceItemsChanged()
    {
        if (_surface is null || ViewModel is not { } viewModel) return;
        _surface.Items = viewModel.CalendarItems;
    }

    private void SurfaceSelectionChanged() => _surface?.RefreshTiles();

    private void SurfaceReadinessChanged(bool blocked)
    {
        if (_types is not null) _types.Enabled = !blocked;
    }

    private void SurfaceDisplayTypeChanged(CalendarDisplayType type)
    {
        _surfaceType = type;
        if (_types is null) return;
        var segment = type == CalendarDisplayType.WorkWeek ? CalendarDisplayType.Week : type;
        _applyingTypes = true;
        try
        {
            for (int index = 0; index < _types.ChildCount; index++)
            {
                if (_types.GetChildAt(index) is not MaterialButton button || button.Tag is not Java.Lang.Integer tag) continue;
                bool selected = tag.IntValue() == (int)segment;
                if (selected) _types.Check(button.Id);
                if (ReferenceEquals(button, _weekButton)) continue;
                button.Icon = selected && _types.Context is { } context ? AndroidX.Core.Content.ContextCompat.GetDrawable(context, Resource.Drawable.wino_ic_check) : null;
            }
        }
        finally { _applyingTypes = false; }
        ApplyWeekButton();
    }

    private void TypeChecked(MaterialButtonToggleGroup? group, int checkedId, bool isChecked)
    {
        if (_applyingTypes || !isChecked || group?.FindViewById<MaterialButton>(checkedId) is not { Tag: Java.Lang.Integer tag } button) return;
        var type = (CalendarDisplayType)tag.IntValue();
        if (ReferenceEquals(button, _weekButton))
        {
            _weekJustChecked = true;
            type = DisplayedWeekType;
        }
        RequestDisplayType(type);
    }

    private sealed class TypeListener(CalendarPageFragment owner) : Java.Lang.Object, MaterialButtonToggleGroup.IOnButtonCheckedListener
    {
        public void OnButtonChecked(MaterialButtonToggleGroup? group, int checkedId, bool isChecked) => owner.TypeChecked(group, checkedId, isChecked);
    }

    private sealed class ScrollUpCallback(Func<bool> canScrollUp) : Java.Lang.Object, AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout.IOnChildScrollUpCallback
    {
        public bool CanChildScrollUp(AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout parent, View? child) => canScrollUp();
    }
}

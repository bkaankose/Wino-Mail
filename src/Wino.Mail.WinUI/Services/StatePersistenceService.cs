using System;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.WinUI.Models;

namespace Wino.Mail.WinUI.Services;

/// <summary>
/// The shared state contract over the Windows shell windows. The mode, the titles and the reader flags belong to each
/// window (<see cref="ShellWindowState"/>); this service reads and writes them for callers that know no window, and
/// raises no change notification for them. Windows code listens to its own window's state instead.
/// </summary>
public partial class StatePersistenceService : ObservableObject, IStatePersistanceService
{
    public event EventHandler<string?>? StatePropertyChanged;

    private const string OpenPaneLengthKey = nameof(OpenPaneLengthKey);
    private const string MailListPaneLengthKey = nameof(MailListPaneLengthKey);
    private const string AppModeTitleKey = nameof(AppModeTitle);

    private readonly IConfigurationService _configurationService;
    private readonly IServiceProvider _services;
    private ShellWindowRegistry? _shellWindows;

    // The last values written, returned while no shell window exists.
    private readonly ShellWindowState _lastKnownState = new();

    public StatePersistenceService(IConfigurationService configurationService, IServiceProvider services)
    {
        _configurationService = configurationService;
        _services = services;

        _openPaneLength = _configurationService.Get(OpenPaneLengthKey, 340d);
        _mailListPaneLength = _configurationService.Get(MailListPaneLengthKey, 420d);
        _lastKnownState.AppModeTitle = Wino.NotificationHost.Contracts.ReleaseIdentity.Current.DisplayNames["Mail"];
        _calendarDisplayType = EnsureValidCalendarDisplayType(_configurationService.Get(nameof(CalendarDisplayType), CalendarDisplayType.Week));
        _dayDisplayCount = _configurationService.Get(nameof(DayDisplayCount), 1);

        PropertyChanged += ServicePropertyChanged;
    }

    private ShellWindowRegistry ShellWindows => _shellWindows ??= _services.GetRequiredService<ShellWindowRegistry>();

    private ShellWindowState CurrentState => ShellWindows.Current?.State ?? _lastKnownState;

    // Only the mail mode's view models and pages write the reader flags and the folder subtitle, so they go to the
    // window that shows Mail. Without one the value is dropped, never written into another mode's window.
    private ShellWindowState? MailState => ShellWindows.Find(WinoApplicationMode.Mail)?.State;

    private void ServicePropertyChanged(object? sender, PropertyChangedEventArgs e) => StatePropertyChanged?.Invoke(this, e?.PropertyName ?? string.Empty);

    public WinoApplicationMode ApplicationMode
    {
        get => CurrentState.Mode;
        set
        {
            _lastKnownState.Mode = value;
            CurrentState.Mode = value;
        }
    }

    public bool IsModeShown(WinoApplicationMode mode) => ShellWindows.Find(mode) != null;

    public bool IsEventDetailsVisible
    {
        get => CurrentState.IsEventDetailsVisible;
        set
        {
            _lastKnownState.IsEventDetailsVisible = value;
            CurrentState.IsEventDetailsVisible = value;
        }
    }

    public bool IsReadingMail
    {
        get => (MailState ?? _lastKnownState).IsReadingMail;
        set
        {
            _lastKnownState.IsReadingMail = value;

            if (MailState is { } state)
                state.IsReadingMail = value;
        }
    }

    private bool shouldShiftMailRenderingDesign;

    public bool ShouldShiftMailRenderingDesign
    {
        get { return shouldShiftMailRenderingDesign; }
        set { shouldShiftMailRenderingDesign = value; }
    }

    public bool IsReaderNarrowed
    {
        get => (MailState ?? _lastKnownState).IsReaderNarrowed;
        set
        {
            _lastKnownState.IsReaderNarrowed = value;

            if (MailState is { } state)
                state.IsReaderNarrowed = value;
        }
    }

    public string CoreWindowTitle
    {
        get => CurrentState.CoreWindowTitle;
        set
        {
            _lastKnownState.CoreWindowTitle = value;

            if (MailState is { } state)
                state.CoreWindowTitle = value;
        }
    }

    public string AppModeTitle
    {
        get => CurrentState.AppModeTitle;
        set
        {
            _lastKnownState.AppModeTitle = value;
            CurrentState.AppModeTitle = value;
            _configurationService.Set(AppModeTitleKey, value);
        }
    }

    private double _openPaneLength;
    public double OpenPaneLength
    {
        get => _openPaneLength;
        set
        {
            if (SetProperty(ref _openPaneLength, value))
            {
                _configurationService.Set(OpenPaneLengthKey, value);
            }
        }
    }

    private double _mailListPaneLength;
    public double MailListPaneLength
    {
        get => _mailListPaneLength;
        set
        {
            if (SetProperty(ref _mailListPaneLength, value))
            {
                _configurationService.Set(MailListPaneLengthKey, value);
            }
        }
    }

    private CalendarDisplayType _calendarDisplayType;
    public CalendarDisplayType CalendarDisplayType
    {
        get => _calendarDisplayType;
        set
        {
            var validValue = EnsureValidCalendarDisplayType(value);

            if (SetProperty(ref _calendarDisplayType, validValue))
            {
                _configurationService.Set(nameof(CalendarDisplayType), validValue);
            }
        }
    }

    private int _dayDisplayCount;
    public int DayDisplayCount
    {
        get => _dayDisplayCount;
        set
        {
            if (SetProperty(ref _dayDisplayCount, value))
            {
                _configurationService.Set(nameof(DayDisplayCount), value);
            }
        }
    }

    private static CalendarDisplayType EnsureValidCalendarDisplayType(CalendarDisplayType displayType)
    {
        return Enum.IsDefined(typeof(CalendarDisplayType), displayType)
            ? displayType
            : CalendarDisplayType.Week;
    }
}

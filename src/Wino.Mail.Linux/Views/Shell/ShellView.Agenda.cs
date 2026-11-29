using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Mail.Linux.Views.Extras;
using Wino.Mail.ViewModels.Calendar;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Shell;

/// <summary>
/// The Agenda (Windows ShellSidePaneHost with <c>ShellSidePaneKind.Agenda</c>): the header button shows in every mode
/// while Calendar settings turn the pane on and Calendar is available; the panel takes the trailing pane, where it replaces the Daily
/// briefing, as one side pane at a time on Windows. The ViewModel follows the setting for the shell's lifetime in a scope
/// of its own; the panel is built on first use and released with the shell.
/// </summary>
internal sealed partial class ShellView
{
    private enum TrailingPane { None, Briefing, Agenda }

    private TrailingPane _trailingPane;
    private WinoApplicationMode? _trailingPaneMode;
    private IServiceScope? _agendaScope;
    private AgendaPaneViewModel? _agendaViewModel;
    private AgendaPanel? _agendaPanel;
    private EventHandler? _agendaAvailabilityChanged;

    private bool IsAgendaShown => _layout.IsTrailingPanelShown && _trailingPane == TrailingPane.Agenda;

    private bool IsAgendaOffered => _agendaViewModel is { IsAvailable: true };

    private void WireAgenda()
    {
        _header.AgendaRequested += ToggleAgenda;
        _agendaScope = _services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        var viewModel = _agendaScope.ServiceProvider.GetRequiredService<AgendaPaneViewModel>();
        _agendaViewModel = viewModel;
        _agendaAvailabilityChanged = (_, _) => RunOnUI(ApplyAgenda);
        viewModel.AvailabilityChanged += _agendaAvailabilityChanged;
        viewModel.FollowAvailability();
        ApplyAgenda();
    }

    internal void ToggleAgenda()
    {
        if (IsReleased || !IsAgendaOffered || _agendaViewModel is not { } viewModel) return;
        if (IsAgendaShown)
        {
            _layout.ShowTrailingPanel(false);
            return;
        }
        _agendaPanel ??= new AgendaPanel(viewModel, Dispatcher, () => RunOnUI(CloseAgenda), ReportError);
        ShowTrailingPane(TrailingPane.Agenda, _agendaPanel.Root);
        MainLoop.Post(() =>
        {
            if (!IsReleased && IsAgendaShown) _agendaPanel?.FocusFirst();
        });
    }

    /// <summary>A trailing pane opened over one mode's page closes when another mode replaces that page, as on Windows.</summary>
    private void CloseTrailingPaneOnModeChange(WinoApplicationMode mode)
    {
        var previous = _trailingPaneMode;
        _trailingPaneMode = mode;
        if (IsReleased || previous is null || previous == mode || !_layout.IsTrailingPanelShown) return;
        _layout.ShowTrailingPanel(false);
    }

    private void CloseAgenda()
    {
        if (!IsReleased && IsAgendaShown) _layout.ShowTrailingPanel(false);
    }

    private void ApplyAgenda()
    {
        if (IsReleased) return;
        var offered = IsAgendaOffered;
        if (!offered && IsAgendaShown) _layout.ShowTrailingPanel(false);
        _header.SetAgenda(offered, IsAgendaShown);
    }

    /// <summary>Puts <paramref name="panel"/> into the trailing pane and shows it; a pane shown there before is closed first.</summary>
    private void ShowTrailingPane(TrailingPane pane, Gtk.Widget panel)
    {
        var wasShown = _layout.IsTrailingPanelShown;
        var previous = _trailingPane;
        if (wasShown && previous != pane) SetTrailingPaneShown(previous, false);
        _trailingPane = pane;
        _layout.SetTrailingPanel(panel);
        if (wasShown)
        {
            SetTrailingPaneShown(pane, true);
            ApplyBriefing();
            ApplyAgenda();
            return;
        }
        _layout.ShowTrailingPanel(true);
    }

    private void TrailingShownChanged(bool shown)
    {
        SetTrailingPaneShown(_trailingPane, shown);
        ApplyBriefing();
        ApplyAgenda();
    }

    private void SetTrailingPaneShown(TrailingPane pane, bool shown)
    {
        switch (pane)
        {
            case TrailingPane.Briefing: (_briefing as Infrastructure.DailyBriefingPresenter)?.Panel?.SetShown(shown); break;
            case TrailingPane.Agenda: _agendaPanel?.SetShown(shown); break;
        }
    }

    private void ReleaseAgenda()
    {
        if (_agendaViewModel is { } viewModel && _agendaAvailabilityChanged is { } changed) viewModel.AvailabilityChanged -= changed;
        _agendaAvailabilityChanged = null;
        if (_trailingPane == TrailingPane.Agenda) _layout.SetTrailingPanel(null);
        _agendaPanel?.Dispose();
        _agendaPanel = null;
        _agendaViewModel = null;
        _agendaScope?.Dispose();
        _agendaScope = null;
    }

#if DEBUG
    internal bool DebugAgendaShown => IsAgendaShown;

    internal bool DebugAgendaOffered => IsAgendaOffered;

    internal AgendaPanel? DebugAgendaPanel => _agendaPanel;

    internal AgendaPaneViewModel? DebugAgendaViewModel => _agendaViewModel;
#endif
}

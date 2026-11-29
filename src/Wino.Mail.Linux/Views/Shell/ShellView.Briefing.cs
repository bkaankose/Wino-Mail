using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.Linux.Infrastructure;

namespace Wino.Mail.Linux.Views.Shell;

/// <summary>
/// The Daily briefing panel in the shell's trailing pane (macOS WinoAppShellViewController ObserveBriefing /
/// ToggleBriefing): the header button, the app action and <see cref="DailyBriefingOpenRequested"/> open it; the panel
/// loads while shown and marks the briefing viewed when it closes. The panel belongs to the presenter and outlives the shell.
/// </summary>
internal sealed partial class ShellView
{
    private Gtk.Widget? _briefingPanel;

    private void WireBriefing()
    {
        _header.BriefingRequested += _ => ToggleBriefing();
        _layout.TrailingPanelShownChanged += TrailingShownChanged;
        Subscribe<DailyBriefingOpenRequested>(_ => OpenBriefing());
    }

    private bool IsBriefingShown => _layout.IsTrailingPanelShown && _trailingPane == TrailingPane.Briefing;

    internal void ToggleBriefing()
    {
        if (IsReleased || _briefing is not { IsAvailable: true } presenter) return;
        if (IsBriefingShown)
        {
            _layout.ShowTrailingPanel(false);
            return;
        }
        _briefingPanel ??= presenter.CreatePanel(() => RunOnUI(() =>
        {
            if (IsBriefingShown) _layout.ShowTrailingPanel(false);
        }));
        ShowTrailingPane(TrailingPane.Briefing, _briefingPanel);
    }

    private void OpenBriefing()
    {
        if (IsReleased || _briefing is not { IsAvailable: true }) return;
        if (_modes.ActiveMode != WinoApplicationMode.Mail && !_navigation.ChangeApplicationMode(WinoApplicationMode.Mail)) return;
        (Root.GetRoot() as Gtk.Window)?.Present();
        // A mode switch settles on the next turn; the panel opens after it.
        Wino.Presentation.Linux.MainLoop.Post(() =>
        {
            if (!IsReleased && !IsBriefingShown) ToggleBriefing();
        });
    }

    private void ReleaseBriefing()
    {
        _layout.TrailingPanelShownChanged -= TrailingShownChanged;
        (_briefing as DailyBriefingPresenter)?.Panel?.SetShown(false);
        // The presenter keeps the panel for the next shell, so it must leave this layout.
        _layout.SetTrailingPanel(null);
        _briefingPanel = null;
    }

#if DEBUG
    internal bool DebugBriefingShown => IsBriefingShown;

    internal bool DebugBriefingOverlay => _layout.IsTrailingPanelOverlay;
#endif
}

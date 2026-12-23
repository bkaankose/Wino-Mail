using System;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Serilog;
using Windows.System;
using Windows.UI.ViewManagement;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.ViewModels.Shell;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// Slides one side pane at a time over the shell. There is no visible scrim; a click outside the pane closes it.
/// A new pane is a <see cref="ShellSidePaneKind"/> value, an <see cref="IShellSidePane"/> child in the XAML and a
/// case in <see cref="GetPane"/>.
/// </summary>
public sealed partial class ShellSidePaneHost : UserControl
{
    private const double SlideDurationMilliseconds = 300;
    private const double MaximumPanelWidth = 400;

    // Height above the shell, so the ThemeShadow actually casts.
    private const float PanelElevation = 32;

    private static readonly ShellSidePaneKind[] Kinds = Enum.GetValues<ShellSidePaneKind>();

    private readonly UISettings _uiSettings = new();
    private CompositionScopedBatch? _closingBatch;

    // The open items briefing replaces the daily briefing only while its hidden switch is on; off, it is never created.
    private readonly BriefingOpenItemsPanel? _openItemsPane;

    public ShellSidePaneHost()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
        if (BriefingOpenItemsSwitch.IsOn)
        {
            _openItemsPane = new BriefingOpenItemsPanel { Visibility = Visibility.Collapsed };
            _openItemsPane.CloseRequested += PaneCloseRequested;
            PanelRoot.Children.Add(_openItemsPane);
        }
    }

    public ShellSidePaneKind? ActivePane { get; private set; }

    public event EventHandler? ActivePaneChanged;

    public event EventHandler? PaneAvailabilityChanged;

    /// <summary>Raised after Esc closed a pane, so the shell can return focus to the button that opened it.</summary>
    public event EventHandler<ShellSidePaneKind>? PaneDismissedByKeyboard;

    public bool IsAvailable(ShellSidePaneKind kind)
        => kind != ShellSidePaneKind.Agenda || AgendaPane.ViewModel.IsAvailable;

    public async Task OpenAsync(ShellSidePaneKind kind)
    {
        if (ActivePane == kind) return;

        var wasOpen = ActivePane is not null;
        if (ActivePane is { } previous)
            GetPane(previous).OnPaneClosed();

        ActivePane = kind;
        DismissLayer.IsHitTestVisible = true;
        _closingBatch = null;
        ShowOnly(kind);
        ActivePaneChanged?.Invoke(this, EventArgs.Empty);

        if (!wasOpen)
            Visibility = Visibility.Visible;

        UpdateLayout();
        if (!wasOpen)
            AnimateTranslation(0);

        GetPane(kind).FocusFirst();

        try
        {
            await GetPane(kind).OnPaneOpenedAsync();
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Failed to open the {Pane} side pane.", kind);
        }
    }

    public void Close(ShellSidePaneKind kind)
    {
        if (ActivePane == kind) Close();
    }

    public void Close()
    {
        if (ActivePane is not { } closing) return;

        ActivePane = null;
        DismissLayer.IsHitTestVisible = false;
        GetPane(closing).OnPaneClosed();
        ActivePaneChanged?.Invoke(this, EventArgs.Empty);

        var visual = GetVisual();
        if (!_uiSettings.AnimationsEnabled)
        {
            SetTranslation(PanelWidth());
            Visibility = Visibility.Collapsed;
            return;
        }

        var closingBatch = visual.Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        _closingBatch = closingBatch;
        closingBatch.Completed += (_, _) =>
        {
            if (ReferenceEquals(_closingBatch, closingBatch))
                _closingBatch = null;
            if (ActivePane is null) Visibility = Visibility.Collapsed;
        };
        AnimateTranslation(PanelWidth());
        closingBatch.End();
    }

    public Task ToggleAsync(ShellSidePaneKind kind)
    {
        if (ActivePane != kind) return OpenAsync(kind);

        Close();
        return Task.CompletedTask;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(PanelRoot, true);
        if (ActualWidth > 0) PanelRoot.Width = Math.Min(MaximumPanelWidth, ActualWidth);
        if (ActivePane is null) SetTranslation(PanelWidth());
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width <= 0) return;

        PanelRoot.Width = Math.Min(MaximumPanelWidth, e.NewSize.Width);
        if (ActivePane is null && _closingBatch is null) SetTranslation((float)PanelRoot.Width);
    }

    private void PanelKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape || ActivePane is not { } kind) return;

        e.Handled = true;
        Close();
        PaneDismissedByKeyboard?.Invoke(this, kind);
    }

    private void DismissLayerTapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        Close();
    }

    private void PaneCloseRequested(object? sender, EventArgs e)
    {
        foreach (var kind in Kinds)
        {
            if (ReferenceEquals(GetPane(kind), sender))
                Close(kind);
        }
    }

    private void PaneAvailabilityChangedInternal(object? sender, EventArgs e)
        => PaneAvailabilityChanged?.Invoke(this, EventArgs.Empty);

    private IShellSidePane GetPane(ShellSidePaneKind kind) => kind switch
    {
        ShellSidePaneKind.DailyBriefing => _openItemsPane ?? (IShellSidePane)DailyBriefingPane,
        ShellSidePaneKind.Agenda => AgendaPane,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private void ShowOnly(ShellSidePaneKind kind)
    {
        DailyBriefingPane.Visibility = kind == ShellSidePaneKind.DailyBriefing && _openItemsPane is null ? Visibility.Visible : Visibility.Collapsed;
        if (_openItemsPane is not null)
            _openItemsPane.Visibility = kind == ShellSidePaneKind.DailyBriefing ? Visibility.Visible : Visibility.Collapsed;
        AgendaPane.Visibility = kind == ShellSidePaneKind.Agenda ? Visibility.Visible : Visibility.Collapsed;
    }

    private float PanelWidth() => (float)(PanelRoot.ActualWidth > 0 ? PanelRoot.ActualWidth : PanelRoot.Width);

    private Visual GetVisual() => ElementCompositionPreview.GetElementVisual(PanelRoot);

    private void SetTranslation(float x)
    {
        var visual = GetVisual();
        visual.Properties.StopAnimation("Translation");
        visual.Properties.InsertVector3("Translation", new Vector3(x, 0, PanelElevation));
    }

    private void AnimateTranslation(float targetX)
    {
        if (!_uiSettings.AnimationsEnabled)
        {
            SetTranslation(targetX);
            return;
        }

        var visual = GetVisual();
        var compositor = visual.Compositor;
        var animation = compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(1, new Vector3(targetX, 0, PanelElevation),
            compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
        animation.Duration = TimeSpan.FromMilliseconds(SlideDurationMilliseconds);
        visual.Properties.StartAnimation("Translation", animation);
    }
}

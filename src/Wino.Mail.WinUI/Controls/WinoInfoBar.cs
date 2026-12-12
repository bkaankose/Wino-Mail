using System;
using System.Numerics;
using CommunityToolkit.WinUI;
using CommunityToolkit.WinUI.Animations;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.WinUI.Controls;

public partial class WinoInfoBar : InfoBar
{
    public static readonly DependencyProperty AnimationTypeProperty = DependencyProperty.Register(nameof(AnimationType), typeof(InfoBarAnimationType), typeof(WinoInfoBar), new PropertyMetadata(InfoBarAnimationType.SlideFromRightToLeft));
    public static readonly DependencyProperty DismissIntervalProperty = DependencyProperty.Register(nameof(DismissInterval), typeof(int), typeof(WinoInfoBar), new PropertyMetadata(5, new PropertyChangedCallback(OnDismissIntervalChanged)));

    public InfoBarAnimationType AnimationType
    {
        get { return (InfoBarAnimationType)GetValue(AnimationTypeProperty); }
        set { SetValue(AnimationTypeProperty, value); }
    }

    public int DismissInterval
    {
        get { return (int)GetValue(DismissIntervalProperty); }
        set { SetValue(DismissIntervalProperty, value); }
    }

    /// <summary>
    /// When false, the bar is announced once when it opens and closing it is silent
    /// (see <see cref="InfoBarLiveAutomationPeer"/>). Read when the automation peer is created,
    /// so set it in XAML.
    /// </summary>
    [GeneratedDependencyProperty(DefaultValue = true)]
    public partial bool AnnouncesDismissal { get; set; }

    private readonly DispatcherTimer _dispatcherTimer = new DispatcherTimer();

    public WinoInfoBar()
    {
        RegisterPropertyChangedCallback(IsOpenProperty, IsOpenChanged);

        _dispatcherTimer.Interval = TimeSpan.FromSeconds(DismissInterval);
    }

    private static void OnDismissIntervalChanged(DependencyObject obj, DependencyPropertyChangedEventArgs args)
    {
        if (obj is WinoInfoBar bar)
        {
            bar.UpdateInterval(bar.DismissInterval);
        }
    }

    private void UpdateInterval(int seconds) => _dispatcherTimer.Interval = TimeSpan.FromSeconds(seconds);

    protected override AutomationPeer OnCreateAutomationPeer()
        => AnnouncesDismissal ? base.OnCreateAutomationPeer() : new InfoBarLiveAutomationPeer(this);

    private async void IsOpenChanged(DependencyObject sender, DependencyProperty dp)
    {
        if (sender is WinoInfoBar control)
        {
            if (!control.IsOpen)
            {
                _dispatcherTimer.Stop();
                _dispatcherTimer.Tick -= TimerTick;
                return;
            }

            Opacity = 1;

            if (!AnnouncesDismissal)
                InfoBarLiveAutomationPeer.AnnounceOpened(this);

            _dispatcherTimer.Stop();
            _dispatcherTimer.Tick -= TimerTick;

            // A zero interval keeps the bar until its owner or the user closes it.
            if (DismissInterval > 0)
            {
                _dispatcherTimer.Tick += TimerTick;
                _dispatcherTimer.Start();
            }

            // Slide from right.
            if (AnimationType == InfoBarAnimationType.SlideFromRightToLeft)
            {
                await AnimationBuilder.Create().Translation(new Vector3(0, 0, 0), new Vector3(150, 0, 0), null, TimeSpan.FromSeconds(0.5)).StartAsync(this);
            }
            else if (AnimationType == InfoBarAnimationType.SlideFromBottomToTop)
            {
                await AnimationBuilder.Create().Translation(new Vector3(0, 0, 0), new Vector3(0, 50, 0), null, TimeSpan.FromSeconds(0.5)).StartAsync(this);
            }
        }
    }

    private async void TimerTick(object? sender, object e)
    {
        _dispatcherTimer.Stop();
        _dispatcherTimer.Tick -= TimerTick;

        if (AnimationType == InfoBarAnimationType.SlideFromRightToLeft)
        {
            await AnimationBuilder.Create().Translation(new Vector3((float)ActualWidth, 0, 0), new Vector3(0, 0, 0), null, TimeSpan.FromSeconds(0.5)).StartAsync(this);
        }
        else if (AnimationType == InfoBarAnimationType.SlideFromBottomToTop)
        {
            await AnimationBuilder.Create().Translation(new Vector3(0, (float)ActualHeight, 0), new Vector3(0, 0, 0), null, TimeSpan.FromSeconds(0.5)).StartAsync(this);
        }

        IsOpen = false;
    }
}

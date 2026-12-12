using System;
using System.Numerics;
using CommunityToolkit.WinUI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;
using Wino.Mail.ViewModels.Suggestions;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// The suggestion pills of one box (<see cref="SuggestionPillSet"/>). A pill that arrives pops in the way a popup
/// opens; pills that stay while the user types keep their element and do not animate again.
/// </summary>
public sealed partial class SuggestionPillBar : UserControl
{
    private static readonly TimeSpan EntranceDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan EntranceStagger = TimeSpan.FromMilliseconds(40);

    private readonly UISettings _uiSettings = new();

    [GeneratedDependencyProperty]
    public partial SuggestionPillSet? Source { get; set; }

    public SuggestionPillBar()
    {
        InitializeComponent();
    }

    private void PillsRepeater_ElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (!_uiSettings.AnimationsEnabled)
            return;

        PlayEntrance(args.Element, args.Index);
    }

    private static void PlayEntrance(UIElement element, int index)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;

        var center = compositor.CreateExpressionAnimation("Vector3(this.Target.Size.X / 2, this.Target.Size.Y / 2, 0)");
        visual.StartAnimation(nameof(Visual.CenterPoint), center);

        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
        var delay = EntranceStagger * index;

        var opacity = compositor.CreateScalarKeyFrameAnimation();
        opacity.InsertKeyFrame(0f, 0f);
        opacity.InsertKeyFrame(1f, 1f, easing);
        opacity.Duration = EntranceDuration;
        opacity.DelayTime = delay;
        opacity.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0f, new Vector3(0.85f, 0.85f, 1f));
        scale.InsertKeyFrame(1f, Vector3.One, easing);
        scale.Duration = EntranceDuration;
        scale.DelayTime = delay;
        scale.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

        var rise = compositor.CreateVector3KeyFrameAnimation();
        rise.InsertKeyFrame(0f, new Vector3(0f, 6f, 0f));
        rise.InsertKeyFrame(1f, Vector3.Zero, easing);
        rise.Duration = EntranceDuration;
        rise.DelayTime = delay;
        rise.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

        visual.StartAnimation(nameof(Visual.Opacity), opacity);
        visual.StartAnimation(nameof(Visual.Scale), scale);
        visual.StartAnimation("Translation", rise);
    }
}

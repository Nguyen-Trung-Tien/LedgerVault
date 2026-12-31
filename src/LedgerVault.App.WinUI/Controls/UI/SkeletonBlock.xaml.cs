using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace LedgerVault.App.WinUI.Controls.UI;

public sealed partial class SkeletonBlock : UserControl
{
    public SkeletonBlock()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (App.Services.GetService<MotionPreferences>()?.IsReducedMotion ?? false)
        {
            return;
        }

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(PulseBorder);
            var compositor = visual.Compositor;
            var anim = compositor.CreateScalarKeyFrameAnimation();
            anim.InsertKeyFrame(0.0f, 0.45f);
            anim.InsertKeyFrame(0.5f, 0.92f);
            anim.InsertKeyFrame(1.0f, 0.45f);
            anim.Duration = TimeSpan.FromMilliseconds(1400);
            anim.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Opacity", anim);
        }
        catch
        {
            // Non-fatal fallback to static skeleton.
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(PulseBorder);
            visual.StopAnimation("Opacity");
            visual.Opacity = 1.0f;
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }
}

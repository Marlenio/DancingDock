using System.Windows;

namespace DancingDock.Rendering;

/// <summary>
/// The animated face of a dock element. Icons and widgets expose the same set of
/// animated values, so the hover and launch effects are written once in the render
/// loop and drive either kind of element.
/// </summary>
public interface IDockAnimatable
{
    /// <summary>Scale applied around <see cref="FrameworkElement.RenderTransformOrigin"/>.</summary>
    double CurrentScale { get; set; }

    /// <summary>Lift in pixels along <see cref="LiftDirection"/>.</summary>
    double CurrentLift { get; set; }

    /// <summary>Glow strength 0..1 (icon halo, widget halo).</summary>
    double CurrentGlow { get; set; }

    /// <summary>Swing angle in degrees.</summary>
    double CurrentSwing { get; set; }

    /// <summary>Opacity multiplier for fade effects (1 = no fade).</summary>
    double CurrentOpacity { get; set; }

    /// <summary>Unit direction of the lift, in element-local coordinates.</summary>
    Point LiftDirection { get; set; }

    /// <summary>Pushes the animated state onto the element's transforms.</summary>
    void ApplyAnimationState();
}

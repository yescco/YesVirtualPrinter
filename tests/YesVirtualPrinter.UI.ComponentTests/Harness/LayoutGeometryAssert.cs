using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Shouldly;
using YesVirtualPrinter.TestSupport.Harness;

namespace YesVirtualPrinter.UI.ComponentTests.Harness;

/// <summary>
/// Reusable Avalonia headless layout geometry assertion helpers verifying visibility,
/// non-overlap, and absence of clipping within owning containers and windows.
/// </summary>
public static class LayoutGeometryAssert
{
    private const double BoundsTolerance = 0.5;

    /// <summary>
    /// Asserts that <paramref name="control"/> is visible, has positive dimensions,
    /// and fits completely inside <paramref name="window"/> client bounds.
    /// </summary>
    /// <param name="control">The control to inspect.</param>
    /// <param name="window">The host window defining the client viewport.</param>
    [AssertionMethod]
    public static void ControlIsVisibleAndWithinWindow(Control control, Window window)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(window);

        string name = DescribeControl(control);
        control.IsVisible.ShouldBeTrue($"Expected control '{name}' to be visible.");
        control.Bounds.Width.ShouldBeGreaterThan(
            0,
            string.Create(CultureInfo.InvariantCulture, $"Expected control '{name}' width > 0, actual {control.Bounds.Width:0.##}."));
        control.Bounds.Height.ShouldBeGreaterThan(
            0,
            string.Create(CultureInfo.InvariantCulture, $"Expected control '{name}' height > 0, actual {control.Bounds.Height:0.##}."));

        Rect bounds = GetBoundsInVisual(control, window, name);
        bounds.Left.ShouldBeGreaterThanOrEqualTo(
            -BoundsTolerance,
            string.Create(CultureInfo.InvariantCulture, $"Control '{name}' left ({bounds.Left:0.##}) overflows left edge of window."));
        bounds.Top.ShouldBeGreaterThanOrEqualTo(
            -BoundsTolerance,
            string.Create(CultureInfo.InvariantCulture, $"Control '{name}' top ({bounds.Top:0.##}) overflows top edge of window."));
        bounds.Right.ShouldBeLessThanOrEqualTo(
            window.ClientSize.Width + BoundsTolerance,
            string.Create(CultureInfo.InvariantCulture, $"Control '{name}' right ({bounds.Right:0.##}) exceeds window width ({window.ClientSize.Width:0.##})."));
        bounds.Bottom.ShouldBeLessThanOrEqualTo(
            window.ClientSize.Height + BoundsTolerance,
            string.Create(CultureInfo.InvariantCulture, $"Control '{name}' bottom ({bounds.Bottom:0.##}) exceeds window height ({window.ClientSize.Height:0.##})."));
    }

    /// <summary>
    /// Asserts that no two visible controls in <paramref name="controls"/> share a positive-area intersection
    /// in <paramref name="window"/> coordinates (shared 0px border edges are permitted).
    /// </summary>
    /// <param name="window">The reference window coordinate space.</param>
    /// <param name="controls">The controls to compare pairwise.</param>
    [AssertionMethod]
    public static void ControlsDoNotOverlap(Window window, params Control[] controls)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(controls);

        List<(string Name, Rect Bounds)> positioned = [];
        foreach (Control control in controls)
        {
            control.ShouldNotBeNull($"Expected non-null control in '{nameof(controls)}'.");
            if (!control.IsVisible || control.Bounds.Width <= 0 || control.Bounds.Height <= 0)
            {
                continue;
            }

            string name = DescribeControl(control);
            positioned.Add((name, GetBoundsInVisual(control, window, name)));
        }

        for (int i = 0; i < positioned.Count; i++)
        {
            for (int j = i + 1; j < positioned.Count; j++)
            {
                Rect intersection = positioned[i].Bounds.Intersect(positioned[j].Bounds);
                bool overlaps = intersection.Width > BoundsTolerance && intersection.Height > BoundsTolerance;
                overlaps.ShouldBeFalse(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Controls '{positioned[i].Name}' ({positioned[i].Bounds}) and '{positioned[j].Name}' ({positioned[j].Bounds}) overlap by {intersection.Width:0.##}x{intersection.Height:0.##}px."));
            }
        }
    }

    /// <summary>
    /// Asserts that each control in <paramref name="children"/> is visible, fits within <paramref name="owner"/> bounds,
    /// and is allocated at least its desired size (within <c>0.5px</c> rounding tolerance).
    /// </summary>
    /// <param name="owner">The owning container control.</param>
    /// <param name="children">The child controls to verify against clipping.</param>
    [AssertionMethod]
    public static void ControlsAreNotClipped(Control owner, params Control[] children)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(children);

        string ownerName = DescribeControl(owner);
        foreach (Control child in children)
        {
            child.ShouldNotBeNull($"Expected non-null child control in '{nameof(children)}'.");
            string childName = DescribeControl(child);

            child.IsVisible.ShouldBeTrue($"Expected child control '{childName}' inside '{ownerName}' to be visible.");
            child.Bounds.Width.ShouldBeGreaterThan(
                0,
                string.Create(CultureInfo.InvariantCulture, $"Expected child '{childName}' width > 0, actual {child.Bounds.Width:0.##}."));
            child.Bounds.Height.ShouldBeGreaterThan(
                0,
                string.Create(CultureInfo.InvariantCulture, $"Expected child '{childName}' height > 0, actual {child.Bounds.Height:0.##}."));

            Rect childBounds = GetBoundsInVisual(child, owner, childName);
            childBounds.Left.ShouldBeGreaterThanOrEqualTo(
                -BoundsTolerance,
                string.Create(CultureInfo.InvariantCulture, $"Child '{childName}' left ({childBounds.Left:0.##}) is clipped outside '{ownerName}'."));
            childBounds.Top.ShouldBeGreaterThanOrEqualTo(
                -BoundsTolerance,
                string.Create(CultureInfo.InvariantCulture, $"Child '{childName}' top ({childBounds.Top:0.##}) is clipped outside '{ownerName}'."));
            childBounds.Right.ShouldBeLessThanOrEqualTo(
                owner.Bounds.Width + BoundsTolerance,
                string.Create(CultureInfo.InvariantCulture, $"Child '{childName}' right ({childBounds.Right:0.##}) exceeds '{ownerName}' width ({owner.Bounds.Width:0.##})."));
            childBounds.Bottom.ShouldBeLessThanOrEqualTo(
                owner.Bounds.Height + BoundsTolerance,
                string.Create(CultureInfo.InvariantCulture, $"Child '{childName}' bottom ({childBounds.Bottom:0.##}) exceeds '{ownerName}' height ({owner.Bounds.Height:0.##})."));

            double expectedWidth = Math.Max(0, child.DesiredSize.Width - child.Margin.Left - child.Margin.Right);
            double expectedHeight = Math.Max(0, child.DesiredSize.Height - child.Margin.Top - child.Margin.Bottom);

            child.Bounds.Width.ShouldBeGreaterThanOrEqualTo(
                expectedWidth - BoundsTolerance,
                string.Create(CultureInfo.InvariantCulture, $"Child '{childName}' width ({child.Bounds.Width:0.##}) is clipped below expected content width ({expectedWidth:0.##})."));
            child.Bounds.Height.ShouldBeGreaterThanOrEqualTo(
                expectedHeight - BoundsTolerance,
                string.Create(CultureInfo.InvariantCulture, $"Child '{childName}' height ({child.Bounds.Height:0.##}) is clipped below expected content height ({expectedHeight:0.##})."));
        }
    }

    private static Rect GetBoundsInVisual(Control control, Visual relativeTo, string controlName)
    {
        Point? origin = control.TranslatePoint(default, relativeTo);
        Point resolved = origin.ShouldNotBeNull(
            $"Expected control '{controlName}' to be attached within visual '{DescribeVisual(relativeTo)}'.");
        return new Rect(resolved.X, resolved.Y, control.Bounds.Width, control.Bounds.Height);
    }

    private static string DescribeControl(Control control)
    {
        return string.IsNullOrWhiteSpace(control.Name) ? control.GetType().Name : control.Name;
    }

    private static string DescribeVisual(Visual visual)
    {
        return visual is Control control ? DescribeControl(control) : visual.GetType().Name;
    }
}

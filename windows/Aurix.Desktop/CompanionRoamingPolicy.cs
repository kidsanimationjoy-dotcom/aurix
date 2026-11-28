namespace Aurix.Desktop;

public sealed record CompanionRoamingPoint(double Left, double Top);

/// <summary>Creates four companion stations safely inside the Windows work area.</summary>
public static class CompanionRoamingPolicy
{
    public static IReadOnlyList<CompanionRoamingPoint> CreateWaypoints(
        double areaLeft, double areaTop, double areaWidth, double areaHeight,
        double windowWidth, double windowHeight, double margin = 14)
    {
        if (!double.IsFinite(areaLeft) || !double.IsFinite(areaTop) ||
            !double.IsFinite(areaWidth) || !double.IsFinite(areaHeight) ||
            !double.IsFinite(windowWidth) || !double.IsFinite(windowHeight) ||
            !double.IsFinite(margin) || areaWidth <= 0 || areaHeight <= 0 ||
            windowWidth <= 0 || windowHeight <= 0 || margin < 0)
            throw new ArgumentOutOfRangeException(nameof(areaWidth), "Desktop roaming bounds must be finite and positive.");

        var minLeft = areaLeft + margin;
        var maxLeft = Math.Max(minLeft, areaLeft + areaWidth - windowWidth - margin);
        var minTop = areaTop + margin;
        var maxTop = Math.Max(minTop, areaTop + areaHeight - windowHeight - margin);
        return new[]
        {
            new CompanionRoamingPoint(minLeft, minTop),
            new CompanionRoamingPoint(maxLeft, minTop),
            new CompanionRoamingPoint(maxLeft, maxTop),
            new CompanionRoamingPoint(minLeft, maxTop)
        };
    }
}

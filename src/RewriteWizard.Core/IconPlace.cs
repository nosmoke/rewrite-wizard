namespace RewriteWizard.Core;

/// <summary>
/// Where the user dragged the suggestions icon to: the distance of its middle from the nearest corner of the text box, so that it stays
/// in that corner when a box is larger or smaller. Measured as on a screen without scaling.
/// </summary>
public sealed record IconPlace(bool Left, bool Top, double X, double Y)
{
    /// <param name="scale">1.5 on a screen at 150%. The box and the place are in screen pixels.</param>
    public static IconPlace From(Box box, double x, double y, double scale)
    {
        bool left = x < (box.Left + box.Right) / 2, top = y < (box.Top + box.Bottom) / 2;
        return new(left, top, (x - (left ? box.Left : box.Right)) / scale, (y - (top ? box.Top : box.Bottom)) / scale);
    }

    /// <summary>The place of the middle of the icon for a text box.</summary>
    public (double X, double Y) At(Box box, double scale) =>
        (Along(box.Left, box.Right, Left, X * scale), Along(box.Top, box.Bottom, Top, Y * scale));

    /// <summary>In a box that is too small for the distance, the icon stops at the other side.</summary>
    private static double Along(double from, double to, bool fromStart, double distance) =>
        fromStart ? Math.Min(from + distance, Math.Max(from, to)) : Math.Max(to + distance, Math.Min(from, to));
}

/// <summary>A part of the screen, in pixels.</summary>
public readonly record struct Box(double Left, double Top, double Right, double Bottom);

namespace QuickBuilder.Media.Domain;

/// <summary>A rectangle in an image's upright pixels (070 research IP-02).</summary>
internal sealed record CropArea(int X, int Y, int Width, int Height);

/// <summary>What a crop is made into: a fixed size, or the area's own size.</summary>
internal abstract record CropTarget
{
    private CropTarget()
    {
    }

    /// <summary>A free crop: the result is the area, unresized.</summary>
    public static readonly CropTarget Free = new FreeTarget();

    /// <summary>An exact size, from a preset or typed in.</summary>
    public sealed record Fixed(int Width, int Height) : CropTarget;

    private sealed record FreeTarget : CropTarget;
}

/// <summary>The size a valid crop comes out at (IP-03).</summary>
/// <param name="ReducedFrom">The requested size, when the result is smaller because it was not enlarged.</param>
internal sealed record CropSize(int Width, int Height, bool Enlarged, (int Width, int Height)? ReducedFrom);

/// <summary>Whether a crop is valid and, if so, its size; otherwise which field is wrong and why.</summary>
internal sealed record CropDecision(CropSize? Size, string? Field, string? Detail)
{
    public bool IsValid => Size is not null;

    public static CropDecision Valid(CropSize size) => new(size, null, null);

    public static CropDecision Invalid(string field, string detail) => new(null, field, detail);
}

/// <summary>
/// The one crop geometry on the server (070 research IP-02, IP-03). The admin's
/// <c>cropGeometry.ts</c> is its mirror; both are tested against tests/fixtures/media/crop-vectors.json.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>The area lies inside the upright image, with sides of at least one pixel.</item>
/// <item>A fixed target's sides are 16–8,000 pixels and within the pixel limit (FR-008).</item>
/// <item>A fixed target's ratio matches the area's to within one source pixel:
/// |w·H − h·W| ≤ max(W, H).</item>
/// <item>The result is the target, unless the area is narrower than it and enlarging was not
/// asked for: then it is the largest size of the target's shape the area holds, w × round(w·H/W)
/// (FR-007). A free crop's result is the area itself.</item>
/// <item>Every result side is at least 16 pixels.</item>
/// </list>
/// </remarks>
internal static class CropPlan
{
    public const int MinSide = 16;

    public const int MaxSide = 8_000;

    public static CropDecision Resolve(int imageWidth, int imageHeight, CropArea area, CropTarget target, bool enlarge, long maxPixels)
    {
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(target);

        if (area.X < 0 || area.Y < 0 || area.Width < 1 || area.Height < 1
            || (long)area.X + area.Width > imageWidth || (long)area.Y + area.Height > imageHeight)
        {
            return CropDecision.Invalid("area", $"The area must lie inside the {imageWidth} × {imageHeight} image.");
        }

        if (target is not CropTarget.Fixed(var width, var height))
        {
            return area.Width < MinSide || area.Height < MinSide
                ? CropDecision.Invalid("area", $"The area must be at least {MinSide} × {MinSide} pixels.")
                : CropDecision.Valid(new CropSize(area.Width, area.Height, Enlarged: false, ReducedFrom: null));
        }

        if (width is < MinSide or > MaxSide || height is < MinSide or > MaxSide)
        {
            return CropDecision.Invalid("target", $"Width and height must be {MinSide} to {MaxSide} pixels.");
        }

        if ((long)width * height > maxPixels)
        {
            return CropDecision.Invalid("target", $"The result may have at most {maxPixels} pixels.");
        }

        if (Math.Abs(((long)area.Width * height) - ((long)area.Height * width)) > Math.Max(width, height))
        {
            return CropDecision.Invalid("area", $"The area's proportions must match {width} × {height}.");
        }

        if (area.Width >= width || enlarge)
        {
            return CropDecision.Valid(new CropSize(width, height, Enlarged: area.Width < width, ReducedFrom: null));
        }

        var reducedHeight = (int)Math.Round((double)area.Width * height / width, MidpointRounding.AwayFromZero);
        return area.Width < MinSide || reducedHeight < MinSide
            ? CropDecision.Invalid("area", $"The area is too small: the result would be under {MinSide} pixels.")
            : CropDecision.Valid(new CropSize(area.Width, reducedHeight, Enlarged: false, ReducedFrom: (width, height)));
    }

    /// <summary>
    /// The JPEG shrink-on-load factor (1, 2, 4 or 8): the largest that still leaves at least the
    /// result's pixels in the area on both sides (IP-04).
    /// </summary>
    public static int ShrinkFor(CropArea area, int resultWidth, int resultHeight)
    {
        ArgumentNullException.ThrowIfNull(area);

        foreach (var factor in (int[])[8, 4, 2])
        {
            if ((long)resultWidth * factor <= area.Width && (long)resultHeight * factor <= area.Height)
            {
                return factor;
            }
        }

        return 1;
    }

    /// <summary><paramref name="area"/> in an image loaded at 1/<paramref name="factor"/> size, kept inside it.</summary>
    public static CropArea Scale(CropArea area, int factor, int shrunkWidth, int shrunkHeight)
    {
        ArgumentNullException.ThrowIfNull(area);

        if (factor == 1)
        {
            return area;
        }

        var x = Math.Min(area.X / factor, shrunkWidth - 1);
        var y = Math.Min(area.Y / factor, shrunkHeight - 1);
        var width = Math.Clamp(area.Width / factor, 1, shrunkWidth - x);
        var height = Math.Clamp(area.Height / factor, 1, shrunkHeight - y);
        return new CropArea(x, y, width, height);
    }
}

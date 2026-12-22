namespace WinSonic.ViewModels;

/// <summary>
/// The scale of the cache size slider, for the limit and for how much is used. The sizes to choose from are evenly
/// spaced, although each is about twice the one before: otherwise the usual small sizes would be squeezed together.
/// Position 0 is the first size, 1 the second, and what is between them is spread evenly.
/// </summary>
public static class CacheScale
{
    /// <summary>In MB; 0 turns the cache off.</summary>
    public static IReadOnlyList<int> Sizes { get; } = [0, 512, 1024, 2048, 5120, 10240, 20480];

    public static double ToPosition(double megabytes)
    {
        for (int i = 1; i < Sizes.Count; i++)
        {
            if (megabytes < Sizes[i])
            {
                return i - 1 + Math.Max(0, megabytes - Sizes[i - 1]) / (Sizes[i] - Sizes[i - 1]);
            }
        }
        return Sizes.Count - 1;
    }

    /// <summary>
    /// The lengths of a bar that starts at the mark for 0 and shows what is used: the part that stays, and the part that
    /// is going to be removed. Both parts are long enough to be seen, however small they are.
    /// </summary>
    /// <param name="stepLength">The distance between the marks of two neighbouring sizes.</param>
    public static (double Kept, double Removed) GetBar(long used, long removed, double stepLength)
    {
        const double minKept = 2, minRemoved = 4;
        double Length(long bytes) => ToPosition(bytes / (1024.0 * 1024)) * stepLength;
        double kept = used > removed ? Math.Max(minKept, Length(used - removed)) : 0;
        return (kept, removed > 0 ? Math.Max(minRemoved, Length(used) - kept) : 0);
    }

    public static int ToMegabytes(double position)
    {
        int i = Math.Clamp((int)position, 0, Sizes.Count - 2);
        return (int)Math.Round(Sizes[i] + (Math.Clamp(position, 0, Sizes.Count - 1) - i) * (Sizes[i + 1] - Sizes[i]));
    }
}

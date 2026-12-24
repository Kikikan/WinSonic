using WinSonic.Model.Api;

namespace WinSonic.ViewModels;

/// <summary>
/// Rating a song or an album, from wherever: a menu, the album's page or the player page. Pages load their own copies
/// of them, so <see cref="Changed"/> tells every place showing one.
/// </summary>
public static class Ratings
{
    /// <summary>A song or an album was rated, or its rating removed.</summary>
    public static event EventHandler<RatingChange>? Changed;

    /// <summary>Rates on the server and, if that worked, everywhere it is shown. Throws if it didn't.</summary>
    /// <param name="rating">1 to 5 stars, or 0 to remove the rating.</param>
    public static async Task Set(IRated item, int rating)
    {
        await SubsonicApiHelper.SetRating(item.Server, item.Id, rating);
        item.Rating = rating;
        Changed?.Invoke(null, new RatingChange(item is Album, item.Id, item.Server.Address, rating));
    }

    /// <summary>A rating in words, e.g. "Rated 4 of 5", or null for none.</summary>
    public static string? Describe(int rating) => rating > 0 ? $"Rated {rating} of 5" : null;
}

public sealed record RatingChange(bool IsAlbum, string Id, string ServerAddress, int Rating)
{
    /// <summary>Gives <paramref name="item"/> the new rating if it is a copy of what was rated; returns whether it is.</summary>
    public bool ApplyTo(IRated item)
    {
        if (item is Album != IsAlbum || item.Id != Id || item.Server.Address != ServerAddress)
        {
            return false;
        }
        item.Rating = Rating;
        return true;
    }
}

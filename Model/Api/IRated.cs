namespace WinSonic.Model.Api
{
    /// <summary>Something the user can rate. Artists aren't: the API takes ratings for them, but doesn't tell them.</summary>
    public interface IRated
    {
        string Id { get; }
        Server Server { get; }
        /// <summary>The user's own rating in stars, 1 to 5, or 0 for none.</summary>
        int Rating { get; set; }
    }
}

namespace WinSonic.Model.Api
{
    /// <summary>A play queue and where playback was in it.</summary>
    /// <param name="CurrentIndex">The current song's place in <paramref name="Songs"/>, or -1 if there is none.</param>
    public sealed record PlayQueueState(IReadOnlyList<Song> Songs, int CurrentIndex, TimeSpan Position)
    {
        public static PlayQueueState Empty { get; } = new([], -1, TimeSpan.Zero);

        public Song? Current => CurrentIndex >= 0 && CurrentIndex < Songs.Count ? Songs[CurrentIndex] : null;
    }

    /// <summary>The queue a server keeps for the user. See <see cref="SubsonicApiHelper.GetPlayQueue"/>.</summary>
    /// <param name="Changed">When it was saved, by the server's clock; the earliest date if the server didn't say.</param>
    public sealed record ServerPlayQueue(PlayQueueState State, DateTimeOffset Changed);
}

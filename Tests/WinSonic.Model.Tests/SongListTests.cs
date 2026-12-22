using WinSonic.Model;
using WinSonic.Model.Api;
using WinSonic.ViewModels;
using static WinSonic.Model.Settings.BehaviorSettingGroup;

namespace WinSonic.Model.Tests;

/// <summary>What playing, filtering and favouriting do in a song list (songs, album and playlist pages).</summary>
public class SongListTests
{
    private sealed class RecordingQueue : IPlayQueue
    {
        public List<Song> Played { get; } = [];
        public void PlayNow(IReadOnlyList<Song> songs, int startIndex = 0) => Played.AddRange(songs.Skip(startIndex));
        public void PlayInserted(Song song) => Played.Add(song);
        public void PlayNext(IReadOnlyList<Song> songs) { }
        public void Enqueue(IReadOnlyList<Song> songs) { }
    }

    private static readonly Server TestServer = new("Test", "http://localhost", "test", "test");

    private static Song Song(string title, bool favourite = false, int duration = 180) =>
        new(new Child { Id = title, Title = title, Duration = duration, Starred = favourite ? DateTimeOffset.UnixEpoch : null }, TestServer);

    [Fact]
    public void Playing_from_a_filtered_list_plays_the_clicked_song_and_the_shown_ones_after_it()
    {
        // With "play the whole list" on, double-clicking a song in the favourites used to start from the song
        // at the same row of the unfiltered list.
        var queue = new RecordingQueue();
        var list = new SongListViewModel(queue) { PlayBehavior = GridTableDoubleClickBehavior.LoadAll };
        list.Load([Song("A"), Song("B", favourite: true), Song("C"), Song("D", favourite: true), Song("E", favourite: true)]);
        list.FavouritesOnly = true;

        list.PlayCommand.Execute(list.Songs.Single(s => s.Title == "D"));

        Assert.Equal(["D", "E"], queue.Played.Select(s => s.Title));
    }

    [Fact]
    public async Task Unfavouriting_a_song_while_showing_favourites_removes_it_from_the_list()
    {
        Favourites.SetOnServer = (_, _) => Task.FromResult(true);
        var list = new SongListViewModel(new RecordingQueue());
        list.Load([Song("A", favourite: true), Song("B", favourite: true)]);
        list.FavouritesOnly = true;
        EventHandler<FavouriteChange> apply = (_, change) => list.Apply(change);
        Favourites.Changed += apply;

        await list.ToggleFavouriteCommand.ExecuteAsync(list.Songs[0]);
        Favourites.Changed -= apply;

        Assert.Equal(["B"], list.Songs.Select(s => s.Title));
    }

    [Theory]
    [InlineData(185, "3:05")]
    [InlineData(4500, "1:15:00")] // A DJ mix or audiobook chapter; used to show as 15:00.
    public void Song_lengths_read_as_people_expect(int seconds, string expected)
    {
        Assert.Equal(expected, SongListViewModel.FormatDuration(seconds));
    }
}

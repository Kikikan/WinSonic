using WinSonic.Model.Api;

namespace WinSonic.ViewModels;

/// <summary>What view models need from the player: putting songs in the queue.</summary>
public interface IPlayQueue
{
    /// <summary>Replaces the queue with <paramref name="songs"/> and plays the one at <paramref name="startIndex"/>.</summary>
    void PlayNow(IReadOnlyList<Song> songs, int startIndex = 0);

    /// <summary>Plays a song now without losing the queue: inserts it after the playing one and skips to it.</summary>
    void PlayInserted(Song song);

    /// <summary>Inserts songs right after the playing one.</summary>
    void PlayNext(IReadOnlyList<Song> songs);

    /// <summary>Adds songs to the end of the queue.</summary>
    void Enqueue(IReadOnlyList<Song> songs);
}

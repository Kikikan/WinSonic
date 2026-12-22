using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace WinSonic.UITests;

/// <summary>
/// Playing and acting on songs from a song table with real mouse input. Both broke once while the
/// table looked fine: the row's own input handling swallowed double- and right-clicks.
/// </summary>
[Trait("Category", "UI")]
public sealed class SongTableTests(WinSonicApp app) : IClassFixture<WinSonicApp>
{
    [Fact]
    public async Task Double_clicking_a_song_plays_it()
    {
        app.OpenPage("Songs");
        var row = app.Row("Test Song 0003");

        row.DoubleClick();

        // Playing a song makes the player request its stream.
        var stream = await app.Server.WaitForRequest(
            r => r.Endpoint == "stream" && r.Query["id"] == "song-0003", TimeSpan.FromSeconds(15));
        Assert.True(stream != null, "Double-clicking the row did not start playing that song.");
    }

    [Fact]
    public void Right_clicking_a_song_opens_its_menu()
    {
        app.OpenPage("Songs");
        var row = app.Row("Test Song 0005");

        row.RightClick();

        var playNow = Retry.WhileNull(() => app.FindInAnyWindow("Play Now"), TimeSpan.FromSeconds(5)).Result;
        Keyboard.Press(VirtualKeyShort.ESCAPE);
        Assert.True(playNow != null, "Right-clicking the row did not open the song menu.");
    }
}

/// <summary>A library large enough that it is sorted in the background.</summary>
[Trait("Category", "UI")]
public sealed class LargeLibraryTests
{
    [Fact]
    public void Sorting_a_large_library_covers_every_song()
    {
        using var app = WinSonicApp.WithSongs(20_000);
        app.OpenPage("Songs");
        app.Row("Test Song 0001");

        app.ClickNamed("Title, sorted ascending");

        // The last title as text, so it is far from the first ones the server sent.
        app.Row("Test Song 9999");
    }
}

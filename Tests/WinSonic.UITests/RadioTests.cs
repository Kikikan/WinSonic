using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.Core.Tools;

namespace WinSonic.UITests;

/// <summary>Playing and managing the server's internet radio stations.</summary>
[Trait("Category", "UI")]
public sealed class RadioTests(WinSonicApp app) : IClassFixture<WinSonicApp>
{
    private async Task PlaySong(string title)
    {
        app.OpenPage("Songs");
        app.Row(title).DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-" + title[^4..]), $"'{title}' did not start playing.");
    }

    private void PlayStation()
    {
        app.OpenPage("Radio");
        app.Row("Test Station").DoubleClick();
        // The track title comes from the station's stream.
        WaitForNowPlaying("Test Artist - Live Song");
    }

    private void WaitForNowPlaying(string title) => Assert.True(
        Retry.WhileFalse(() => app.NameOf("NowPlayingTitle") == title, TimeSpan.FromSeconds(15)).Success,
        $"Playing '{app.NameOf("NowPlayingTitle")}' instead of '{title}'.");

    [Fact]
    public async Task Stopping_the_radio_returns_to_the_queue_paused_at_the_same_song()
    {
        await PlaySong("Test Song 0003");
        app.RowCommand("Test Song 0004", "Add to Queue");

        PlayStation();
        app.Click("StopRadioButton");

        WaitForNowPlaying("Test Song 0003");
        Assert.True(Retry.WhileFalse(() => app.NameOf("PlayPauseButton") == "Play", TimeSpan.FromSeconds(5)).Success,
            "The queue is not paused.");
        app.OpenQueue();
        Assert.Equal(["Test Song 0003", "Test Song 0004"], app.QueueTitles());
        Assert.Equal("Test Song 0003", app.PlayingInQueue());
    }

    [Fact]
    public async Task Playing_a_song_while_the_radio_is_on_leaves_the_radio()
    {
        PlayStation();

        await PlaySong("Test Song 0010");

        WaitForNowPlaying("Test Song 0010");
        Assert.True(Retry.WhileFalse(() => app.NameOf("StopRadioButton") == "", TimeSpan.FromSeconds(5)).Success,
            "The radio is still on.");
    }

    [Fact]
    public void A_station_can_be_added_changed_and_deleted()
    {
        app.OpenPage("Radio");
        app.Click("AddStationButton");
        Type("StationNameBox", "New Station");
        Type("StationStreamBox", app.Server.LiveStationUrl);
        Button("Save").Click();
        app.Row("New Station");

        app.RowCommand("New Station", "Edit");
        Type("StationNameBox", "Renamed Station");
        Button("Save").Click();
        app.Row("Renamed Station");

        app.RowCommand("Renamed Station", "Delete");
        Button("Delete").Click();
        Assert.True(Retry.WhileFalse(() => app.Server.Stations!.Count == 1, TimeSpan.FromSeconds(5)).Success,
            "The station was not deleted.");
    }

    [Fact]
    public void Someone_who_is_no_administrator_is_not_offered_to_change_stations()
    {
        app.Server.StationsNeedAdmin = true;
        try
        {
            app.OpenPage("Radio");
            app.Click("RefreshStationsButton");

            app.Row("Test Station").RightClick();
            Assert.True(Retry.WhileNull(() => app.FindInAnyWindow("Play"), TimeSpan.FromSeconds(5)).Success, "No menu.");
            Assert.Null(app.FindInAnyWindow("Edit"));
            Assert.Null(app.FindInAnyWindow("Delete"));
            Keyboard.Press(VirtualKeyShort.ESCAPE);
            Assert.True(Retry.WhileNotNull(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("AddStationButton")),
                TimeSpan.FromSeconds(5)).Success, "Adding stations is still offered.");
        }
        finally
        {
            // The other tests share the app.
            app.Server.StationsNeedAdmin = false;
            app.Click("RefreshStationsButton");
        }
    }

    private void Type(string automationId, string text)
    {
        var box = Retry.WhileNull(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId)),
            TimeSpan.FromSeconds(5)).Result;
        Assert.True(box != null, $"No '{automationId}'.");
        box.AsTextBox().Text = text;
    }

    // A dialog's button.
    private AutomationElement Button(string name)
    {
        var button = Retry.WhileNull(() => app.MainWindow.FindFirstDescendant(cf =>
            cf.ByName(name).And(cf.ByClassName("Button"))), TimeSpan.FromSeconds(5)).Result;
        Assert.True(button != null, $"No '{name}' button.");
        Thread.Sleep(500); // The dialog is still animating in.
        return button;
    }
}

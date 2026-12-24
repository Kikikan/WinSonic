using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace WinSonic.UITests;

/// <summary>Making public links and managing them.</summary>
[Trait("Category", "UI")]
public sealed class ShareTests(WinSonicApp app) : IClassFixture<WinSonicApp>
{
    [Fact]
    public void An_album_can_be_shared_and_the_link_changed_and_deleted()
    {
        app.OpenPage("Albums");
        app.ClickText("Test Album");
        app.Click("ShareButton");
        Type("ShareDescriptionBox", "My Album");
        Button("Share").Click();
        Assert.True(Retry.WhileNull(() => app.FindInAnyWindow("Link copied"), TimeSpan.FromSeconds(5)).Success, "The link was not copied.");
        Assert.Equal(["album-Test Artist-Test Album"], Assert.Single(app.Server.Shares!).ItemIds);

        app.OpenPage("Shares");
        app.RowCommand("My Album", "Edit");
        Type("ShareDescriptionBox", "Renamed");
        Button("Save").Click();
        app.Row("Renamed");

        app.RowCommand("Renamed", "Delete");
        Button("Delete").Click();
        Assert.True(Retry.WhileFalse(() => app.Server.Shares!.Count == 0, TimeSpan.FromSeconds(5)).Success, "The share was not deleted.");
    }

    [Fact]
    public void Someone_who_may_not_share_is_not_offered_to()
    {
        app.Server.SharingForbidden = true;
        try
        {
            // Asks the server again what the user may do.
            app.OpenPage("Shares");
            app.Click("RefreshSharesButton");
            Assert.True(Retry.WhileNull(() => app.FindInAnyWindow("Sharing is turned off on your server, or your account isn't allowed to share."), TimeSpan.FromSeconds(5)).Success,
                "The page doesn't say so.");

            app.OpenPage("Songs");
            app.Row("Test Song 0001").RightClick();
            Assert.True(Retry.WhileNull(() => app.FindInAnyWindow("Play Now"), TimeSpan.FromSeconds(5)).Success, "No menu.");
            Assert.Null(app.FindInAnyWindow("Share…"));
            Keyboard.Press(VirtualKeyShort.ESCAPE);
        }
        finally
        {
            // The other tests share the app.
            app.Server.SharingForbidden = false;
            app.OpenPage("Shares");
            app.Click("RefreshSharesButton");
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

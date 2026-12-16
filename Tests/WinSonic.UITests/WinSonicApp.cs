using FakeSubsonic;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

namespace WinSonic.UITests;

/// <summary>
/// The installed WinSonic development package, started in UI test mode against a fake server with 30 songs.
/// Test mode uses separate settings, so the user's own servers and credentials are never touched.
/// </summary>
public sealed class WinSonicApp : IDisposable
{
    // Package family name of the dev package (Package.appxmanifest: Name="Kikikan.WinSonic", Publisher="CN=Kikikan").
    private static readonly string AppUserModelId =
        Environment.GetEnvironmentVariable("WINSONIC_AUMID") ?? "Kikikan.WinSonic_53mkxsvvqmv4w!App";

    public FakeSubsonicServer Server { get; } = FakeSubsonicServer.WithSongs(30);
    public UIA3Automation Automation { get; } = new();
    public Application App { get; }
    public Window MainWindow { get; }

    public WinSonicApp()
    {
        try
        {
            App = Application.LaunchStoreApp(AppUserModelId, $"--ui-test-server={Server.Address}");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Could not start {AppUserModelId}. Build and deploy WinSonic (x64 Debug) first; see Tests/README.md.", ex);
        }
        // Never drive an app that isn't in test mode: it would act on the user's real library.
        // A build from before test mode, or one started without the flag, never contacts the fake server.
        if (Server.WaitForRequest(r => r.Endpoint == "ping", TimeSpan.FromSeconds(15)).GetAwaiter().GetResult() == null)
        {
            App.Kill();
            throw new InvalidOperationException(
                "WinSonic did not start in UI test mode. Deploy the current build with Tests/deploy-dev.ps1 and try again.");
        }
        MainWindow = Retry.WhileNull(() => App.GetMainWindow(Automation), TimeSpan.FromSeconds(30)).Result
            ?? throw new InvalidOperationException("WinSonic started but showed no window.");
    }

    public void OpenPage(string name)
    {
        MainWindow.SetForeground();
        var item = Retry.WhileNull(() => MainWindow.FindFirstDescendant(cf => cf.ByName(name)), TimeSpan.FromSeconds(10)).Result;
        Assert.True(item != null, $"No '{name}' navigation item. Named elements: {DescribeNamedElements()}");
        item.Click();
    }

    /// <summary>A visible row of a song table, found by its accessible name ("Title, Artist, Album, Time").</summary>
    public AutomationElement Row(string title)
    {
        var row = Retry.WhileNull(() => MainWindow
            .FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
            .FirstOrDefault(e => e.Name.StartsWith(title + ",", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(15)).Result;
        Assert.True(row != null, $"No row for '{title}' appeared. Requests to the test server: " +
            $"{string.Join(", ", Server.Requests.Select(r => r.Endpoint))}. Named elements: {DescribeNamedElements()}");
        return row;
    }

    /// <summary>What UI Automation sees in the main window, for failure messages.</summary>
    private string DescribeNamedElements() => string.Join("; ", MainWindow.FindAllDescendants()
        .Where(e => !string.IsNullOrEmpty(e.Properties.Name.ValueOrDefault))
        .Take(40)
        .Select(e => $"{e.ControlType} '{e.Name}'"));

    /// <summary>Finds an element in any of WinSonic's windows, including flyout popups.</summary>
    public AutomationElement? FindInAnyWindow(string name) =>
        App.GetAllTopLevelWindows(Automation)
            .Select(w => w.FindFirstDescendant(cf => cf.ByName(name)))
            .FirstOrDefault(e => e != null);

    public void Dispose()
    {
        // WinSonic hides to the tray when its window closes, so end the process instead.
        App.Kill();
        App.Dispose();
        Automation.Dispose();
        Server.Dispose();
    }
}

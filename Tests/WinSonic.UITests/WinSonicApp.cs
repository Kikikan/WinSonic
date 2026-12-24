using System.Runtime.InteropServices;
using FakeSubsonic;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

namespace WinSonic.UITests;

/// <summary>
/// The installed WinSonic development package, started in UI test mode against a fake server with 30 songs (or as many as asked for), all of the genre Test Genre.
/// Test mode uses separate settings, so the user's own servers and credentials are never touched.
/// </summary>
public sealed class WinSonicApp : IDisposable
{
    // Package family name of the dev package (Package.appxmanifest: Name="Kikikan.WinSonic", Publisher="CN=Kikikan").
    private static readonly string AppUserModelId =
        Environment.GetEnvironmentVariable("WINSONIC_AUMID") ?? "Kikikan.WinSonic_we7jmx2j2xntw!App";

    public FakeSubsonicServer Server { get; }
    public UIA3Automation Automation { get; } = new();
    public Application App { get; private set; }
    public Window MainWindow { get; private set; }

    public WinSonicApp() : this(30)
    {
    }

    private WinSonicApp(int songs)
    {
        Server = FakeSubsonicServer.WithSongs(songs, genre: "Test Genre");
        // Like gonic, so the app's requests go the way they do with a current server.
        Server.Extensions = new() { ["formPost"] = [1], ["songLyrics"] = [1], ["transcodeOffset"] = [1], ["transcoding"] = [1] };
        Server.ExtensionsNeedLogin = true;
        Server.Stations!.Add(new FakeStation("station-1", "Test Station", Server.LiveStationUrl));
        Server.StationTitle = "Test Artist - Live Song";
        (App, MainWindow) = Start();
    }

    /// <summary>
    /// Ends the app and starts it again with the same server. Test mode starts with fresh settings and files, like
    /// another device: only what the server remembers is back.
    /// </summary>
    public void Restart()
    {
        App.Kill();
        App.Dispose();
        Server.Requests.Clear(); // Start waits for the new app's first request.
        (App, MainWindow) = Start();
    }

    private (Application, Window) Start()
    {
        Application app;
        try
        {
            app = Application.LaunchStoreApp(AppUserModelId, $"--ui-test-server={Server.Address}");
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
            app.Kill();
            throw new InvalidOperationException(
                "WinSonic did not start in UI test mode. Deploy the current build with Tests/deploy-dev.ps1 and try again.");
        }
        var window = Retry.WhileNull(() => app.GetMainWindow(Automation), TimeSpan.FromSeconds(30)).Result
            ?? throw new InvalidOperationException("WinSonic started but showed no window.");
        try
        {
            MoveClearOfTaskbar(window);
        }
        catch
        {
            app.Kill();
            throw;
        }
        return (app, window);
    }

    /// <summary>
    /// Windows chooses where a new window goes, and on a small screen its lower part, with the player bar, can end up
    /// behind the taskbar, which then gets the clicks. So move it to the top left, where it has the most room.
    /// </summary>
    private static void MoveClearOfTaskbar(Window window)
    {
        IntPtr handle = window.Properties.NativeWindowHandle.Value;
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        Assert.True(GetMonitorInfo(MonitorFromWindow(handle, MonitorDefaultToNearest), ref monitor), "The screen's size is unknown.");
        var free = monitor.WorkArea;
        SetWindowPos(handle, IntPtr.Zero, free.Left, free.Top, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
        Rect now = default;
        Assert.True(Retry.WhileFalse(() => GetWindowRect(handle, out now) && now.Left >= free.Left && now.Top >= free.Top
                && now.Right <= free.Right && now.Bottom <= free.Bottom, TimeSpan.FromSeconds(5)).Success,
            $"WinSonic's window ({now}) doesn't fit on the screen above the taskbar ({free}), so clicks could miss it.");
    }

    private const uint MonitorDefaultToNearest = 2, SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoZOrder = 0x4, SwpNoActivate = 0x10;

    private record struct Rect(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Screen;
        public Rect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    public static WinSonicApp WithSongs(int count) => new(count);

    /// <summary>
    /// Mouse and keyboard input goes to whatever window is in front. Windows often refuses a background process, like the
    /// test runner, the foreground, and says nothing: the clicks then land in another program.
    /// </summary>
    private void BringToFront()
    {
        for (int attempt = 0; attempt < 5 && !IsInFront(); attempt++)
        {
            // Windows lets a process that has just sent input choose the foreground window, so hold Alt meanwhile.
            using (Keyboard.Pressing(VirtualKeyShort.ALT))
            {
                SetForegroundWindow(MainWindow.Properties.NativeWindowHandle.Value);
            }
            Retry.WhileFalse(IsInFront, TimeSpan.FromSeconds(1));
        }
        Assert.True(IsInFront(), "WinSonic could not be brought to the foreground, so it can't be clicked.");
    }

    // Any of its windows: menus and the mini player are windows of their own.
    private bool IsInFront()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out int processId);
        return processId == App.ProcessId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    public void OpenPage(string name)
    {
        BringToFront();
        var item = Retry.WhileNull(() => MainWindow.FindFirstDescendant(cf => cf.ByName(name)), TimeSpan.FromSeconds(10)).Result;
        if (item == null)
        {
            Assert.Fail($"No '{name}' navigation item. Named elements: {DescribeNamedElements()}");
        }
        WaitUntilSettled(item);
        item.Click();
        if (name != "Home")
        {
            // The home page shows albums as well, which could be taken for those of the page that is about to open.
            Retry.WhileTrue(() => Exists("SongMixButton"), TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>Clicks something in the main window by its accessible name, e.g. a table's column header.</summary>
    public void ClickNamed(string name)
    {
        var element = Retry.WhileNull(() => MainWindow.FindFirstDescendant(cf => cf.ByName(name)), TimeSpan.FromSeconds(10)).Result;
        if (element == null)
        {
            Assert.Fail($"No '{name}'. Named elements: {DescribeNamedElements()}");
        }
        WaitUntilSettled(element);
        element.Click();
    }

    /// <summary>
    /// A visible row of a song table, found by its accessible name: "Title, Artist, Album, Time" in song tables,
    /// "Position, Title, Artist, Album" in the queue.
    /// </summary>
    public AutomationElement Row(string title)
    {
        var row = Retry.WhileNull(() => MainWindow
            .FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
            .FirstOrDefault(e => e.Name.Contains(title + ",", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(15)).Result;
        if (row == null)
        {
            Assert.Fail($"No row for '{title}' appeared. Requests to the test server: " +
                $"{string.Join(", ", Server.Requests.Select(r => r.Endpoint))}. Named elements: {DescribeNamedElements()}");
        }
        // Rows just past the visible area exist too (the list prepares a few ahead) but can't be clicked.
        if (row.Patterns.ScrollItem.TryGetPattern(out var scrollItem))
        {
            scrollItem.ScrollIntoView();
        }
        WaitUntilSettled(row);
        return row;
    }

    /// <summary>
    /// Waits until an element stops moving. Input that arrives while a page is still animating in is dropped,
    /// so clicking a row the moment it appears can do nothing.
    /// </summary>
    private void WaitUntilSettled(AutomationElement element)
    {
        // Every click goes through here.
        BringToFront();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        var last = element.BoundingRectangle;
        int stable = 0;
        while (stable < 3 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(100);
            var now = element.BoundingRectangle;
            stable = now == last ? stable + 1 : 0;
            last = now;
        }
    }

    /// <summary>
    /// Moves the mouse so that the app notices: FlaUI's own moves only place the cursor, which WinUI ignores until the
    /// next real mouse input.
    /// </summary>
    public static void PointAt(int x, int y)
    {
        // More than one, like a real mouse: a single move can go unnoticed.
        for (int i = 0; i < 4; i++)
        {
            FlaUI.Core.Input.Mouse.Position = new System.Drawing.Point(x - 1, y);
            mouse_event(1, 1, 0, 0, 0); // MOUSEEVENTF_MOVE, one pixel to the right.
            Thread.Sleep(30);
        }
    }

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extraInfo);

    /// <summary>Clicks something by the text it shows, e.g. an album's title on the albums page.</summary>
    public void ClickText(string text) => Text(text).Click();

    /// <summary>
    /// A genre on the genres page, by its accessible name, "Name, 1 album · 30 songs". Its name alone is also the header of
    /// its own page, which can still be showing while the genres page comes back.
    /// </summary>
    public AutomationElement GenreTile(string name)
    {
        var tile = Retry.WhileNull(() => MainWindow
            .FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
            .FirstOrDefault(e => e.Name.StartsWith(name + ", ", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(15)).Result;
        if (tile == null)
        {
            Assert.Fail($"No genre '{name}'. Named elements: {DescribeNamedElements()}");
        }
        WaitUntilSettled(tile);
        return tile;
    }

    /// <summary>Picks a command from the open menu.</summary>
    public void MenuCommand(string command)
    {
        var item = Retry.WhileNull(() => FindInAnyWindow(command), TimeSpan.FromSeconds(5)).Result;
        Assert.True(item != null, $"The menu has no '{command}'.");
        item.Click();
    }

    private AutomationElement Text(string text)
    {
        var element = Retry.WhileNull(() => MainWindow.FindFirstDescendant(cf =>
            cf.ByControlType(ControlType.Text).And(cf.ByName(text)).And(cf.ByClassName("TextBlock"))), TimeSpan.FromSeconds(15)).Result;
        if (element == null)
        {
            Assert.Fail($"'{text}' did not appear. Requests to the test server: " +
                $"{string.Join(", ", Server.Requests.Select(r => r.Endpoint))}. Named elements: {DescribeNamedElements()}");
        }
        WaitUntilSettled(element);
        return element;
    }

    /// <summary>Right-clicks a row and picks a command from its menu, e.g. "Add to Queue".</summary>
    public void RowCommand(string title, string command)
    {
        Row(title).RightClick();
        var button = Retry.WhileNull(() => FindInAnyWindow(command), TimeSpan.FromSeconds(5)).Result;
        if (button == null)
        {
            string seen = string.Join("; ", App.GetAllTopLevelWindows(Automation)
                .SelectMany(w => w.FindAllDescendants())
                .Where(e => !string.IsNullOrEmpty(e.Properties.Name.ValueOrDefault))
                .Select(e => $"{e.ControlType} '{e.Name}'")
                .Where(d => !d.StartsWith("Text") && !d.StartsWith("Pane"))
                .Take(60));
            Keyboard.Press(VirtualKeyShort.ESCAPE); // Don't leave the menu open over the next test.
            Assert.Fail($"The menu of '{title}' has no '{command}'. Seen: {seen}");
        }
        button.Click();
    }

    /// <summary>Opens the player page, whose queue tab is shown first.</summary>
    public void OpenQueue()
    {
        BringToFront();
        var button = Retry.WhileNull(() => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("SongInfoButton")),
            TimeSpan.FromSeconds(5)).Result;
        Assert.True(button != null, "The current song button is missing.");
        button.Click();
        // Wait for the queue's rows, so the songs page's rows aren't mistaken for them during the transition.
        Assert.True(Retry.WhileEmpty(QueueTitles, TimeSpan.FromSeconds(10)).Result.Count > 0, "The queue did not appear.");
    }

    /// <summary>The titles in the queue, in order (queue rows are named "Position, Title, Artist, Album").</summary>
    public List<string> QueueTitles() => MainWindow
        .FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
        .Select(e => e.Name.Split(", "))
        .Where(parts => parts.Length > 1 && int.TryParse(parts[0], out _))
        .Select(parts => parts[1])
        .ToList();

    /// <summary>
    /// Waits until the app reports a song as now playing. The player sends this when the current song changes,
    /// unlike stream requests, which also happen when the next song is prefetched.
    /// </summary>
    public Task<bool> WaitUntilPlaying(string songId) => Server
        .WaitForRequest(r => r.Endpoint == "scrobble" && r.Query["id"] == songId && r.Query["submission"] == "false",
            TimeSpan.FromSeconds(15))
        .ContinueWith(t => t.Result != null);

    /// <summary>Clicks a control of the main window by its automation id, e.g. "NextButton" in the player bar.</summary>
    public void Click(string automationId)
    {
        var element = Retry.WhileNull(() => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId)),
            TimeSpan.FromSeconds(5)).Result;
        if (element == null)
        {
            Assert.Fail($"No '{automationId}'. Named elements: {DescribeNamedElements()}");
        }
        WaitUntilSettled(element);
        element.Click();
    }

    /// <summary>Makes the window so narrow that the navigation pane closes, until the result is disposed.</summary>
    public IDisposable Narrow()
    {
        IntPtr handle = MainWindow.Properties.NativeWindowHandle.Value;
        Assert.True(GetWindowRect(handle, out var before), "The window's size is unknown.");
        int height = before.Bottom - before.Top;
        SetWindowPos(handle, IntPtr.Zero, 0, 0, 800, height, SwpNoMove | SwpNoZOrder | SwpNoActivate);
        Thread.Sleep(1000); // The pane closes with an animation.
        return new Restore(() =>
        {
            SetWindowPos(handle, IntPtr.Zero, 0, 0, before.Right - before.Left, height, SwpNoMove | SwpNoZOrder | SwpNoActivate);
            Thread.Sleep(1000);
        });
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    public void PressAltLeft()
    {
        BringToFront();
        Keyboard.TypeSimultaneously(VirtualKeyShort.ALT, VirtualKeyShort.LEFT);
    }

    /// <summary>Clicks the mouse's back button over the middle of the window.</summary>
    public void ClickMouseBack()
    {
        BringToFront();
        Mouse.MoveTo(MainWindow.BoundingRectangle.Center());
        Mouse.Click(MouseButton.XButton1);
    }

    /// <summary>How many controls of the main window have an automation id; hidden ones don't count.</summary>
    public int Count(string automationId) => MainWindow.FindAllDescendants(cf => cf.ByAutomationId(automationId)).Length;

    public bool Exists(string automationId) => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) != null;

    public bool IsEnabled(string automationId) =>
        MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId))?.IsEnabled ?? false;

    /// <summary>Presses Ctrl+F and types.</summary>
    public void Search(string text)
    {
        BringToFront();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_F);
        Thread.Sleep(700);
        Keyboard.Type(text);
    }

    /// <summary>What the search box contains.</summary>
    public string SearchText() => MainWindow
        .FindFirstDescendant(cf => cf.ByAutomationId("SearchBox"))?
        .FindFirstDescendant(cf => cf.ByControlType(ControlType.Edit))?.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault ?? "";

    /// <summary>Whether a switch of the main window is on, by its automation id.</summary>
    public bool IsOn(string automationId)
    {
        var element = Retry.WhileNull(() => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId)),
            TimeSpan.FromSeconds(5)).Result;
        if (element == null)
        {
            Assert.Fail($"No '{automationId}'. Named elements: {DescribeNamedElements()}");
        }
        return element.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On;
    }

    /// <summary>The accessible name of a control of the main window, e.g. "Pause" for the play button while playing.</summary>
    public string NameOf(string automationId) =>
        MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId))?.Properties.Name.ValueOrDefault ?? ""; // Has none while a window is still loading.

    /// <summary>The title of the queue row marked as playing (its name ends with "Now playing").</summary>
    public string? PlayingInQueue() => MainWindow
        .FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
        .Select(e => e.Name)
        .Where(name => name.EndsWith(", Now playing", StringComparison.Ordinal))
        .Select(name => name.Split(", ")[1])
        .FirstOrDefault();

    /// <summary>Picks something from a box on the playback settings page.</summary>
    public void ChoosePlaybackSetting(string box, string choice)
    {
        MainWindow.SetForeground();
        Click("SettingsItem");
        Thread.Sleep(1000); // Clicks while the page is still sliding in are dropped.
        OpenPage("Playback");
        var element = Retry.WhileNull(() => MainWindow.FindFirstDescendant(cf => cf.ByName(box)),
            TimeSpan.FromSeconds(5)).Result;
        Assert.True(element != null, $"No '{box}' in the settings.");
        Thread.Sleep(700); // Clicks on a page that is still sliding in are dropped.
        element.Click();
        var item = Retry.WhileNull(() => FindInAnyWindow(choice), TimeSpan.FromSeconds(5)).Result;
        Assert.True(item != null, $"No '{choice}' to choose.");
        item.Click();
        Thread.Sleep(500);
    }

    public void SeekTo(double seconds)
    {
        var slider = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("SeekSlider"))!;
        var range = slider.Patterns.RangeValue.Pattern;
        // The bar gets the song's length a moment after it starts.
        Assert.True(Retry.WhileFalse(() => slider.IsEnabled && range.Maximum.Value >= seconds, TimeSpan.FromSeconds(10)).Success,
            $"The seek bar isn't ready: enabled {slider.IsEnabled}, length {range.Maximum.Value}.");
        range.SetValue(seconds);
    }

    public void AssertElapsedBetween(int from, int to)
    {
        int Elapsed()
        {
            var parts = NameOf("ElapsedText").Split(':');
            return parts.Length == 2 ? int.Parse(parts[0]) * 60 + int.Parse(parts[1]) : -1;
        }
        Assert.True(Retry.WhileFalse(() => Elapsed() >= from && Elapsed() <= to, TimeSpan.FromSeconds(20)).Success,
            $"The player shows {NameOf("ElapsedText")}, not {from}-{to} seconds.");
    }

    /// <summary>
    /// What UI Automation sees in the main window, for failure messages. Call it only once something has failed, not in an
    /// argument of Assert.True: walking the window while a page changes throws for elements that are just going away.
    /// </summary>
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

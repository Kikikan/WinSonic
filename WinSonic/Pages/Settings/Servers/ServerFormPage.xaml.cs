using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using WinSonic.Model;
using WinSonic.Model.Api;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages.Settings.Servers;

/// <summary>Adds a server or, when navigated to with one, edits it. It is only saved if the app can sign in to it.</summary>
public sealed partial class ServerFormPage : Page, INotifyPropertyChanged
{
    private bool _isIdle = true;

    /// <summary>False while a server is asked, when the details it is asked with can't be changed.</summary>
    public bool IsIdle
    {
        get => _isIdle;
        private set
        {
            if (_isIdle != value)
            {
                _isIdle = value;
                OnPropertyChanged(nameof(IsIdle));
            }
        }
    }

    private Server? oldServer;
    private bool hasLeft;

    public ServerFormPage()
    {
        InitializeComponent();
        // Not in the XAML: there it would already be raised before the fields it changes exist.
        SignInMethodBar.SelectionChanged += SignInMethodBar_SelectionChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // On the item, and not in the XAML: the bar selects the item marked like this once it loads, whatever its SelectedItem was.
        (e.Parameter is Server { UsesApiKey: true } ? ApiKeyTab : PasswordTab).IsSelected = true;
        if (e.Parameter is Server server)
        {
            oldServer = server;
            NameTextBox.Text = server.Name;
            URLTextBox.Text = server.Address;
            UsernameTextBox.Text = server.Username;
            // Left empty, the saved password or key is kept.
            PasswordTextBox.PlaceholderText = "Unchanged";
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        hasLeft = true;
    }

    private bool UsesApiKey => SignInMethodBar.SelectedItem == ApiKeyTab;

    private void SignInMethodBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        // With a key, the server says whose it is.
        UsernameTextBox.Visibility = UsesApiKey ? Visibility.Collapsed : Visibility.Visible;
        PasswordTextBox.Header = UsesApiKey ? "API key" : "Password";
        if (oldServer == null)
        {
            PasswordTextBox.PlaceholderText = UsesApiKey ? "Created on the server's web page" : "Password";
        }
        HideConnectionResult();
    }

    // A result is only about the details it was tested with.
    private void Connection_TextChanged(object sender, TextChangedEventArgs e) => HideConnectionResult();

    private void Password_Changed(object sender, RoutedEventArgs e) => HideConnectionResult();

    private async void TestConnectionButton_Click(object sender, RoutedEventArgs e)
    {
        if (await Connect(TestConnectionButton, showFeatures: true) is Server server)
        {
            ShowResult(InfoBarSeverity.Success, "Connection successful", server.UsesApiKey ? $"Signed in as {server.Username}." : "");
        }
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (await Connect(SaveButton, showFeatures: false) is not Server server)
        {
            return;
        }
        var roamingSettings = App.Current.RoamingSettings;
        bool saved = oldServer == null
            ? roamingSettings.ServerSettings.AddServer(server)
            : roamingSettings.ServerSettings.ReplaceServer(oldServer, server);
        if (!saved)
        {
            ShowResult(InfoBarSeverity.Error, "Not saved", oldServer == null
                ? "This account on this server is already saved."
                : "This server was deleted in the meantime.");
            return;
        }
        roamingSettings.SaveSetting(roamingSettings.ServerSettings);
        Frame.GoBack();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => Frame.GoBack();

    /// <summary>Signs in with the entered details. Shows what went wrong and returns null if that fails.</summary>
    /// <returns>The server, or null also if the page was left before it answered.</returns>
    private async Task<Server?> Connect(Button pressed, bool showFeatures)
    {
        IsIdle = false;
        ConnectionRing.IsActive = true;
        HideConnectionResult();
        string messageText;
        string? helpUrl = null;
        try
        {
            var server = CreateServer();
            await SubsonicApiHelper.SignIn(server);
            if (showFeatures && await server.GetExtensions() is { IsKnown: true } extensions)
            {
                ShowFeatures(extensions);
            }
            return hasLeft ? null : server;
        }
        catch (SubsonicApiException ex)
        {
            messageText = $"Subsonic error: {ex.Message}";
            if (ex.Code is 41 or 42 && !UsesApiKey)
            {
                messageText += "\nThis server wants an API key: choose the \u201cAPI key\u201d tab.";
            }
            helpUrl = ex.HelpUrl;
        }
        catch (ArgumentException ex)
        {
            messageText = ex.Message;
        }
        catch (TaskCanceledException)
        {
            messageText = "No response was received.";
        }
        catch (Exception ex)
        {
            messageText = $"An unexpected error occurred: {ex.Message}";
        }
        finally
        {
            ConnectionRing.IsActive = false;
            IsIdle = true;
            if (!hasLeft)
            {
                // Disabling the button moved the focus to Cancel, where pressing Enter again would lose the input.
                pressed.Focus(FocusState.Programmatic);
            }
        }
        ShowResult(InfoBarSeverity.Error, "Couldn't connect", messageText, helpUrl);
        return null;
    }

    private Server CreateServer()
    {
        if (!Uri.TryCreate(URLTextBox.Text.Trim(), UriKind.Absolute, out var address) || !IsWebAddress(address))
        {
            throw new ArgumentException("Enter the server's full URL, starting with http:// or https://.");
        }
        if (oldServer != null && oldServer.UsesApiKey == UsesApiKey && string.IsNullOrEmpty(PasswordTextBox.Password))
        {
            return new Server(NameTextBox.Text, URLTextBox.Text, UsernameTextBox.Text, oldServer);
        }
        if (!UsesApiKey)
        {
            return new Server(NameTextBox.Text, URLTextBox.Text, UsernameTextBox.Text, PasswordTextBox.Password);
        }
        if (string.IsNullOrWhiteSpace(PasswordTextBox.Password))
        {
            throw new ArgumentException("Enter the API key.");
        }
        return Server.WithApiKey(NameTextBox.Text, URLTextBox.Text, PasswordTextBox.Password);
    }

    private static bool IsWebAddress(Uri uri) => uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp;

    private void ShowResult(InfoBarSeverity severity, string title, string message, string? helpUrl = null)
    {
        ConnectionInfoBar.Severity = severity;
        ConnectionInfoBar.Title = title;
        ConnectionInfoBar.Message = message;
        ConnectionInfoBar.ActionButton = Uri.TryCreate(helpUrl, UriKind.Absolute, out var help) && IsWebAddress(help)
            ? new HyperlinkButton { Content = "Open the server's help page", NavigateUri = help }
            : null;
        ConnectionInfoBar.IsOpen = true;
    }

    // It is the last thing on the page, so in a small window it would open out of sight.
    private void ConnectionInfoBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ConnectionInfoBar.IsOpen)
        {
            ConnectionInfoBar.StartBringIntoView();
        }
    }

    private void ShowFeatures(ServerExtensions extensions)
    {
        FeatureList.Children.Clear();
        foreach (var (name, supported) in extensions.Features)
        {
            var row = new Grid { ColumnDefinitions = { new() { Width = new GridLength(24) }, new() } };
            var mark = new TextBlock { Text = supported ? "\u2713" : "\u2013" };
            var label = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(label, 1);
            // Screen readers get words instead of the mark.
            AutomationProperties.SetAccessibilityView(mark, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            AutomationProperties.SetName(label, $"{name}: {(supported ? "supported" : "not supported")}");
            row.Children.Add(mark);
            row.Children.Add(label);
            FeatureList.Children.Add(row);
        }
        ConnectionDetails.Visibility = Visibility.Visible;
    }

    private void HideConnectionResult()
    {
        ConnectionInfoBar.IsOpen = false;
        ConnectionDetails.Visibility = Visibility.Collapsed;
    }
}

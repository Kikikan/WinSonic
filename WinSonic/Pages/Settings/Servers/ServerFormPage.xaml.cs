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

/// <summary>
/// An empty page that can be used on its own or navigated to within a Frame.
/// </summary>
public sealed partial class ServerFormPage : Page, INotifyPropertyChanged
{
    private bool _isServerEditable = true;

    public bool IsServerEditable
    {
        get => _isServerEditable;
        private set
        {
            if (_isServerEditable != value)
            {
                _isServerEditable = value;
                OnPropertyChanged(nameof(IsServerEditable));
            }
        }
    }

    private bool _connectionSuccessful = false;

    public bool IsConnectionSuccessful
    {
        get => _connectionSuccessful;
        private set
        {
            if (_connectionSuccessful != value)
            {
                _connectionSuccessful = value;
                OnPropertyChanged(nameof(IsConnectionSuccessful));
            }
        }
    }

    private Server? oldServer;
    private Server? server;

    public ServerFormPage()
    {
        InitializeComponent();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is Server server)
        {
            oldServer = server;
            this.server = server;
            NameTextBox.Text = server.Name;
            URLTextBox.Text = server.Address;
            UsernameTextBox.Text = server.Username;
            SignInMethodRadioButtons.SelectedIndex = server.UsesApiKey ? 1 : 0;
            // Left empty, the saved password or key is kept.
            PasswordTextBox.PlaceholderText = "Unchanged";
        }
    }

    private bool UsesApiKey => SignInMethodRadioButtons.SelectedIndex == 1;

    private void SignInMethod_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // With a key, the server says whose it is.
        UsernameTextBox.Visibility = UsesApiKey ? Visibility.Collapsed : Visibility.Visible;
        PasswordTextBox.Header = UsesApiKey ? "API key" : "Password";
        if (oldServer == null)
        {
            PasswordTextBox.PlaceholderText = UsesApiKey ? "Created on the server's web page" : "Password";
        }
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        IsServerEditable = false;
        ConnectionTestRing.IsActive = true;
        TestConnectionButton.IsEnabled = false;
        TestConnectionText.Visibility = Visibility.Collapsed;
        IsConnectionSuccessful = false;
        HideConnectionResult();
        string messageText;
        string? helpUrl = null;
        try
        {
            bool keepSecret = oldServer != null && oldServer.UsesApiKey == UsesApiKey && string.IsNullOrEmpty(PasswordTextBox.Password);
            if (keepSecret)
            {
                server = new Server(NameTextBox.Text, URLTextBox.Text, UsernameTextBox.Text, oldServer!);
            }
            else if (UsesApiKey)
            {
                if (string.IsNullOrWhiteSpace(PasswordTextBox.Password))
                {
                    throw new ArgumentException("Enter the API key.");
                }
                server = Server.WithApiKey(NameTextBox.Text, URLTextBox.Text, PasswordTextBox.Password);
            }
            else
            {
                server = new Server(NameTextBox.Text, URLTextBox.Text, UsernameTextBox.Text, PasswordTextBox.Password);
            }
            await SubsonicApiHelper.SignIn(server);
            messageText = server.UsesApiKey ? $"The connection was successful. Signed in as {server.Username}." : "The connection was successful.";
            var extensions = await server.GetExtensions();
            if (extensions.IsKnown)
            {
                ShowFeatures(extensions);
            }
            IsConnectionSuccessful = true;
        }
        catch (SubsonicApiException ex)
        {
            messageText = $"Subsonic error: {ex.Message}";
            if (ex.Code is 41 or 42 && !UsesApiKey)
            {
                messageText += "\nThis server wants an API key: choose \u201cAPI key\u201d under \u201cSign in with\u201d.";
            }
            helpUrl = ex.HelpUrl;
        }
        catch (ArgumentException ex)
        {
            messageText = ex.Message;
        }
        catch (TaskCanceledException)
        {
            messageText = $"No response was received.";
        }
        catch (Exception ex)
        {
            messageText = $"An unexpected error occurred: {ex.Message}";
        }
        finally
        {
            ConnectionTestRing.IsActive = false;
            TestConnectionText.Visibility = Visibility.Visible;

            if (!IsConnectionSuccessful)
            {
                IsServerEditable = true;
            }
        }

        ConnectionInfoBar.Severity = IsConnectionSuccessful ? InfoBarSeverity.Success : InfoBarSeverity.Error;
        ConnectionInfoBar.Message = messageText;
        ConnectionInfoBar.ActionButton =
            Uri.TryCreate(helpUrl, UriKind.Absolute, out var help) && (help.Scheme == Uri.UriSchemeHttps || help.Scheme == Uri.UriSchemeHttp)
                ? new HyperlinkButton { Content = "Open the server's help page", NavigateUri = help }
                : null;
        ConnectionInfoBar.IsOpen = true;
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
        ConnectionDetails.IsExpanded = false;
        ConnectionDetails.Visibility = Visibility.Visible;
    }

    private void HideConnectionResult()
    {
        ConnectionInfoBar.IsOpen = false;
        ConnectionDetails.Visibility = Visibility.Collapsed;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (server is not null)
        {
            var roamingSettings = ((App)Application.Current).RoamingSettings;
            bool success;

            if (oldServer == null)
            {
                success = roamingSettings.ServerSettings.AddServer(server);
            }
            else
            {
                success = roamingSettings.ServerSettings.ReplaceServer(oldServer, server);
            }
            string message;
            if (success)
            {
                roamingSettings.SaveSetting(roamingSettings.ServerSettings);
                if (oldServer == null)
                {
                    message = "Server was successfully saved.";
                }
                else
                {
                    Frame.GoBack();
                    return;
                }
            }
            else
            {
                message = "Server is already saved.";
            }
            NameTextBox.Text = "";
            URLTextBox.Text = "";
            UsernameTextBox.Text = "";
            PasswordTextBox.Password = "";
            SignInMethodRadioButtons.SelectedIndex = 0;
            HideConnectionResult();
            IsServerEditable = true;
            IsConnectionSuccessful = false;

            TextBlock flyoutText = new()
            {
                Text = message,
                Padding = new Thickness(10)
            };


            Flyout flyout = new()
            {
                Content = flyoutText
            };

            flyout.ShowAt((FrameworkElement)sender);
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        IsServerEditable = true;
        IsConnectionSuccessful = false;
        HideConnectionResult();
        if (oldServer != null)
        {
            Frame.GoBack();
        }
    }
}

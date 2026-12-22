using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WinSonic.Controls
{
    /// <summary>The title of a group of settings, with a button that shows the details most people need only once.</summary>
    public sealed partial class SettingHeader : UserControl
    {
        public string Title
        {
            get => (string)GetValue(TitleProperty);
            set => SetValue(TitleProperty, value);
        }

        public static readonly DependencyProperty TitleProperty =
            DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingHeader), new PropertyMetadata(""));

        public string Info
        {
            get => (string)GetValue(InfoProperty);
            set => SetValue(InfoProperty, value);
        }

        public static readonly DependencyProperty InfoProperty =
            DependencyProperty.Register(nameof(Info), typeof(string), typeof(SettingHeader), new PropertyMetadata(""));

        public SettingHeader()
        {
            InitializeComponent();
        }

        private string GetInfoName(string title) => $"About {title.ToLowerInvariant()}";
    }
}

using System;
using System.Threading.Tasks;
using Strizh.Google;
using Windows.Graphics.Display;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Strizh.App
{
    /// <summary>Свой ключ Google вместо встроенного: у встроенного на всех один дневной лимит и не больше ста входов.</summary>
    public sealed partial class KeyPage : Page
    {
        public KeyPage()
        {
            InitializeComponent();
            TitleText.Text = Texts.OwnKey;
            AboutText.Text = Texts.OwnKeyNote;
            HelpText.Text = Texts.HowToGetKey;
            KeyBox.PlaceholderText = Texts.PasteKey;
            SaveButton.Content = Texts.CheckAndSave;
            RemoveButton.Content = Services.HasBuiltInKey ? Texts.UseBuiltInKey : Texts.RemoveKey;
            ShowState();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait;
        }

        private void ShowState()
        {
            StateText.Text = Services.HasOwnKey ? Texts.OwnKeyUsed : Services.HasBuiltInKey ? Texts.BuiltInKeyUsed : Texts.NoKeyUsed;
            RemoveButton.Visibility = Services.HasOwnKey ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            await ChangeAsync(async () =>
            {
                await Services.UseKeyAsync(ClientKey.Parse(KeyBox.Text));
                KeyBox.Text = ""; // секрету на экране больше делать нечего
                Note.Text = Services.IsSignedIn ? Texts.KeyAccepted : Texts.KeyAccepted + " " + Texts.NowSignIn;
            });
        }

        private async void OnRemoveClicked(object sender, RoutedEventArgs e)
        {
            if (await Navigation.AskAsync(Texts.RemoveKeyAsk))
                await ChangeAsync(() => Services.UseKeyAsync(null));
        }

        private async Task ChangeAsync(Func<Task> change)
        {
            SaveButton.IsEnabled = RemoveButton.IsEnabled = false;
            await Navigation.RunAsync(Progress, Note, change);
            SaveButton.IsEnabled = RemoveButton.IsEnabled = true;
            ShowState();
        }
    }
}

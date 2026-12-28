using Strizh.Google;
using Windows.Graphics.Display;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Strizh.App
{
    /// <summary>Все каналы, на которые подписан пользователь.</summary>
    public sealed partial class ChannelsPage : Page
    {
        public ChannelsPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled; // вернувшись с канала, список не должен прыгать наверх
            TitleText.Text = Texts.Subscriptions;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait;
            await Navigation.RunAsync(Progress, Note, async () =>
            {
                var channels = await Services.GetSubscriptionsAsync(false);
                if (ChannelList.ItemsSource != channels)
                    ChannelList.ItemsSource = channels;
                if (channels.Count == 0)
                    Note.Text = Texts.NoSubscriptions;
            });
        }

        private void OnChannelClicked(object sender, ItemClickEventArgs e)
        {
            Navigation.OpenChannel(Frame, ((Subscription)e.ClickedItem).ChannelId);
        }
    }
}

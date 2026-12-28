using System;
using System.Threading;
using System.Threading.Tasks;
using Strizh.Google;
using Strizh.YouTube;
using Windows.Graphics.Display;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Strizh.App
{
    /// <summary>Канал: видео, плейлисты и подписка.</summary>
    public sealed partial class ChannelPage : Page
    {
        private string _id;
        private string _subscription;
        private bool _arePlaylistsLoaded;

        public ChannelPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled; // чтобы возврат из видео не загружал список заново
            VideoTab.Header = Texts.Videos;
            PlaylistTab.Header = Texts.Playlists;
            AboutTab.Header = Texts.AboutChannel;
            Tabs.SelectionChanged += OnTabChanged;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait;
            var id = (string)e.Parameter;
            if (id == _id)
            {
                Navigation.RefreshWatched(VideoList);
                return;
            }
            _id = id;
            _arePlaylistsLoaded = false;
            Tabs.SelectedIndex = 0;
            TitleText.Text = DetailsText.Text = AboutText.Text = "";
            Picture.Address = null;
            VideoList.ItemsSource = PlaylistList.ItemsSource = null;
            SubscribeButton.Visibility = Visibility.Collapsed;
            await Navigation.RunAsync(Progress, Note, async () =>
            {
                var page = await Services.YouTube.GetChannelAsync(id, CancellationToken.None);
                TitleText.Text = page.Title;
                DetailsText.Text = page.Details;
                AboutText.Text = page.Description.Length == 0 ? Texts.NoAbout : page.Description;
                Picture.Address = page.Picture;
                VideoList.ItemsSource = new FeedList(page.Items, next => Services.YouTube.GetMoreAsync(next, CancellationToken.None));
                if (page.Items.Items.Count == 0)
                    Note.Text = Texts.NoVideos;
            });
            await ShowSubscriptionAsync(id);
        }

        private async void OnTabChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Tabs.SelectedItem != PlaylistTab || _arePlaylistsLoaded || _id == null)
                return;
            _arePlaylistsLoaded = await Navigation.RunAsync(Progress, Note, async () =>
            {
                var page = await Services.YouTube.GetChannelPlaylistsAsync(_id, CancellationToken.None);
                PlaylistList.ItemsSource = new FeedList(page.Items, next => Services.YouTube.GetMoreAsync(next, CancellationToken.None));
                if (page.Items.Items.Count == 0)
                    Note.Text = Texts.NoChannelPlaylists;
            });
        }

        private void OnItemClicked(object sender, ItemClickEventArgs e)
        {
            Navigation.Open(Frame, (FeedItem)e.ClickedItem);
        }

        private void OnItemHeld(object sender, HoldingRoutedEventArgs e)
        {
            Navigation.ShowMenu(Frame, e);
        }

        #region Подписка

        private async Task ShowSubscriptionAsync(string id)
        {
            if (!Services.IsSignedIn)
                return;
            try
            {
                var subscription = await Services.Google.FindSubscriptionAsync(id, CancellationToken.None);
                if (id != _id)
                    return; // открыли уже другой канал
                _subscription = subscription;
                ShowSubscribed();
                SubscribeButton.Visibility = Visibility.Visible;
            }
            catch (Exception)
            {
                // Без кнопки канал смотреть можно, а причину покажет вкладка «моё».
            }
        }

        private void ShowSubscribed()
        {
            SubscribeButton.IsChecked = _subscription != null;
            SubscribeButton.Content = _subscription != null ? Texts.Subscribed : Texts.Subscribe;
        }

        private async void OnSubscribeClicked(object sender, RoutedEventArgs e)
        {
            SubscribeButton.IsEnabled = false;
            await Navigation.RunAsync(Progress, Note, async () =>
            {
                if (_subscription == null)
                    _subscription = await Services.Google.SubscribeAsync(_id, CancellationToken.None);
                else
                {
                    await Services.Google.UnsubscribeAsync(_subscription, CancellationToken.None);
                    _subscription = null;
                }
                Services.ForgetSubscriptions();
            });
            ShowSubscribed(); // если не вышло, кнопка вернётся в прежний вид
            SubscribeButton.IsEnabled = true;
        }

        #endregion
    }
}

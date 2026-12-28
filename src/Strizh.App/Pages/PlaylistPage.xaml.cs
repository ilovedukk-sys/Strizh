using System;
using System.Threading;
using System.Threading.Tasks;
using Strizh.YouTube;
using Windows.Graphics.Display;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Strizh.App
{
    /// <summary>Плейлист: чужой, свой или понравившиеся видео.</summary>
    public sealed partial class PlaylistPage : Page
    {
        private PlaylistAddress _address;

        public PlaylistPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled; // чтобы возврат из видео не загружал список заново
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait;
            var address = (PlaylistAddress)e.Parameter;
            if (address == _address && VideoList.Items.Count > 0)
            {
                Navigation.RefreshWatched(VideoList);
                return;
            }
            _address = address;
            TitleText.Text = address.Title ?? "";
            DetailsText.Text = "";
            VideoList.ItemsSource = null;
            await Navigation.RunAsync(Progress, Note, async () =>
            {
                Feed feed;
                Func<string, Task<Feed>> load;
                if (address.IsOwn)
                {
                    load = next => address.Id == null ? Services.Google.GetLikedAsync(next, CancellationToken.None)
                        : Services.Google.GetPlaylistAsync(address.Id, next, CancellationToken.None);
                    feed = await load(null);
                }
                else
                {
                    var page = await Services.YouTube.GetPlaylistAsync(address.Id, CancellationToken.None);
                    TitleText.Text = page.Title.Length == 0 ? TitleText.Text : page.Title;
                    DetailsText.Text = page.Details;
                    load = next => Services.YouTube.GetMoreAsync(next, CancellationToken.None);
                    feed = page.Items;
                }
                VideoList.ItemsSource = new FeedList(feed, load);
                if (feed.Items.Count == 0)
                    Note.Text = Texts.NothingHere;
            });
        }

        private void OnItemHeld(object sender, HoldingRoutedEventArgs e)
        {
            Navigation.ShowMenu(Frame, e);
        }

        private void OnItemClicked(object sender, ItemClickEventArgs e)
        {
            Navigation.Open(Frame, (FeedItem)e.ClickedItem);
        }
    }
}

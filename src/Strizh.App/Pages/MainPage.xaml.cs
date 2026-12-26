using System;
using System.Threading;
using System.Threading.Tasks;
using Strizh.Google;
using Strizh.YouTube;
using Windows.Graphics.Display;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Strizh.App
{
    /// <summary>Лента, поиск, подписки и своё.</summary>
    public sealed partial class MainPage : Page
    {
        private const int HomeTab = 0;
        private const int SearchTab = 1;
        private const int ChannelTab = 2;
        private const int AccountTab = 3;

        private const string SignInNote = "Войдите в аккаунт Google на вкладке «моё», чтобы увидеть свои подписки.";

        private CancellationTokenSource _signIn;
        private CancellationTokenSource _suggesting;
        private bool _isStarted;

        public MainPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required; // вернувшись из видео, список не должен прыгать наверх
            Tabs.SelectionChanged += OnTabChanged;
            // Поле с подсказками забирает нажатие «ввода» себе, поэтому его приходится слушать и после этого.
            Query.AddHandler(KeyDownEvent, new KeyEventHandler(OnQueryKey), true);
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait;
            await Services.SaveAsync();
            // Пока лента пустая, каждый просмотр может её наполнить.
            if (!_isStarted || HomeList.Items.Count == 0)
                await LoadHomeAsync();
            _isStarted = true;
        }

        private void OnItemClicked(object sender, ItemClickEventArgs e)
        {
            Navigation.Open(Frame, (FeedItem)e.ClickedItem);
        }

        private async void OnRefresh(object sender, RoutedEventArgs e)
        {
            await LoadTabAsync(true);
        }

        private async void OnTabChanged(object sender, SelectionChangedEventArgs e)
        {
            FindButton.Visibility = Tabs.SelectedIndex == SearchTab ? Visibility.Visible : Visibility.Collapsed;
            if (_isStarted)
                await LoadTabAsync(false);
        }

        private async Task LoadTabAsync(bool isAsked)
        {
            if (Tabs.SelectedIndex == HomeTab && isAsked)
                await LoadHomeAsync();
            else if (Tabs.SelectedIndex == SearchTab && isAsked)
                await SearchAsync();
            else if (Tabs.SelectedIndex == ChannelTab && (isAsked || ChannelList.Items.Count == 0))
                await LoadChannelsAsync();
            else if (Tabs.SelectedIndex == AccountTab && _signIn == null && (isAsked || PlaylistList.Items.Count == 0))
                await ShowAccountAsync();
        }

        #region Лента и поиск

        private async Task LoadHomeAsync()
        {
            await Navigation.RunAsync(HomeProgress, HomeNote, async () =>
            {
                var feed = await HomeFeed.LoadAsync(Services.YouTube, Services.Google, CancellationToken.None);
                HomeList.ItemsSource = new FeedList(feed, next => Services.YouTube.GetHomeAsync(next, CancellationToken.None));
                if (feed.Items.Count == 0)
                    HomeNote.Text = "Лента пока пустая. Найдите что-нибудь через поиск и посмотрите хотя бы минуту: после двух-трёх видео YouTube начнёт её подбирать.";
            });
        }

        private async void OnQueryChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs e)
        {
            if (e.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
                return;
            _suggesting?.Cancel();
            var suggesting = _suggesting = new CancellationTokenSource();
            var query = sender.Text.Trim();
            try
            {
                await Task.Delay(300, suggesting.Token); // пока набирают, запросов не шлём
                var suggestions = query.Length == 0 ? null : await Services.YouTube.SuggestAsync(query, suggesting.Token);
                if (!suggesting.IsCancellationRequested)
                    sender.ItemsSource = suggestions;
            }
            catch (OperationCanceledException)
            {
            }
        }

        private async void OnSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs e)
        {
            sender.Text = (string)e.SelectedItem;
            await SearchAsync();
        }

        private async void OnQueryKey(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
                await SearchAsync();
        }

        private async void OnFind(object sender, RoutedEventArgs e)
        {
            await SearchAsync();
        }

        private async Task SearchAsync()
        {
            _suggesting?.Cancel();
            Query.ItemsSource = null;
            Focus(FocusState.Programmatic); // убирает клавиатуру
            var query = Query.Text.Trim();
            if (query.Length == 0)
                return;
            await Navigation.RunAsync(SearchProgress, SearchNote, async () =>
            {
                var feed = await Services.YouTube.SearchAsync(query, null, CancellationToken.None);
                SearchList.ItemsSource = new FeedList(feed, next => Services.YouTube.SearchAsync(query, next, CancellationToken.None));
                if (feed.Items.Count == 0)
                    SearchNote.Text = "Ничего не нашлось.";
            });
        }

        #endregion

        #region Подписки и плейлисты

        private async Task LoadChannelsAsync()
        {
            if (!Services.IsSignedIn)
            {
                ChannelList.ItemsSource = null;
                ChannelNote.Text = SignInNote;
                return;
            }
            await Navigation.RunAsync(ChannelProgress, ChannelNote, async () =>
            {
                var channels = await Services.Google.GetSubscriptionsAsync(CancellationToken.None);
                ChannelList.ItemsSource = channels;
                if (channels.Count == 0)
                    ChannelNote.Text = "Подписок в аккаунте нет.";
            });
        }

        private void OnChannelClicked(object sender, ItemClickEventArgs e)
        {
            Navigation.OpenChannel(Frame, ((Subscription)e.ClickedItem).ChannelId);
        }

        private void OnLikedClicked(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(PlaylistPage), new PlaylistAddress { Title = "Понравившиеся", IsOwn = true });
        }

        private void OnPlaylistClicked(object sender, ItemClickEventArgs e)
        {
            var item = (FeedItem)e.ClickedItem;
            Frame.Navigate(typeof(PlaylistPage), new PlaylistAddress { Id = item.Id, Title = item.Title, IsOwn = true });
        }

        #endregion

        #region Аккаунт

        private async Task ShowAccountAsync()
        {
            CodeText.Visibility = Visibility.Collapsed;
            AccountButton.Visibility = Services.Google == null ? Visibility.Collapsed : Visibility.Visible;
            LikedButton.Visibility = Services.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;
            AccountButton.Content = Services.IsSignedIn ? "выйти" : "войти";
            if (!Services.IsSignedIn)
            {
                PlaylistList.ItemsSource = null;
                AccountNote.Text = Services.Google == null
                    ? "Эта сборка сделана без ключа Google, поэтому войти в аккаунт пока нельзя. Лента, поиск и видео работают и без него."
                    : "Войдите в аккаунт Google: появятся ваши подписки, плейлисты и понравившиеся видео. Пароль здесь вводить не придётся.";
                return;
            }
            var isLoaded = await Navigation.RunAsync(AccountProgress, AccountNote, async () =>
            {
                var feed = await Services.Google.GetPlaylistsAsync(null, CancellationToken.None);
                PlaylistList.ItemsSource = new FeedList(feed, next => Services.Google.GetPlaylistsAsync(next, CancellationToken.None));
                AccountNote.Text = feed.Items.Count == 0 ? "Вы вошли. Своих плейлистов в аккаунте нет." : "Ваши плейлисты:";
            });
            if (!isLoaded && !Services.IsSignedIn)
            {
                // Google отозвал вход. Причина уже на экране.
                await Services.SaveAccountAsync();
                LikedButton.Visibility = Visibility.Collapsed;
                AccountButton.Content = "войти";
            }
        }

        private async void OnAccountClicked(object sender, RoutedEventArgs e)
        {
            var google = Services.Google;
            if (_signIn != null)
            {
                _signIn.Cancel();
                return;
            }
            if (google.IsSignedIn)
            {
                AccountButton.IsEnabled = false;
                await google.SignOutAsync(CancellationToken.None);
                await Services.SaveAccountAsync();
                AccountButton.IsEnabled = true;
                ChannelList.ItemsSource = null;
                await ShowAccountAsync();
                return;
            }

            _signIn = new CancellationTokenSource();
            AccountButton.Content = "отмена";
            AccountProgress.Visibility = Visibility.Visible;
            string error = null;
            try
            {
                var code = await google.StartAsync(_signIn.Token);
                AccountNote.Text = "На компьютере или другом телефоне откройте " + code.Address.Replace("https://www.", "") + " и введите код. Приложение не сворачивайте.";
                CodeText.Text = code.UserCode;
                CodeText.Visibility = Visibility.Visible;
                await google.FinishAsync(code, _signIn.Token);
                await Services.SaveAccountAsync();
            }
            catch (OperationCanceledException) when (_signIn.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                error = Navigation.Explain(exception);
            }
            _signIn = null;
            AccountProgress.Visibility = Visibility.Collapsed;
            await ShowAccountAsync();
            if (error != null)
                AccountNote.Text = error;
            else if (google.IsSignedIn && HomeList.Items.Count == 0)
                await LoadHomeAsync(); // теперь её есть из чего составить
        }

        #endregion
    }
}

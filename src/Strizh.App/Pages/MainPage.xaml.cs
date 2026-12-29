using System;
using System.Threading;
using System.Threading.Tasks;
using Strizh.YouTube;
using Windows.Graphics.Display;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Strizh.App
{
    /// <summary>Лента, новые видео подписок, поиск и своё.</summary>
    public sealed partial class MainPage : Page
    {
        // Пока список пуст, он показывается по частям: ждать всех каналов слишком долго.
        private const int NewsStep = 8;

        private CancellationTokenSource _signIn;
        private CancellationTokenSource _suggesting;
        private bool _isStarted;

        public MainPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required; // вернувшись из видео, список не должен прыгать наверх
            Tabs.Title = Texts.AppName.ToUpper();
            HomeTab.Header = Texts.Home;
            NewsTab.Header = Texts.Subscriptions;
            SearchTab.Header = Texts.Search;
            MineTab.Header = Texts.Mine;
            Query.PlaceholderText = Texts.WhatToFind;
            ChannelsButton.Content = Texts.AllChannels;
            HistoryButton.Content = Texts.History;
            LaterButton.Content = Texts.Later;
            LikedButton.Content = Texts.Liked;
            FindButton.Label = Texts.Find;
            RefreshButton.Label = Texts.Refresh;
            SettingsButton.Label = Texts.Settings;
            Tabs.SelectionChanged += OnTabChanged;
            // Поле с подсказками забирает нажатие «ввода» себе, поэтому его приходится слушать и после этого.
            Query.AddHandler(KeyDownEvent, new KeyEventHandler(OnQueryKey), true);
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait;
            Navigation.RefreshWatched(HomeList, NewsList, SearchList);
            await Services.SaveAsync();
            // Из настроек могли выйти из аккаунта или начать ленту заново.
            if (!Services.IsSignedIn)
                NewsList.ItemsSource = PlaylistList.ItemsSource = null;
            // Пока лента пустая, каждый просмотр может её наполнить.
            if (!_isStarted || HomeList.Items.Count == 0)
                await LoadHomeAsync();
            _isStarted = true;
            if (Tabs.SelectedItem == MineTab && _signIn == null)
                await ShowMineAsync(false);
        }

        private void OnItemClicked(object sender, ItemClickEventArgs e)
        {
            Navigation.Open(Frame, (FeedItem)e.ClickedItem);
        }

        private void OnItemHeld(object sender, HoldingRoutedEventArgs e)
        {
            Navigation.ShowMenu(Frame, e);
        }

        private void OnSettings(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(SettingsPage));
        }

        private async void OnRefresh(object sender, RoutedEventArgs e)
        {
            if (Tabs.SelectedItem == HomeTab)
                await LoadHomeAsync();
            else if (Tabs.SelectedItem == NewsTab)
                await LoadNewsAsync(true);
            else if (Tabs.SelectedItem == SearchTab)
                await SearchAsync();
            else if (_signIn == null)
                await ShowMineAsync(true);
        }

        private async void OnTabChanged(object sender, SelectionChangedEventArgs e)
        {
            FindButton.Visibility = Tabs.SelectedItem == SearchTab ? Visibility.Visible : Visibility.Collapsed;
            if (!_isStarted)
                return;
            if (Tabs.SelectedItem == NewsTab)
                await LoadNewsAsync(false);
            else if (Tabs.SelectedItem == MineTab && _signIn == null)
                await ShowMineAsync(false);
        }

        #region Лента

        private async Task LoadHomeAsync()
        {
            await Navigation.RunAsync(HomeProgress, HomeNote, async () =>
            {
                var feed = await HomeFeed.LoadAsync(Services.YouTube, Services.Google, CancellationToken.None);
                HomeList.ItemsSource = new FeedList(feed, next => Services.YouTube.GetHomeAsync(next, CancellationToken.None));
                if (feed.Items.Count == 0)
                    HomeNote.Text = Texts.EmptyHome;
            });
        }

        #endregion

        #region Новые видео подписок

        private async Task LoadNewsAsync(bool isAsked)
        {
            ChannelsButton.Visibility = Services.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;
            if (!Services.IsSignedIn)
            {
                NewsNote.Text = Texts.SignInForSubscriptions;
                return;
            }
            if (NewsList.Items.Count == 0)
                ShowNews(); // то, что известно с прошлого раза
            var isChanged = false;
            var isLoaded = await Navigation.RunAsync(NewsProgress, NewsNote, async () =>
            {
                var channels = await Services.GetSubscriptionsAsync(isAsked);
                if (channels.Count == 0)
                {
                    NewsNote.Text = Texts.NoSubscriptions;
                    return;
                }
                isChanged = await Services.News.RefreshAsync(channels, isAsked, DateTime.UtcNow, OnNewsProgress, CancellationToken.None);
                NewsNote.Text = "";
            });
            if (isChanged || NewsList.Items.Count == 0)
                ShowNews();
            if (isLoaded)
                await Services.SaveNewsAsync();
        }

        // Приходит из фонового потока.
        private async void OnNewsProgress(int ready, int all)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
            {
                if (NewsProgress.Visibility == Visibility.Collapsed)
                    return; // уже закончили, а это сообщение ещё стояло в очереди
                NewsNote.Text = ready < all ? Texts.CheckingChannels(ready, all) : "";
                if (NewsList.Items.Count < NewsStep && ready % NewsStep == 0)
                    ShowNews();
            });
        }

        private void ShowNews()
        {
            var items = Services.News.GetItems(DateTime.UtcNow);
            foreach (var item in items)
                item.Watched = Services.Library.ShareOf(item.Id);
            NewsList.ItemsSource = items;
        }

        private void OnChannelsClicked(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(ChannelsPage));
        }

        #endregion

        #region Поиск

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
                    SearchNote.Text = Texts.NothingFound;
            });
        }

        #endregion

        #region Своё

        private void OnHistoryClicked(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(LibraryPage), true);
        }

        private void OnLaterClicked(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(LibraryPage), false);
        }

        private void OnLikedClicked(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(PlaylistPage), new PlaylistAddress { Title = Texts.Liked, IsOwn = true });
        }

        private void OnPlaylistClicked(object sender, ItemClickEventArgs e)
        {
            var item = (FeedItem)e.ClickedItem;
            Frame.Navigate(typeof(PlaylistPage), new PlaylistAddress { Id = item.Id, Title = item.Title, IsOwn = true });
        }

        private async Task ShowMineAsync(bool isAsked)
        {
            CodeText.Visibility = Visibility.Collapsed;
            LikedButton.Visibility = Services.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;
            SignInButton.Visibility = Services.Google != null && !Services.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;
            SignInButton.Content = Texts.SignIn;
            KeyLink.Visibility = Services.IsSignedIn ? Visibility.Collapsed : Visibility.Visible;
            KeyLink.Content = Services.Google == null ? Texts.OwnKey : Texts.CannotSignIn;
            if (!Services.IsSignedIn)
            {
                AccountNote.Text = Services.Google == null ? Texts.NoKey : Texts.SignInNote;
                return;
            }
            if (PlaylistList.Items.Count > 0 && !isAsked)
                return;
            var isLoaded = await Navigation.RunAsync(AccountProgress, AccountNote, async () =>
            {
                var feed = await Services.Google.GetPlaylistsAsync(null, CancellationToken.None);
                PlaylistList.ItemsSource = new FeedList(feed, next => Services.Google.GetPlaylistsAsync(next, CancellationToken.None));
                AccountNote.Text = feed.Items.Count == 0 ? Texts.NoPlaylists : Texts.YourPlaylists;
            });
            if (!isLoaded && !Services.IsSignedIn)
            {
                // Google отозвал вход. Причина уже на экране.
                await Services.SaveAccountAsync();
                LikedButton.Visibility = Visibility.Collapsed;
                SignInButton.Visibility = KeyLink.Visibility = Visibility.Visible;
            }
        }

        private void OnKeyClicked(object sender, RoutedEventArgs e)
        {
            _signIn?.Cancel(); // начатый вход относится к прежнему ключу
            Frame.Navigate(typeof(KeyPage));
        }

        private async void OnSignInClicked(object sender, RoutedEventArgs e)
        {
            if (_signIn != null)
            {
                _signIn.Cancel();
                return;
            }
            var google = Services.Google;
            _signIn = new CancellationTokenSource();
            SignInButton.Content = Texts.Cancel;
            AccountProgress.Visibility = Visibility.Visible;
            string error = null;
            try
            {
                var code = await google.StartAsync(_signIn.Token);
                AccountNote.Text = Texts.EnterCode(code.Address.Replace("https://www.", ""));
                CodeText.Text = code.UserCode;
                CodeText.Visibility = Visibility.Visible;
                await google.FinishAsync(code, _signIn.Token);
                if (google == Services.Google) // пока вводили код, в настройках могли сменить ключ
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
            Services.ForgetSubscriptions();
            await ShowMineAsync(true);
            if (error != null)
                AccountNote.Text = error;
            else if (google.IsSignedIn && HomeList.Items.Count == 0)
                await LoadHomeAsync(); // теперь её есть из чего составить
        }

        #endregion
    }
}

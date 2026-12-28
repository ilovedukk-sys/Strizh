using System;
using System.Threading;
using System.Threading.Tasks;
using Strizh.Google;
using Strizh.YouTube;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Strizh.App
{
    /// <summary>То, что под видео: описание, похожие, комментарии и отметки.</summary>
    public sealed partial class PlayerPage
    {
        private VideoPage _page;
        private Rating _rating;

        /// <summary>Описание и похожие. Видео их не ждёт, а их ошибка ему не мешает.</summary>
        private async Task LoadPageAsync()
        {
            try
            {
                var page = await Services.YouTube.GetPageAsync(_id, _closed.Token);
                _page = page;
                TitleText.Text = page.Title.Length == 0 ? TitleText.Text : page.Title;
                ViewsText.Text = Join(page.Views, page.Date, page.Likes == null ? null : Texts.Likes(page.Likes));
                AuthorText.Text = page.ChannelTitle;
                SubscribersText.Text = page.Subscribers ?? "";
                ChannelPicture.Address = page.ChannelPicture;
                DescriptionText.Text = page.Description;
                RelatedList.ItemsSource = new FeedList(page.Related, next => Services.YouTube.GetMoreRelatedAsync(next, CancellationToken.None));
                await LoadCommentsAsync();
            }
            catch (Exception e)
            {
                if (!_closed.IsCancellationRequested)
                    DescriptionText.Text = Texts.NoDescription(Navigation.Explain(e));
            }
            await LoadMarksAsync();
        }

        private static string Join(params string[] parts)
        {
            var result = "";
            foreach (var part in parts)
                if (!string.IsNullOrEmpty(part))
                    result += (result.Length == 0 ? "" : " · ") + part;
            return result;
        }

        private void OnChannelTapped(object sender, TappedRoutedEventArgs e)
        {
            Navigation.OpenChannel(Frame, _page?.ChannelId);
        }

        private void OnRelatedHeld(object sender, HoldingRoutedEventArgs e)
        {
            Navigation.ShowMenu(Frame, e);
        }

        /// <summary>Надписи, которые не зависят от видео.</summary>
        private void ShowTexts()
        {
            AboutTab.Header = Texts.Description;
            RelatedTab.Header = Texts.Related;
            CommentTab.Header = Texts.Comments;
            QualityTab.Header = Texts.Quality;
            LaterButton.Content = Texts.LaterButton;
            ShareButton.Content = Texts.Share;
            SaveButton.Content = Texts.ToPlaylist;
            AutoButton.Content = Texts.Auto;
            // Это прочтёт экранный диктор: сами кнопки — значки.
            AutomationProperties.SetName(LikeButton, Texts.Like);
            AutomationProperties.SetName(DislikeButton, Texts.Dislike);
            AutomationProperties.SetName(BackButton, Texts.Back10);
            AutomationProperties.SetName(ForwardButton, Texts.Forward10);
            AutomationProperties.SetName(CaptionButton, Texts.Captions);
            AutomationProperties.SetName(FullScreenButton, Texts.FullScreen);
        }

        /// <summary>Видео, каким его стоит запомнить: в списке могли знать о нём меньше, чем известно теперь.</summary>
        private FeedItem Describe()
        {
            var length = _video != null && _video.Length > TimeSpan.Zero ? Clock(_video.Length) : _item.Badge;
            return FeedItem.Create(_id, TitleText.Text.Length > 0 ? TitleText.Text : _item.Title, _page?.ChannelTitle ?? _video?.Author ?? _item.Author, _page?.ChannelId ?? _item.ChannelId, length);
        }

        private void OnLaterClicked(object sender, RoutedEventArgs e)
        {
            Navigation.SetLater(Describe(), LaterButton.IsChecked == true);
        }

        private void OnShareClicked(object sender, RoutedEventArgs e)
        {
            Navigation.Share(Describe());
        }

        private void OnRelatedClicked(object sender, ItemClickEventArgs e)
        {
            Navigation.Open(Frame, (FeedItem)e.ClickedItem);
        }

        private async void OnPanelChanged(object sender, SelectionChangedEventArgs e)
        {
            await LoadCommentsAsync();
        }

        // Комментарии нужны не всем, поэтому загружаются, только когда их открыли.
        private async Task LoadCommentsAsync()
        {
            if (Panel.SelectedItem != CommentTab || _page == null || CommentList.Items.Count > 0)
                return;
            if (_page.Comments == null)
            {
                CommentNote.Text = Texts.CommentsOff;
                return;
            }
            await Navigation.RunAsync(CommentProgress, CommentNote, async () =>
            {
                var comments = await Services.YouTube.GetCommentsAsync(_page.Comments, _closed.Token);
                CommentList.ItemsSource = new CommentList(comments);
                CommentNote.Text = comments.Comments.Count == 0 ? Texts.NoComments : comments.Count ?? "";
            });
        }

        private async void OnAnswersTapped(object sender, TappedRoutedEventArgs e)
        {
            await ((CommentRow)((FrameworkElement)sender).DataContext).LoadAnswersAsync();
        }

        #region Отметки

        private async Task LoadMarksAsync()
        {
            if (!Services.IsSignedIn || _closed.IsCancellationRequested)
                return;
            try
            {
                _rating = await Services.Google.GetRatingAsync(_id, _closed.Token);
                ShowRating();
                Marks.Visibility = Visibility.Visible;
            }
            catch (Exception)
            {
                // Без кнопок видео смотреть можно, а причину покажет вкладка «моё».
            }
        }

        private void ShowRating()
        {
            LikeButton.IsChecked = _rating == Rating.Like;
            DislikeButton.IsChecked = _rating == Rating.Dislike;
        }

        private async void OnLikeClicked(object sender, RoutedEventArgs e)
        {
            await RateAsync(_rating == Rating.Like ? Rating.None : Rating.Like);
        }

        private async void OnDislikeClicked(object sender, RoutedEventArgs e)
        {
            await RateAsync(_rating == Rating.Dislike ? Rating.None : Rating.Dislike);
        }

        private async Task RateAsync(Rating rating)
        {
            LikeButton.IsEnabled = DislikeButton.IsEnabled = false;
            await MarkAsync(async () =>
            {
                await Services.Google.RateAsync(_id, rating, CancellationToken.None);
                _rating = rating;
            });
            ShowRating(); // если не вышло, кнопки вернутся в прежний вид
            LikeButton.IsEnabled = DislikeButton.IsEnabled = true;
        }

        private async void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            await MarkAsync(async () =>
            {
                var playlists = await Services.Google.GetPlaylistsAsync(null, _closed.Token);
                if (playlists.Items.Count == 0)
                {
                    MarkNote.Text = Texts.CreatePlaylist;
                    return;
                }
                var menu = new MenuFlyout();
                foreach (var playlist in playlists.Items)
                {
                    var item = new MenuFlyoutItem { Text = playlist.Title };
                    item.Click += async (s, a) => await MarkAsync(async () =>
                    {
                        await Services.Google.AddToPlaylistAsync(playlist.Id, _id, CancellationToken.None);
                        MarkNote.Text = Texts.AddedTo(playlist.Title);
                    });
                    menu.Items.Add(item);
                }
                menu.ShowAt(SaveButton);
            });
        }

        private async Task MarkAsync(Func<Task> action)
        {
            MarkNote.Text = "";
            try
            {
                await action();
            }
            catch (Exception e)
            {
                MarkNote.Text = Navigation.Explain(e);
            }
        }

        #endregion
    }
}

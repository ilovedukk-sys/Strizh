using System;
using System.Threading;
using System.Threading.Tasks;
using Strizh.Google;
using Strizh.YouTube;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Strizh.App
{
    /// <summary>То, что под видео: описание, похожие, комментарии и отметки.</summary>
    public sealed partial class PlayerPage
    {
        private const int CommentTab = 2;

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
                ViewsText.Text = Join(page.Views, page.Date, page.Likes == null ? null : "нравится: " + page.Likes);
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
                    DescriptionText.Text = "Описание не загрузилось. " + Navigation.Explain(e);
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
            if (Panel.SelectedIndex != CommentTab || _page == null || CommentList.Items.Count > 0)
                return;
            if (_page.Comments == null)
            {
                CommentNote.Text = "Комментарии к этому видео отключены.";
                return;
            }
            await Navigation.RunAsync(CommentProgress, CommentNote, async () =>
            {
                var comments = await Services.YouTube.GetCommentsAsync(_page.Comments, _closed.Token);
                CommentList.ItemsSource = new CommentList(comments);
                CommentNote.Text = comments.Comments.Count == 0 ? "Комментариев пока нет." : comments.Count ?? "";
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
                    MarkNote.Text = "Своих плейлистов в аккаунте нет: создайте их на сайте YouTube.";
                    return;
                }
                var menu = new MenuFlyout();
                foreach (var playlist in playlists.Items)
                {
                    var item = new MenuFlyoutItem { Text = playlist.Title };
                    item.Click += async (s, a) => await MarkAsync(async () =>
                    {
                        await Services.Google.AddToPlaylistAsync(playlist.Id, _id, CancellationToken.None);
                        MarkNote.Text = "Добавлено в «" + playlist.Title + "».";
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

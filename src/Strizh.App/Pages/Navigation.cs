using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Strizh.Google;
using Strizh.Media;
using Strizh.YouTube;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Input;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Strizh.App
{
    /// <summary>Какой плейлист открыть. Свой читается через аккаунт: чужим он может быть и не виден.</summary>
    internal sealed class PlaylistAddress
    {
        /// <summary>null — понравившиеся видео.</summary>
        public string Id;
        public string Title;
        public bool IsOwn;
    }

    /// <summary>Общее для страниц: переходы, меню видео, загрузка списков и объяснение ошибок.</summary>
    internal static class Navigation
    {
        private static bool _canShare;
        private static FeedItem _shared;

        #region Переходы

        public static void Open(Frame frame, FeedItem item)
        {
            if (item.Kind == FeedItemKind.Video)
                frame.Navigate(typeof(PlayerPage), item);
            else if (item.Kind == FeedItemKind.Channel)
                OpenChannel(frame, item.Id);
            else
                frame.Navigate(typeof(PlaylistPage), new PlaylistAddress { Id = item.Id, Title = item.Title });
        }

        public static void OpenChannel(Frame frame, string id)
        {
            if (id != null)
                frame.Navigate(typeof(ChannelPage), id);
        }

        #endregion

        #region Меню видео

        /// <summary>Меню по долгому нажатию на видео в любом списке.</summary>
        /// <param name="removeText">Чем список отличается от других: например, «убрать из истории».</param>
        public static void ShowMenu(Frame frame, HoldingRoutedEventArgs e, string removeText = null, Action<FeedItem> remove = null)
        {
            var element = e.OriginalSource as FrameworkElement;
            var item = element?.DataContext as FeedItem;
            if (e.HoldingState != HoldingState.Started || item == null || item.Kind != FeedItemKind.Video)
                return;
            e.Handled = true;
            var menu = new MenuFlyout();
            if (remove != null)
                Add(menu, removeText, () => remove(item));
            var isLater = Services.Library.IsLater(item.Id);
            if (!isLater)
                Add(menu, Texts.Later, () => SetLater(item, true));
            else if (removeText != Texts.RemoveFromLater)
                Add(menu, Texts.RemoveFromLater, () => SetLater(item, false));
            if (item.ChannelId != null)
                Add(menu, Texts.OpenChannel, () => OpenChannel(frame, item.ChannelId));
            Add(menu, Texts.Share, () => Share(item));
            menu.ShowAt(element);
        }

        private static void Add(MenuFlyout menu, string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (sender, e) => action();
            menu.Items.Add(item);
        }

        public static async void SetLater(FeedItem item, bool isLater)
        {
            Services.Library.SetLater(item, isLater);
            await Services.SaveAsync();
        }

        public static void Share(FeedItem item)
        {
            _shared = item;
            if (!_canShare)
                DataTransferManager.GetForCurrentView().DataRequested += OnShared;
            _canShare = true;
            DataTransferManager.ShowShareUI();
        }

        private static void OnShared(DataTransferManager sender, DataRequestedEventArgs e)
        {
            if (_shared == null)
                return;
            e.Request.Data.Properties.Title = _shared.Title;
            e.Request.Data.SetWebLink(new Uri("https://youtu.be/" + _shared.Id));
        }

        #endregion

        /// <summary>Обновляет полоски просмотренного: страница могла пролежать в памяти, пока видео смотрели.</summary>
        public static void RefreshWatched(params ListView[] lists)
        {
            foreach (var list in lists)
            {
                var items = list.ItemsSource as IEnumerable<FeedItem>;
                if (items != null)
                    foreach (var item in items)
                        item.Watched = Services.Library.ShareOf(item.Id);
            }
        }

        /// <summary>Показывает ход загрузки и её ошибку. Второй раз, пока идёт первый, не загружает.</summary>
        /// <returns>false, если не вышло.</returns>
        public static async Task<bool> RunAsync(ProgressBar progress, TextBlock note, Func<Task> action)
        {
            if (progress.Visibility == Visibility.Visible)
                return false;
            progress.Visibility = Visibility.Visible;
            note.Text = "";
            try
            {
                await action();
                return true;
            }
            catch (Exception e)
            {
                note.Text = Explain(e);
                return false;
            }
            finally
            {
                progress.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>Спрашивает, прежде чем что-то стереть.</summary>
        public static async Task<bool> AskAsync(string question)
        {
            var dialog = new MessageDialog(question);
            var yes = new UICommand(Texts.Yes);
            dialog.Commands.Add(yes);
            dialog.Commands.Add(new UICommand(Texts.Cancel));
            dialog.CancelCommandIndex = 1;
            return await dialog.ShowAsync() == yes;
        }

        public static string Explain(Exception e)
        {
            if (e is HttpRequestException || e is OperationCanceledException)
                return Texts.NoConnection(e.Message);
            if ((e as GoogleException)?.Error == "quotaExceeded" && !Services.HasOwnKey)
                return e.Message + ". " + Texts.OwnKeyLimit;
            return e is YouTubeException || e is LinkRefusedException || e is GoogleException ? e.Message : e.GetType().Name + ": " + e.Message;
        }
    }
}

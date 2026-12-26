using System;
using System.Net.Http;
using System.Threading.Tasks;
using Strizh.Google;
using Strizh.Media;
using Strizh.YouTube;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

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

    /// <summary>Общее для страниц: переходы, загрузка списков и объяснение ошибок.</summary>
    internal static class Navigation
    {
        public static void Open(Frame frame, FeedItem item)
        {
            if (item.Kind == FeedItemKind.Video)
                frame.Navigate(typeof(PlayerPage), item.Id);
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

        public static string Explain(Exception e)
        {
            if (e is HttpRequestException || e is OperationCanceledException)
                return "Нет связи с сервером. " + e.Message;
            return e is YouTubeException || e is LinkRefusedException || e is GoogleException ? e.Message : e.GetType().Name + ": " + e.Message;
        }
    }
}

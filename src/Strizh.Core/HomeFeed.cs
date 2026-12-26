using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Strizh.Google;
using Strizh.YouTube;

namespace Strizh
{
    /// <summary>
    /// Главная. Пока YouTube не подобрал ленту по просмотрам, она складывается из похожих на то, что человеку уже понравилось
    /// в его аккаунте.
    /// </summary>
    public static class HomeFeed
    {
        // Одно видео даёт два десятка похожих. Пяти хватает на длинный и разный список, а запросов немного.
        private const int Seeds = 5;

        public static async Task<Feed> LoadAsync(YouTubeClient youtube, GoogleAccount google, CancellationToken cancellation)
        {
            var feed = await youtube.GetHomeAsync(null, cancellation).ConfigureAwait(false);
            if (feed.Items.Count > 0 || google == null || !google.IsSignedIn)
                return feed;
            IReadOnlyList<FeedItem> liked;
            try
            {
                liked = (await google.GetLikedAsync(null, cancellation).ConfigureAwait(false)).Items;
            }
            catch (GoogleException)
            {
                return feed; // лимит исчерпан или вход отозван: об этом скажет вкладка аккаунта
            }
            return await FromLikedAsync(youtube, liked, new Random(), cancellation).ConfigureAwait(false);
        }

        internal static async Task<Feed> FromLikedAsync(YouTubeClient youtube, IReadOnlyList<FeedItem> liked, Random random, CancellationToken cancellation)
        {
            var known = new HashSet<string>();
            foreach (var video in liked)
                known.Add(video.Id); // это он уже видел

            var rest = new List<FeedItem>(liked);
            var loading = new List<Task<Feed>>();
            while (rest.Count > 0 && loading.Count < Seeds)
            {
                var index = random.Next(rest.Count); // при каждом обновлении лента будет другой
                loading.Add(LoadRelatedAsync(youtube, rest[index].Id, cancellation));
                rest.RemoveAt(index);
            }
            var lists = await Task.WhenAll(loading).ConfigureAwait(false);

            // По одному из каждого списка: иначе сверху оказалась бы одна тема.
            var result = new List<FeedItem>();
            for (var i = 0; ; i++)
            {
                var isEnd = true;
                foreach (var list in lists)
                    if (i < list.Items.Count)
                    {
                        isEnd = false;
                        if (list.Items[i].Kind == FeedItemKind.Video && known.Add(list.Items[i].Id))
                            result.Add(list.Items[i]);
                    }
                if (isEnd)
                    return new Feed { Items = result };
            }
        }

        private static async Task<Feed> LoadRelatedAsync(YouTubeClient youtube, string video, CancellationToken cancellation)
        {
            try
            {
                return (await youtube.GetPageAsync(video, cancellation).ConfigureAwait(false)).Related;
            }
            catch (Exception e) when (e is HttpRequestException || e is YouTubeException)
            {
                return new Feed { Items = new FeedItem[0] }; // хватит и остальных
            }
        }
    }
}

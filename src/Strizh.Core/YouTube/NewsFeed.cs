using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Strizh.Google;

namespace Strizh.YouTube
{
    /// <summary>
    /// Новые видео подписок. Каналы опрашиваются через RSS: он не требует ключа и не тратит общий дневной лимит, а на канал уходит 4 КБ.
    /// Прежние ответы хранятся, поэтому список виден сразу, а обновляется по мере ответов.
    /// </summary>
    public sealed class NewsFeed
    {
        private const string Address = "https://www.youtube.com/feeds/videos.xml?playlist_id=";
        private const int MaxPerChannel = 8;
        private const int MaxItems = 300;
        private const int Parallel = 4;

        private readonly object _lock = new object();
        private readonly HttpClient _http;
        private Dictionary<string, Channel> _channels = new Dictionary<string, Channel>();

        public NewsFeed(HttpClient http, string saved)
        {
            _http = http;
            Load(saved);
        }

        /// <summary>Изменилось с последнего сохранения.</summary>
        public bool IsChanged { get; private set; }

        /// <summary>Новые сверху.</summary>
        public IReadOnlyList<FeedItem> GetItems(DateTime now)
        {
            var result = new List<FeedItem>();
            lock (_lock)
                foreach (var channel in _channels.Values)
                    result.AddRange(channel.Videos);
            result.Sort((a, b) => b.Published.CompareTo(a.Published));
            if (result.Count > MaxItems)
                result.RemoveRange(MaxItems, result.Count - MaxItems);
            foreach (var video in result)
                video.Details = (video.Views > 0 ? Texts.Views(video.Views) + " · " : "") + Texts.Ago(video.Published, now);
            return result;
        }

        /// <summary>Опрашивает каналы, которые пора.</summary>
        /// <param name="isAsked">Обновить попросил человек: опрашиваются все, кроме только что опрошенных.</param>
        /// <param name="progress">Сколько каналов уже опрошено и сколько всего. Приходит из любого потока.</param>
        /// <returns>true, если появилось что-то новое.</returns>
        /// <exception cref="YouTubeException">YouTube не отвечает этому адресу.</exception>
        /// <exception cref="HttpRequestException">Не ответил ни один канал.</exception>
        public async Task<bool> RefreshAsync(IReadOnlyList<Subscription> subscriptions, bool isAsked, DateTime now, Action<int, int> progress, CancellationToken cancellation)
        {
            var due = new Queue<Channel>();
            var isChanged = false;
            lock (_lock)
            {
                var channels = new Dictionary<string, Channel>();
                foreach (var subscription in subscriptions)
                {
                    Channel channel;
                    if (subscription.ChannelId == null || channels.ContainsKey(subscription.ChannelId))
                        continue;
                    if (!_channels.TryGetValue(subscription.ChannelId, out channel))
                        channel = new Channel { Id = subscription.ChannelId };
                    channels.Add(channel.Id, channel);
                    if (now - channel.Checked > (isAsked ? TimeSpan.FromMinutes(1) : channel.GetPeriod(now)) || channel.Checked > now)
                        due.Enqueue(channel);
                }
                isChanged = channels.Count < _channels.Count; // от чего отписались, того в списке быть не должно
                IsChanged |= isChanged;
                _channels = channels;
            }

            var all = due.Count;
            var ready = 0;
            var failed = 0;
            Exception error = null;
            var workers = new List<Task>();
            for (var i = 0; i < Math.Min(Parallel, all); i++)
                workers.Add(Task.Run(async () =>
                {
                    while (true)
                    {
                        Channel channel;
                        lock (due)
                        {
                            if (due.Count == 0 || error is YouTubeException)
                                return;
                            channel = due.Dequeue();
                        }
                        try
                        {
                            var videos = await LoadAsync(channel.Id, cancellation).ConfigureAwait(false);
                            lock (_lock)
                            {
                                isChanged |= channel.Update(videos);
                                channel.Checked = now;
                                IsChanged = true;
                            }
                        }
                        catch (Exception e) when (e is HttpRequestException || e is IOException || e is YouTubeException || (e is OperationCanceledException && !cancellation.IsCancellationRequested))
                        {
                            lock (due)
                            {
                                failed++;
                                error = error as YouTubeException ?? e;
                            }
                        }
                        progress?.Invoke(Interlocked.Increment(ref ready), all);
                    }
                }));
            await Task.WhenAll(workers).ConfigureAwait(false);
            if (error is YouTubeException || (failed == all && error != null))
                throw error;
            return isChanged;
        }

        private async Task<List<FeedItem>> LoadAsync(string channel, CancellationToken cancellation)
        {
            // В таком плейлисте лежат обычные видео канала: Shorts и эфиры в него не входят.
            var id = channel.StartsWith("UC", StringComparison.Ordinal) ? "UULF" + channel.Substring(2) : channel;
            using (var request = new HttpRequestMessage(HttpMethod.Get, Address + Uri.EscapeDataString(id)))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", YouTubeClient.UserAgent);
                using (var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound)
                        return new List<FeedItem>(); // обычных видео у канала нет
                    if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                        throw new YouTubeException(Texts.AddressBlocked);
                    if (!response.IsSuccessStatusCode)
                        throw new HttpRequestException(Texts.YouTubeAnswered((int)response.StatusCode, "feeds"));
                    try
                    {
                        return Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    }
                    catch (Exception e) when (e is XmlException || e is FormatException)
                    {
                        throw new HttpRequestException(Texts.BadNews, e);
                    }
                }
            }
        }

        internal static List<FeedItem> Parse(string text)
        {
            var videos = new List<FeedItem>();
            FeedItem video = null;
            using (var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CheckCharacters = false }))
                for (reader.Read(); !reader.EOF;)
                {
                    if (reader.NodeType == XmlNodeType.Element && reader.Name == "entry")
                    {
                        if (videos.Count == MaxPerChannel)
                            break; // остальные старше
                        video = new FeedItem();
                        videos.Add(video);
                    }
                    if (reader.NodeType != XmlNodeType.Element || video == null)
                    {
                        reader.Read();
                        continue;
                    }
                    // Чтение содержимого само переходит к следующему месту.
                    switch (reader.Name)
                    {
                        case "yt:videoId":
                            video.Id = reader.ReadElementContentAsString();
                            video.Picture = FeedItem.PictureOf(video.Id);
                            break;
                        case "yt:channelId":
                            video.ChannelId = reader.ReadElementContentAsString();
                            break;
                        case "title":
                            video.Title = reader.ReadElementContentAsString();
                            break;
                        case "name":
                            video.Author = reader.ReadElementContentAsString();
                            break;
                        case "published":
                            video.Published = DateTimeOffset.Parse(reader.ReadElementContentAsString(), CultureInfo.InvariantCulture).UtcDateTime;
                            break;
                        case "media:statistics":
                            long views;
                            long.TryParse(reader.GetAttribute("views"), out views);
                            video.Views = views;
                            reader.Read();
                            break;
                        default:
                            reader.Read();
                            break;
                    }
                }
            videos.RemoveAll(item => string.IsNullOrEmpty(item.Id) || string.IsNullOrEmpty(item.Title));
            videos.Sort((a, b) => b.Published.CompareTo(a.Published));
            return videos;
        }

        #region Хранение

        private void Load(string saved)
        {
            if (string.IsNullOrEmpty(saved))
                return;
            Json json;
            try
            {
                json = Json.Parse(saved);
            }
            catch (FormatException)
            {
                return;
            }
            foreach (var item in json["channels"].Items)
            {
                var channel = new Channel { Id = item["id"].Text, Checked = new DateTime(Math.Max(0, Math.Min(DateTime.MaxValue.Ticks, item["checked"].Number)), DateTimeKind.Utc) };
                foreach (var video in item["videos"].Items)
                    if (FeedItem.Read(video) != null)
                        channel.Videos.Add(FeedItem.Read(video));
                if (channel.Id != null)
                    _channels[channel.Id] = channel;
            }
        }

        public string Save()
        {
            var channels = new List<object>();
            IsChanged = false;
            lock (_lock)
                foreach (var channel in _channels.Values)
                {
                    var videos = new List<object>();
                    foreach (var video in channel.Videos)
                        videos.Add(video.Write());
                    channels.Add(Json.Map("id", channel.Id, "checked", channel.Checked.Ticks.ToString(CultureInfo.InvariantCulture), "videos", videos));
                }
            return Json.Write(Json.Map("channels", channels));
        }

        /// <summary>После выхода из аккаунта подписок не остаётся.</summary>
        public void Clear()
        {
            lock (_lock)
                _channels = new Dictionary<string, Channel>();
            IsChanged = true;
        }

        #endregion

        private sealed class Channel
        {
            public string Id;
            public DateTime Checked;
            public List<FeedItem> Videos = new List<FeedItem>();

            /// <summary>Как часто спрашивать сам канал: те, где давно ничего не выходило, не стоят запроса каждый раз.</summary>
            public TimeSpan GetPeriod(DateTime now)
            {
                if (Checked == default(DateTime))
                    return TimeSpan.Zero;
                var silence = Videos.Count == 0 ? TimeSpan.MaxValue : now - Videos[0].Published;
                return silence < TimeSpan.FromDays(14) ? TimeSpan.FromMinutes(20) : silence < TimeSpan.FromDays(90) ? TimeSpan.FromHours(3) : TimeSpan.FromHours(24);
            }

            public bool Update(List<FeedItem> videos)
            {
                var isNew = videos.Count > 0 && (Videos.Count == 0 || Videos[0].Id != videos[0].Id);
                Videos = videos;
                return isNew;
            }
        }
    }
}

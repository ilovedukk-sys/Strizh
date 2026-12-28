using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Strizh.Media;

namespace Strizh.YouTube
{
    /// <summary>Запросы к YouTube без аккаунта: лента, поиск, видео и сообщения о просмотре.</summary>
    public sealed class YouTubeClient
    {
        private const string Api = "https://www.youtube.com/youtubei/v1/";

        // Слово gzip здесь не для красоты: без него сервер незнакомым программам ответ не сжимает.
        private const string UserAgent = "Mozilla/5.0 (Windows Phone 8.1; ARM; Trident/7.0) Strizh/0.1 gzip";

        private const string Continued = "(richItemRenderer.content(" + FeedReader.Cards + ")," + FeedReader.Cards + "," + FeedReader.Next + ")";
        private const string MoreFields = "onResponseReceivedActions.appendContinuationItemsAction.continuationItems" + Continued;
        private const string HomeFields = "responseContext.visitorData,contents.twoColumnBrowseResultsRenderer.tabs.tabRenderer.content.richGridRenderer.contents(richItemRenderer.content("
            + FeedReader.Cards + ")," + FeedReader.Next + ")," + MoreFields;
        private const string Sections = "(itemSectionRenderer.contents(" + FeedReader.Cards + "," + FeedReader.ChannelCard + ")," + FeedReader.Next + ")";
        private const string SearchFields = "responseContext.visitorData,contents.twoColumnSearchResultsRenderer.primaryContents.sectionListRenderer.contents" + Sections
            + ",onResponseReceivedCommands.appendContinuationItemsAction.continuationItems" + Sections;
        private const string RelatedFields = "onResponseReceivedEndpoints.appendContinuationItemsAction.continuationItems" + Continued;
        private const string PlayerFields = "playabilityStatus(status,reason),videoDetails(videoId,title,author,lengthSeconds,isLive),"
            + "playbackTracking(videostatsPlaybackUrl.baseUrl,videostatsWatchtimeUrl.baseUrl),streamingData.adaptiveFormats"
            + "(itag,url,mimeType,width,height,fps,bitrate,contentLength,lastModified,indexRange,audioTrack.audioIsDefault,isDrc)," + CaptionFields;
        private const string CaptionFields = "captions.playerCaptionsTracklistRenderer.captionTracks(baseUrl,name" + FeedReader.Text + ",languageCode,kind,isTranslatable)";

        private readonly HttpClient _http;
        private readonly string _language;
        private readonly string _region;
        private volatile string _refused; // чьи ссылки не сработали в последний раз
        private volatile YouTubeSettings _settings;
        private readonly ConcurrentDictionary<string, bool> _unmasked = new ConcurrentDictionary<string, bool>(); // какие списки полей YouTube отверг

        /// <param name="settings">null — вшитые в приложение.</param>
        public YouTubeClient(HttpClient http, YouTubeSession session, string language, string region, YouTubeSettings settings = null)
        {
            _settings = settings ?? YouTubeSettings.BuiltIn;
            _http = http;
            Session = session;
            _language = language;
            _region = region;
        }

        public YouTubeSession Session { get; }

        /// <summary>Чем представляться YouTube. Менять можно в любой момент.</summary>
        public YouTubeSettings Settings
        {
            get { return _settings; }
            set { _settings = value; }
        }

        #region Списки

        /// <summary>Персональная лента. В новом сеансе она пустая, пока что-нибудь не посмотрят.</summary>
        /// <param name="next">Продолжение из прошлого ответа или null.</param>
        public async Task<Feed> GetHomeAsync(string next, CancellationToken cancellation)
        {
            return FeedReader.Read(await AskAsync("browse", next == null ? "browseId" : "continuation", next ?? "FEwhat_to_watch", null, HomeFields, cancellation).ConfigureAwait(false));
        }

        /// <summary>Видео, каналы и плейлисты.</summary>
        public async Task<Feed> SearchAsync(string query, string next, CancellationToken cancellation)
        {
            return FeedReader.Read(await AskAsync("search", next == null ? "query" : "continuation", next ?? query, null, SearchFields, cancellation).ConfigureAwait(false));
        }

        /// <summary>Подсказки к недописанному запросу. Их отсутствие — не ошибка.</summary>
        public async Task<IReadOnlyList<string>> SuggestAsync(string query, CancellationToken cancellation)
        {
            var result = new List<string>();
            using (var request = new HttpRequestMessage(HttpMethod.Get, "https://suggestqueries.google.com/complete/search?client=firefox&ds=yt&oe=utf-8&hl=" + _language
                + "&q=" + Uri.EscapeDataString(query)))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                try
                {
                    using (var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false))
                        if (response.IsSuccessStatusCode)
                            foreach (var item in Json.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false))[1].Items)
                                if (item.Text != null)
                                    result.Add(item.Text);
                }
                catch (Exception e) when (e is HttpRequestException || e is System.IO.IOException || e is FormatException)
                {
                }
            }
            return result;
        }

        /// <summary>Видео канала, новые сверху.</summary>
        public Task<ListPage> GetChannelAsync(string id, CancellationToken cancellation)
        {
            return GetListAsync(id, "EgZ2aWRlb3PyBgQKAjoA", cancellation);
        }

        public Task<ListPage> GetChannelPlaylistsAsync(string id, CancellationToken cancellation)
        {
            return GetListAsync(id, "EglwbGF5bGlzdHPyBgQKAkIA", cancellation);
        }

        public Task<ListPage> GetPlaylistAsync(string id, CancellationToken cancellation)
        {
            return GetListAsync("VL" + id, null, cancellation);
        }

        private async Task<ListPage> GetListAsync(string id, string tab, CancellationToken cancellation)
        {
            return ListPage.Read(await AskAsync("browse", "browseId", id, tab, ListPage.Mask, cancellation).ConfigureAwait(false));
        }

        /// <summary>Продолжение списка канала или плейлиста.</summary>
        public async Task<Feed> GetMoreAsync(string next, CancellationToken cancellation)
        {
            return FeedReader.Read(await AskAsync("browse", "continuation", next, null, MoreFields, cancellation).ConfigureAwait(false));
        }

        /// <summary>Описание видео и похожие на него.</summary>
        public async Task<VideoPage> GetPageAsync(string video, CancellationToken cancellation)
        {
            return VideoPage.Read(await AskAsync("next", "videoId", video, null, VideoPage.Mask, cancellation).ConfigureAwait(false));
        }

        /// <summary>Продолжение похожих.</summary>
        public async Task<Feed> GetMoreRelatedAsync(string next, CancellationToken cancellation)
        {
            return FeedReader.Read(await AskAsync("next", "continuation", next, null, RelatedFields, cancellation).ConfigureAwait(false));
        }

        /// <param name="next">VideoPage.Comments, CommentPage.Next или Comment.Replies.</param>
        public async Task<CommentPage> GetCommentsAsync(string next, CancellationToken cancellation)
        {
            return CommentPage.Read(await AskAsync("next", "continuation", next, null, CommentPage.Mask, cancellation).ConfigureAwait(false));
        }

        private async Task<Json> AskAsync(string method, string name, string value, string tab, string fields, CancellationToken cancellation)
        {
            var web = _settings.WebVersion;
            var client = Json.Map("clientName", "WEB", "clientVersion", web, "hl", _language, "gl", _region, "visitorData", Session.Visitor);
            var body = Json.Map("context", Json.Map("client", client), name, value, "params", tab);
            var answer = await PostAsync(method, body, 1, web, UserAgent, fields, Session, cancellation).ConfigureAwait(false);
            Session.Visitor = Session.Visitor ?? answer["responseContext"]["visitorData"].Text;
            return answer;
        }

        #endregion

        #region Видео

        /// <summary>Открывает видео. Если один клиент получил отказ, пробует других.</summary>
        /// <param name="refused">
        /// Клиент, ссылки которого только что не сработали, или null. Его очередь теперь последняя и для следующих видео: чаще всего
        /// отказ касается всего сеанса, и каждое видео начиналось бы с лишнего запроса.
        /// </param>
        /// <exception cref="YouTubeException">Видео закрыто для всех.</exception>
        public async Task<Video> OpenAsync(string id, string refused, CancellationToken cancellation)
        {
            if (Session.Visitor == null)
                Session.Visitor = await CreateVisitorAsync(Session, cancellation).ConfigureAwait(false);
            _refused = refused ?? _refused;
            string reason = null;
            Video tracked = null; // просмотры засчитываются только нашему сеансу
            // Второй круг идёт от имени нового посетителя: проверка «вы не бот» часто относится к сеансу, а не к видео.
            for (var round = 0; round < 2; round++)
            {
                var session = round == 0 ? Session : new YouTubeSession();
                if (round > 0)
                    session.Visitor = await CreateVisitorAsync(session, cancellation).ConfigureAwait(false);
                foreach (var client in Order(_refused))
                {
                    var answer = await AskPlayerAsync(id, client, session, cancellation).ConfigureAwait(false);
                    var video = Read(id, client, answer);
                    if (round == 0 && video.PlaybackUrl != null)
                        tracked = tracked ?? video;
                    if (video.Formats.Count > 0 || video.IsLive)
                    {
                        video.PlaybackUrl = tracked?.PlaybackUrl;
                        video.WatchtimeUrl = tracked?.WatchtimeUrl;
                        return video;
                    }
                    reason = answer["playabilityStatus"]["reason"].Text ?? reason;
                }
            }
            throw new YouTubeException(reason ?? "YouTube не дал ссылок на это видео");
        }

        private IEnumerable<PlayerClient> Order(string refused)
        {
            var clients = _settings.Clients;
            foreach (var client in clients)
                if (client.Name != refused)
                    yield return client;
            foreach (var client in clients)
                if (client.Name == refused)
                    yield return client;
        }

        private async Task<Json> AskPlayerAsync(string id, PlayerClient client, YouTubeSession session, CancellationToken cancellation)
        {
            var body = Json.Map("context", Json.Map("client", client.Describe(_language, _region, session.Visitor)), "videoId", id, "contentCheckOk", true, "racyCheckOk", true);
            return await PostAsync("player", body, client.Number, client.Version, client.UserAgent, PlayerFields, session, cancellation).ConfigureAwait(false);
        }

        private static Video Read(string id, PlayerClient client, Json answer)
        {
            var details = answer["videoDetails"];
            var formats = new List<MediaFormat>();
            if (answer["playabilityStatus"]["status"].Text == "OK")
                foreach (var item in answer["streamingData"]["adaptiveFormats"].Items)
                {
                    var type = item["mimeType"].Text ?? "";
                    var isVideo = type.Contains("avc1");
                    var format = new MediaFormat
                    {
                        Itag = (int)item["itag"].Number,
                        Url = item["url"].Text,
                        UserAgent = client.UserAgent,
                        Size = item["contentLength"].Number,
                        HeaderSize = (int)item["indexRange"]["end"].Number + 1,
                        Bitrate = (int)item["bitrate"].Number,
                        IsVideo = isVideo,
                        Width = (int)item["width"].Number,
                        Height = (int)item["height"].Number,
                        FramesPerSecond = (int)item["fps"].Number,
                        Version = item["lastModified"].Text,
                        IsMain = !item["isDrc"].IsTrue && (!item["audioTrack"].Exists || item["audioTrack"]["audioIsDefault"].IsTrue),
                    };
                    // Звук нужен в AAC LC: HE-AAC (mp4a.40.5) телефон может и не сыграть. Длина и оглавление есть у всех готовых видео.
                    if (format.Url != null && format.Size > 0 && format.HeaderSize > 1 && (isVideo || type.Contains("mp4a.40.2")))
                        formats.Add(format);
                }
            return new Video
            {
                Id = id,
                Title = details["title"].Text ?? "",
                Author = details["author"].Text ?? "",
                Length = TimeSpan.FromSeconds(details["lengthSeconds"].Number),
                IsLive = details["isLive"].IsTrue,
                Client = client.Name,
                Formats = formats,
                Captions = ReadCaptions(client, answer),
                PlaybackUrl = answer["playbackTracking"]["videostatsPlaybackUrl"]["baseUrl"].Text,
                WatchtimeUrl = answer["playbackTracking"]["videostatsWatchtimeUrl"]["baseUrl"].Text,
            };
        }

        #endregion

        #region Субтитры

        private static List<CaptionTrack> ReadCaptions(PlayerClient client, Json answer)
        {
            var tracks = new List<CaptionTrack>();
            foreach (var item in answer["captions"]["playerCaptionsTracklistRenderer"]["captionTracks"].Items)
                if (item["baseUrl"].Text != null && item["languageCode"].Text != null)
                    tracks.Add(new CaptionTrack
                    {
                        Name = FeedReader.TextOf(item["name"]) ?? item["languageCode"].Text,
                        Language = item["languageCode"].Text,
                        IsAutomatic = item["kind"].Text == "asr",
                        IsTranslatable = item["isTranslatable"].IsTrue,
                        Url = item["baseUrl"].Text,
                        UserAgent = client.UserAgent,
                    });
            return tracks;
        }

        /// <summary>Какие субтитры есть у видео. Если клиент, который его открыл, о них не сказал, спрашивает остальных.</summary>
        public async Task<IReadOnlyList<CaptionTrack>> GetCaptionTracksAsync(Video video, CancellationToken cancellation)
        {
            if (video.Captions != null && video.Captions.Count > 0)
                return video.Captions;
            foreach (var client in _settings.Clients)
                if (client.Name != video.Client)
                {
                    var tracks = ReadCaptions(client, await AskPlayerAsync(video.Id, client, Session, cancellation).ConfigureAwait(false));
                    if (tracks.Count > 0)
                    {
                        video.Captions = tracks;
                        return tracks;
                    }
                }
            return new CaptionTrack[0];
        }

        /// <param name="translation">На какой язык перевести; null — оставить как есть.</param>
        public async Task<Captions> GetCaptionsAsync(CaptionTrack track, string translation, CancellationToken cancellation)
        {
            // srv1 — самый простой формат: у автоматических субтитров он в десять раз меньше обычного.
            var address = track.Url + "&fmt=srv1" + (translation == null ? "" : "&tlang=" + Uri.EscapeDataString(translation));
            using (var request = new HttpRequestMessage(HttpMethod.Get, address))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", track.UserAgent + " gzip");
                using (var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false))
                {
                    if ((int)response.StatusCode == 429)
                        throw new YouTubeException(translation == null ? "YouTube сейчас не отдаёт субтитры: слишком много запросов." : "YouTube сейчас не переводит субтитры: слишком много запросов.");
                    if (!response.IsSuccessStatusCode)
                        throw new YouTubeException("YouTube не отдал субтитры: ответ " + (int)response.StatusCode);
                    var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    try
                    {
                        return Captions.Parse(text);
                    }
                    catch (FormatException e)
                    {
                        throw new YouTubeException(e.Message);
                    }
                }
            }
        }

        #endregion

        /// <summary>Сообщает YouTube о просмотре.</summary>
        internal async Task ReportAsync(string address, CancellationToken cancellation)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, address))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                Session.AddTo(request);
                using (var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false))
                    response.EnsureSuccessStatusCode();
            }
        }

        private async Task<string> CreateVisitorAsync(YouTubeSession session, CancellationToken cancellation)
        {
            var web = _settings.WebVersion;
            var client = Json.Map("clientName", "WEB", "clientVersion", web, "hl", _language, "gl", _region);
            var answer = await PostAsync("visitor_id", Json.Map("context", Json.Map("client", client)), 1, web, UserAgent, "responseContext.visitorData", session, cancellation)
                .ConfigureAwait(false);
            return answer["responseContext"]["visitorData"].Text;
        }

        /// <param name="fields">
        /// Какие поля нужны. Если хоть одного из них у YouTube больше нет, он отвечает 400 на весь запрос. Тогда ответ
        /// запрашивается целиком: это в десятки раз больше данных, зато приложение продолжает работать.
        /// </param>
        private async Task<Json> PostAsync(string method, object body, int client, string version, string userAgent, string fields, YouTubeSession session, CancellationToken cancellation)
        {
            var isMasked = !_unmasked.ContainsKey(fields);
            for (; ; isMasked = false)
                using (var request = new HttpRequestMessage(HttpMethod.Post, Api + method + "?prettyPrint=false"))
                {
                    request.Content = new StringContent(Json.Write(body), Encoding.UTF8, "application/json");
                    request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
                    request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", client.ToString());
                    request.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", version);
                    if (isMasked)
                        request.Headers.TryAddWithoutValidation("X-Goog-FieldMask", fields);
                    session.AddTo(request);
                    using (var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false))
                    {
                        session.ReadFrom(response);
                        if (response.StatusCode == HttpStatusCode.BadRequest && isMasked)
                            continue;
                        // Так Google отвечает адресам, с которых идёт слишком много запросов. Повторять сразу — делать только хуже.
                        if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                            throw new YouTubeException("YouTube временно не отвечает на запросы с вашего адреса. Подождите немного или смените сеть.");
                        if (!response.IsSuccessStatusCode)
                            throw new HttpRequestException("YouTube ответил " + (int)response.StatusCode + " на запрос " + method);
                        if (!isMasked)
                            _unmasked[fields] = true; // дело было в списке полей: больше его не посылаем
                        try
                        {
                            return Json.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                        }
                        catch (FormatException e)
                        {
                            throw new HttpRequestException("YouTube прислал непонятный ответ на запрос " + method, e);
                        }
                    }
                }
        }
    }
}

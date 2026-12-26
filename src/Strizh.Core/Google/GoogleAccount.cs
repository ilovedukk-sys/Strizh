using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Strizh.YouTube;

namespace Strizh.Google
{
    /// <summary>Google отказал. Текст можно показать на экране.</summary>
    public sealed class GoogleException : Exception
    {
        public GoogleException(string error, string message)
            : base(message)
        {
            Error = error;
        }

        /// <summary>Причина, как её назвал Google, например access_denied.</summary>
        public string Error { get; }
    }

    /// <summary>Код, который надо ввести на другом устройстве.</summary>
    public sealed class DeviceCode
    {
        /// <summary>Что ввести.</summary>
        public string UserCode { get; internal set; }

        /// <summary>Где ввести.</summary>
        public string Address { get; internal set; }

        /// <summary>Сколько код действует.</summary>
        public TimeSpan Lifetime { get; internal set; }

        internal string Code { get; set; }

        internal TimeSpan Interval { get; set; }
    }

    /// <summary>Канал, на который подписан пользователь.</summary>
    public sealed class Subscription
    {
        public string ChannelId { get; internal set; }

        public string Title { get; internal set; }

        public string Picture { get; internal set; }
    }

    public enum Rating
    {
        None,
        Like,
        Dislike,
    }

    /// <summary>
    /// Вход в аккаунт Google по коду и официальный YouTube Data API. Пароль сюда не попадает. Хранить нужно только RefreshToken, и
    /// хранить зашифрованным: он открывает YouTube этого человека.
    /// </summary>
    public sealed class GoogleAccount
    {
        private const string Scope = "https://www.googleapis.com/auth/youtube";
        private const string Api = "https://www.googleapis.com/youtube/v3/";

        private readonly HttpClient _http;
        private readonly string _clientId;
        private readonly string _clientSecret;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;
        private string _accessToken;
        private DateTime _expires;

        /// <param name="clientId">Ключ типа «TVs and Limited Input devices» из Google Cloud.</param>
        /// <param name="refreshToken">Сохранённый вход или null.</param>
        /// <param name="delay">Чем ждать; null — Task.Delay.</param>
        public GoogleAccount(HttpClient http, string clientId, string clientSecret, string refreshToken, Func<TimeSpan, CancellationToken, Task> delay = null)
        {
            _http = http;
            _clientId = clientId;
            _clientSecret = clientSecret;
            RefreshToken = refreshToken;
            _delay = delay ?? Task.Delay;
        }

        public string RefreshToken { get; private set; }

        public bool IsSignedIn
        {
            get { return RefreshToken != null; }
        }

        #region Вход

        public async Task<DeviceCode> StartAsync(CancellationToken cancellation)
        {
            var answer = await PostAsync("https://oauth2.googleapis.com/device/code", cancellation, "client_id", _clientId, "scope", Scope).ConfigureAwait(false);
            ThrowIfRefused(answer);
            return new DeviceCode
            {
                Code = answer["device_code"].Text,
                UserCode = answer["user_code"].Text,
                Address = answer["verification_url"].Text ?? "https://www.google.com/device",
                Lifetime = TimeSpan.FromSeconds(Math.Max(60, answer["expires_in"].Number)),
                Interval = TimeSpan.FromSeconds(Math.Max(5, answer["interval"].Number)),
            };
        }

        /// <summary>Ждёт, пока код введут на другом устройстве.</summary>
        /// <exception cref="GoogleException">Человек отказал, код устарел или ключ приложения не подошёл.</exception>
        public async Task FinishAsync(DeviceCode code, CancellationToken cancellation)
        {
            var interval = code.Interval;
            while (true)
            {
                await _delay(interval, cancellation).ConfigureAwait(false);
                Json answer;
                try
                {
                    answer = await PostAsync("https://oauth2.googleapis.com/token", cancellation, "client_id", _clientId, "client_secret", _clientSecret,
                        "device_code", code.Code, "grant_type", "urn:ietf:params:oauth:grant-type:device_code").ConfigureAwait(false);
                }
                catch (HttpRequestException)
                {
                    continue; // связь пропала; когда код устареет, об этом скажет сам Google
                }
                var error = answer["error"].Text;
                if (error == "slow_down")
                    interval += TimeSpan.FromSeconds(5);
                else if (error != "authorization_pending")
                {
                    ThrowIfRefused(answer);
                    if (answer["refresh_token"].Text == null)
                        throw new GoogleException("no_refresh_token", "Google не дал постоянного доступа");
                    RefreshToken = answer["refresh_token"].Text;
                    Remember(answer);
                    return;
                }
            }
        }

        /// <summary>Забывает вход и просит Google его отозвать.</summary>
        public async Task SignOutAsync(CancellationToken cancellation)
        {
            var token = RefreshToken;
            RefreshToken = _accessToken = null;
            if (token == null)
                return;
            try
            {
                await PostAsync("https://oauth2.googleapis.com/revoke", cancellation, "token", token).ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                // На телефоне входа уже нет. Отозвать доступ можно и в настройках аккаунта Google.
            }
        }

        private async Task<string> GetAccessTokenAsync(CancellationToken cancellation)
        {
            if (_accessToken != null && DateTime.UtcNow < _expires)
                return _accessToken;
            if (RefreshToken == null)
                throw new GoogleException("signed_out", "Нужно войти в аккаунт Google");
            var answer = await PostAsync("https://oauth2.googleapis.com/token", cancellation, "client_id", _clientId, "client_secret", _clientSecret,
                "refresh_token", RefreshToken, "grant_type", "refresh_token").ConfigureAwait(false);
            if (answer["error"].Text == "invalid_grant")
                RefreshToken = null; // доступ отозван или истёк: войти придётся заново
            ThrowIfRefused(answer);
            Remember(answer);
            return _accessToken;
        }

        private void Remember(Json answer)
        {
            _accessToken = answer["access_token"].Text;
            _expires = DateTime.UtcNow.AddSeconds(answer["expires_in"].Number - 60);
        }

        #endregion

        #region Подписки

        /// <summary>Все подписки по алфавиту.</summary>
        public async Task<IReadOnlyList<Subscription>> GetSubscriptionsAsync(CancellationToken cancellation)
        {
            var result = new List<Subscription>();
            string page = null;
            do
            {
                var answer = await AskAsync(HttpMethod.Get, "subscriptions?part=snippet&mine=true&maxResults=50&order=alphabetical"
                    + "&fields=nextPageToken,items(snippet(title,resourceId/channelId,thumbnails/default/url))" + PageOf(page), null, cancellation).ConfigureAwait(false);
                foreach (var item in answer["items"].Items)
                    result.Add(new Subscription
                    {
                        ChannelId = item["snippet"]["resourceId"]["channelId"].Text,
                        Title = item["snippet"]["title"].Text,
                        Picture = item["snippet"]["thumbnails"]["default"]["url"].Text,
                    });
                page = answer["nextPageToken"].Text;
            }
            while (page != null);
            return result;
        }

        /// <summary>Номер подписки на канал: он нужен, чтобы от неё отказаться.</summary>
        /// <returns>null, если подписки нет.</returns>
        public async Task<string> FindSubscriptionAsync(string channel, CancellationToken cancellation)
        {
            var answer = await AskAsync(HttpMethod.Get, "subscriptions?part=id&mine=true&fields=items/id&forChannelId=" + Uri.EscapeDataString(channel), null, cancellation).ConfigureAwait(false);
            return answer["items"][0]["id"].Text;
        }

        /// <returns>Номер новой подписки.</returns>
        public async Task<string> SubscribeAsync(string channel, CancellationToken cancellation)
        {
            var body = Json.Map("snippet", Json.Map("resourceId", Json.Map("kind", "youtube#channel", "channelId", channel)));
            return (await AskAsync(HttpMethod.Post, "subscriptions?part=snippet&fields=id", body, cancellation).ConfigureAwait(false))["id"].Text;
        }

        public Task UnsubscribeAsync(string subscription, CancellationToken cancellation)
        {
            return AskAsync(HttpMethod.Delete, "subscriptions?id=" + Uri.EscapeDataString(subscription), null, cancellation);
        }

        #endregion

        #region Отметки и плейлисты

        public async Task<Rating> GetRatingAsync(string video, CancellationToken cancellation)
        {
            var rating = (await AskAsync(HttpMethod.Get, "videos/getRating?id=" + Uri.EscapeDataString(video), null, cancellation).ConfigureAwait(false))["items"][0]["rating"].Text;
            return rating == "like" ? Rating.Like : rating == "dislike" ? Rating.Dislike : Rating.None;
        }

        public Task RateAsync(string video, Rating rating, CancellationToken cancellation)
        {
            return AskAsync(HttpMethod.Post, "videos/rate?id=" + Uri.EscapeDataString(video) + "&rating=" + rating.ToString().ToLowerInvariant(), null, cancellation);
        }

        /// <summary>Понравившиеся видео, новые сверху.</summary>
        public async Task<Feed> GetLikedAsync(string next, CancellationToken cancellation)
        {
            var answer = await AskAsync(HttpMethod.Get, "videos?part=snippet&myRating=like&maxResults=50&fields=nextPageToken,items(id,snippet(title,channelId,channelTitle))" + PageOf(next),
                null, cancellation).ConfigureAwait(false);
            var items = new List<FeedItem>();
            foreach (var item in answer["items"].Items)
                items.Add(new FeedItem
                {
                    Id = item["id"].Text,
                    Title = item["snippet"]["title"].Text,
                    Author = item["snippet"]["channelTitle"].Text,
                    ChannelId = item["snippet"]["channelId"].Text,
                    Picture = FeedItem.PictureOf(item["id"].Text),
                });
            return new Feed { Items = items, Next = answer["nextPageToken"].Text };
        }

        /// <summary>Плейлисты, которые создал сам пользователь. «Смотреть позже» Google через этот API не отдаёт.</summary>
        public async Task<Feed> GetPlaylistsAsync(string next, CancellationToken cancellation)
        {
            var answer = await AskAsync(HttpMethod.Get, "playlists?part=snippet,contentDetails&mine=true&maxResults=50"
                + "&fields=nextPageToken,items(id,snippet(title,thumbnails/medium/url),contentDetails/itemCount)" + PageOf(next), null, cancellation).ConfigureAwait(false);
            var items = new List<FeedItem>();
            foreach (var item in answer["items"].Items)
                items.Add(new FeedItem
                {
                    Kind = FeedItemKind.Playlist,
                    Id = item["id"].Text,
                    Title = item["snippet"]["title"].Text,
                    Badge = item["contentDetails"]["itemCount"].Text,
                    Picture = item["snippet"]["thumbnails"]["medium"]["url"].Text,
                });
            return new Feed { Items = items, Next = answer["nextPageToken"].Text };
        }

        /// <summary>Видео своего плейлиста, в том числе закрытого от других.</summary>
        public async Task<Feed> GetPlaylistAsync(string playlist, string next, CancellationToken cancellation)
        {
            var answer = await AskAsync(HttpMethod.Get, "playlistItems?part=snippet&maxResults=50"
                + "&fields=nextPageToken,items(snippet(title,resourceId/videoId,videoOwnerChannelTitle,videoOwnerChannelId))&playlistId=" + Uri.EscapeDataString(playlist) + PageOf(next),
                null, cancellation).ConfigureAwait(false);
            var items = new List<FeedItem>();
            foreach (var item in answer["items"].Items)
                if (item["snippet"]["videoOwnerChannelId"].Exists) // у удалённых и закрытых видео автора нет
                    items.Add(new FeedItem
                    {
                        Id = item["snippet"]["resourceId"]["videoId"].Text,
                        Title = item["snippet"]["title"].Text,
                        Author = item["snippet"]["videoOwnerChannelTitle"].Text,
                        ChannelId = item["snippet"]["videoOwnerChannelId"].Text,
                        Picture = FeedItem.PictureOf(item["snippet"]["resourceId"]["videoId"].Text),
                    });
            return new Feed { Items = items, Next = answer["nextPageToken"].Text };
        }

        public Task AddToPlaylistAsync(string playlist, string video, CancellationToken cancellation)
        {
            var body = Json.Map("snippet", Json.Map("playlistId", playlist, "resourceId", Json.Map("kind", "youtube#video", "videoId", video)));
            return AskAsync(HttpMethod.Post, "playlistItems?part=snippet&fields=id", body, cancellation);
        }

        /// <summary>Убирает видео из плейлиста, сколько бы раз оно там ни стояло.</summary>
        public async Task RemoveFromPlaylistAsync(string playlist, string video, CancellationToken cancellation)
        {
            var found = await AskAsync(HttpMethod.Get, "playlistItems?part=id&maxResults=50&fields=items/id&playlistId=" + Uri.EscapeDataString(playlist)
                + "&videoId=" + Uri.EscapeDataString(video), null, cancellation).ConfigureAwait(false);
            foreach (var item in found["items"].Items)
                await AskAsync(HttpMethod.Delete, "playlistItems?id=" + Uri.EscapeDataString(item["id"].Text), null, cancellation).ConfigureAwait(false);
        }

        #endregion

        private static string PageOf(string token)
        {
            return token == null ? "" : "&pageToken=" + Uri.EscapeDataString(token);
        }

        private async Task<Json> AskAsync(HttpMethod method, string address, object body, CancellationToken cancellation)
        {
            for (var isRepeated = false; ; isRepeated = true)
                using (var request = new HttpRequestMessage(method, Api + address))
                {
                    request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + await GetAccessTokenAsync(cancellation).ConfigureAwait(false));
                    if (body != null)
                        request.Content = new StringContent(Json.Write(body), Encoding.UTF8, "application/json");
                    var answer = await SendAsync(request, cancellation).ConfigureAwait(false);
                    if (!answer["error"].Exists)
                        return answer;
                    if (answer["error"]["code"].Number == (int)HttpStatusCode.Unauthorized && !isRepeated)
                    {
                        _accessToken = null; // доступ отозвали раньше срока: новый либо дадут, либо станет ясно, что пора войти заново
                        continue;
                    }
                    var reason = answer["error"]["errors"][0]["reason"].Text;
                    throw new GoogleException(reason, reason == "quotaExceeded" ? "На сегодня лимит запросов к YouTube исчерпан"
                        : reason == "accessNotConfigured" ? "В проекте Google Cloud не включён YouTube Data API v3"
                        : reason == "youtubeSignupRequired" ? "У этого аккаунта Google ещё нет канала YouTube: создайте его на сайте"
                        : answer["error"]["message"].Text ?? "Google отказал");
                }
        }

        private async Task<Json> PostAsync(string address, CancellationToken cancellation, params string[] pairs)
        {
            var fields = new List<KeyValuePair<string, string>>();
            for (var i = 0; i < pairs.Length; i += 2)
                fields.Add(new KeyValuePair<string, string>(pairs[i], pairs[i + 1]));
            using (var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new FormUrlEncodedContent(fields) })
                return await SendAsync(request, cancellation).ConfigureAwait(false);
        }

        // Отказы Google описывает в самом ответе, поэтому он читается при любом коде.
        private async Task<Json> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            using (var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false))
            {
                var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                try
                {
                    return Json.Parse(text.Length == 0 ? "{}" : text);
                }
                catch (FormatException e)
                {
                    throw new HttpRequestException("Google прислал непонятный ответ с кодом " + (int)response.StatusCode, e);
                }
            }
        }

        private static void ThrowIfRefused(Json answer)
        {
            var error = answer["error"].Text;
            if (error != null)
                throw new GoogleException(error, error == "access_denied" ? "Вы не дали приложению доступ"
                    : error == "expired_token" ? "Код устарел: запросите новый"
                    : error == "invalid_client" || error == "unauthorized_client" ? "Ключ Google не подошёл: нужен тип «TVs and Limited Input devices»"
                    : error == "invalid_grant" ? "Доступ отозван: войдите ещё раз"
                    : answer["error_description"].Text ?? error);
        }
    }
}

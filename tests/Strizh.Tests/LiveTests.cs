using Golub.Tls;
using Golub.Tls.Tests;
using Strizh.Media;
using Strizh.YouTube;

namespace Strizh.Tests;

/// <summary>
/// Настоящий YouTube. Запускаются, только если задать STRIZH_LIVE=1; со STRIZH_LIVE=tls соединение идёт через Golub.Tls, как на
/// телефоне. Из облака YouTube иногда просит подтвердить, что вы не бот: это не ошибка приложения.
/// </summary>
public class LiveTests
{
    const string Known = "aqz-KE-bpKQ"; // Big Buck Bunny, свободная лицензия

    static readonly string? Mode = Environment.GetEnvironmentVariable("STRIZH_LIVE");

    readonly HttpClient _http;
    readonly YouTubeClient _client;

    public LiveTests()
    {
        Assert.SkipWhen(string.IsNullOrEmpty(Mode), "Нужна сеть: STRIZH_LIVE=1");
        _http = new HttpClient(Mode == "tls" ? new TlsHttpHandler(new PcPlatform())
            : new HttpClientHandler { UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.GZip });
        _client = new YouTubeClient(_http, new YouTubeSession(), "ru", "RU");
    }

    static CancellationToken Token => TestContext.Current.CancellationToken;

    static void Log(string text) => TestContext.Current.TestOutputHelper?.WriteLine(text);

    static void Log(Feed feed)
    {
        Log($"{feed.Items.Count} видео, продолжение: {feed.Next != null}");
        foreach (var item in feed.Items.Take(5))
            Log($"  {item.Id} {item.Badge} | {item.Title} | {item.Author} | {item.Details}");
    }

    [Fact]
    public async Task Search_finds_videos_and_continues()
    {
        var first = await _client.SearchAsync("windows phone", null, Token);
        Log(first);
        Assert.True(first.Items.Count > 5);
        Assert.All(first.Items, item => Assert.True(item.Title != "" && item.Author != null));
        var second = await _client.SearchAsync("windows phone", first.Next, Token);
        Log(second);
        Assert.True(second.Items.Count > 5);
        Assert.NotEqual(first.Items[0].Id, second.Items[0].Id);
    }

    /// <summary>
    /// Сервера видео, картинок и входа Google. Что они ответят, неважно: проверяется, что с ними можно установить соединение и что
    /// их сертификатам есть чему доверять.
    /// </summary>
    [Theory]
    [InlineData("https://redirector.googlevideo.com/")]
    [InlineData("https://i.ytimg.com/vi/aqz-KE-bpKQ/mqdefault.jpg")]
    [InlineData("https://yt3.ggpht.com/")]
    [InlineData("https://s.youtube.com/")]
    [InlineData("https://oauth2.googleapis.com/")]
    [InlineData("https://www.googleapis.com/")]
    public async Task Other_servers_are_reachable(string address)
    {
        using var response = await _http.GetAsync(address, Token);
        var tls = Mode == "tls" ? TlsHttpHandler.ConnectionOf(response) : null;
        Log($"{(int)response.StatusCode} {response.Content.Headers.ContentType}, {tls?.Version} {tls?.CipherSuite}");
        if (address.EndsWith(".jpg"))
            Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
    }

    /// <summary>Видео раскодирует не этот тест, а ffmpeg: папку для дорожек задаёт STRIZH_DUMP.</summary>
    [Fact]
    public async Task Video_is_loaded_with_seeking()
    {
        var video = await _client.OpenAsync(Known, null, Token);
        Log($"{video.Title}, {video.Length}, клиент {video.Client}: " + string.Join(", ", video.Formats.Select(f => $"{f.Itag} {f.Width}x{f.Height}@{f.FramesPerSecond}")));
        using var streams = new VideoStreams(_http, _client, video, 480);
        await streams.OpenAsync(Token);
        Log($"дорожки {streams.Picture.Format.Itag} и {streams.Sound.Format.Itag}, длина {streams.Length}, сдвиг {streams.Picture.Track.Shift}, {streams.Sound.Track.Shift}");
        var dump = Environment.GetEnvironmentVariable("STRIZH_DUMP");
        foreach (var place in new[] { 0, 300 })
        {
            var start = streams.Seek(TimeSpan.FromSeconds(place), false);
            Assert.InRange(start.TotalSeconds, place - 10, place);
            using var picture = new MemoryStream();
            using var sound = new MemoryStream();
            TimeSpan pictureEnd = default, soundEnd = default;
            MediaPacket packet;
            for (var i = 0; (packet = await streams.Picture.ReadAsync(Token)).Time < start + TimeSpan.FromSeconds(12); i++)
            {
                Assert.True(i > 0 || (packet.IsKey && Math.Abs((packet.Time - start).TotalSeconds) < 0.2), $"{packet.Time} после {start}");
                picture.Write(packet.Data, packet.Offset, packet.Count);
                pictureEnd = packet.Time;
            }
            while ((packet = await streams.Sound.ReadAsync(Token)).Time < start + TimeSpan.FromSeconds(12))
            {
                sound.Write(packet.ToAdts(streams.Sound.Track));
                soundEnd = packet.Time;
            }
            Log($"с {start}: {picture.Length} байтов видео до {pictureEnd}, {sound.Length} байтов звука до {soundEnd}");
            if (dump != null)
            {
                await File.WriteAllBytesAsync(Path.Combine(dump, $"{place}.h264"), picture.ToArray(), Token);
                await File.WriteAllBytesAsync(Path.Combine(dump, $"{place}.aac"), sound.ToArray(), Token);
            }
        }
        Assert.Equal((0, 0), (streams.Picture.Failures, streams.Sound.Failures));
    }

    /// <summary>Десять минут подряд, как в пробе на телефоне: ни один кадр и ни один кусочек звука не теряется и не повторяется.</summary>
    [Fact]
    public async Task Whole_video_is_read_without_gaps()
    {
        var video = await _client.OpenAsync(Known, null, Token);
        using var streams = new VideoStreams(_http, _client, video, 360);
        await streams.OpenAsync(Token);
        streams.Seek(TimeSpan.Zero, true);
        async Task<int> CheckAsync(TrackReader reader)
        {
            var packets = new List<(TimeSpan Time, TimeSpan Duration)>();
            while (await reader.ReadAsync(Token) is { } packet)
                packets.Add((packet.Time, packet.Duration));
            packets.Sort();
            for (var i = 1; i < packets.Count; i++)
                Assert.Equal((packets[i - 1].Time + packets[i - 1].Duration).TotalMilliseconds, packets[i].Time.TotalMilliseconds, 0.01);
            Assert.InRange((reader.Length - packets[^1].Time).TotalSeconds, 0, 0.2);
            return packets.Count;
        }
        var counts = await Task.WhenAll(CheckAsync(streams.Picture), CheckAsync(streams.Sound));
        Log($"{streams.Length}: кадров {counts[0]}, кусочков звука {counts[1]}, сбоев {streams.Picture.Failures + streams.Sound.Failures}, "
            + $"новых ссылок {streams.Picture.Renewals + streams.Sound.Renewals}");
    }

    /// <summary>Другой клиент даёт те же файлы, иначе после отказа видео пришлось бы начинать заново.</summary>
    [Fact]
    public async Task Clients_give_the_same_files()
    {
        var first = await _client.OpenAsync(Known, null, Token);
        var second = await _client.OpenAsync(Known, first.Client, Token);
        Log($"{first.Client} и {second.Client}");
        Assert.SkipWhen(first.Client == second.Client, "Второй клиент сейчас недоступен");
        foreach (var format in first.Formats.Where(f => f.IsVideo || f.IsMain))
        {
            var other = second.Find(format.Itag, format.Version);
            Log($"{format.Itag}: {format.Size} и {other?.Size}, {format.Version} и {other?.Version}");
            Assert.Equal((format.Size, format.Version, format.HeaderSize), (other?.Size, other?.Version, other?.HeaderSize ?? 0));
        }
    }

    /// <summary>
    /// Новый сеанс без ленты; после просмотра лента появляется. Видео здесь действительно загружается, а сообщается ровно о том,
    /// что загружено.
    /// </summary>
    [Fact]
    public async Task Feed_appears_after_watching()
    {
        var before = await _client.GetHomeAsync(null, Token);
        Log(before);
        Assert.Empty(before.Items);
        var found = await _client.SearchAsync("chess lesson endgame", null, Token);
        foreach (var item in found.Items.Take(3))
        {
            var video = await _client.OpenAsync(item.Id, null, Token);
            using var streams = new VideoStreams(_http, _client, video, 144);
            await streams.OpenAsync(Token);
            streams.Seek(TimeSpan.Zero, true);
            var reporter = new WatchReporter(_client, video);
            var next = TimeSpan.Zero;
            while (await streams.Sound.ReadAsync(Token) is { } packet && packet.Time < TimeSpan.FromSeconds(95))
                if (packet.Time >= next)
                {
                    reporter.Show(packet.Time);
                    next += TimeSpan.FromSeconds(1);
                }
            await reporter.FinishAsync();
            Log($"{item.Title}: {video.Client}, сообщений {reporter.Sent}, новых ссылок {streams.Sound.Renewals}");
        }
        await Task.Delay(3000, Token);
        var after = await _client.GetHomeAsync(null, Token);
        Log(after);
        Assert.NotEmpty(after.Items);
        if (after.Next != null)
            Log(await _client.GetHomeAsync(after.Next, Token));
        var restored = new YouTubeClient(_http, YouTubeSession.Load(_client.Session.Save()), "ru", "RU");
        Assert.NotEmpty((await restored.GetHomeAsync(null, Token)).Items); // лента переживает перезапуск
    }

    const string Channel = "UCBJycsmduvYEL83R_U4JriQ"; // Marques Brownlee: много видео, плейлисты и комментарии

    [Fact]
    public async Task Video_page_and_comments_are_read()
    {
        var page = await _client.GetPageAsync("dQw4w9WgXcQ", Token);
        Log($"{page.Title} | {page.Views} | {page.Date} | {page.Likes} | {page.ChannelTitle} | {page.Subscribers} | описание {page.Description.Length} знаков");
        Assert.All(new[] { page.Title, page.Views, page.Date, page.Likes, page.ChannelId, page.ChannelPicture, page.Subscribers, page.Comments }, text => Assert.False(string.IsNullOrEmpty(text)));
        Log(page.Related);
        Assert.True(page.Related.Items.Count > 5);
        Assert.NotEmpty((await _client.GetMoreRelatedAsync(page.Related.Next, Token)).Items);

        var comments = await _client.GetCommentsAsync(page.Comments, Token);
        Log($"{comments.Count}: {comments.Comments.Count}, продолжение: {comments.Next != null}");
        foreach (var comment in comments.Comments.Take(3))
            Log($"  {comment.Author}, {comment.Date}, отметок {comment.Likes}, ответов {comment.ReplyCount}: {comment.Text.ReplaceLineEndings(" ")}");
        Assert.True(comments.Comments.Count > 5);
        Assert.NotEmpty((await _client.GetCommentsAsync(comments.Next, Token)).Comments);
        var replies = await _client.GetCommentsAsync(comments.Comments.First(c => c.Replies != null).Replies, Token);
        Log($"ответов {replies.Comments.Count}, продолжение: {replies.Next != null}");
        Assert.NotEmpty(replies.Comments);
    }

    [Fact]
    public async Task Channel_and_playlist_are_read()
    {
        var channel = await _client.GetChannelAsync(Channel, Token);
        Log($"{channel.Title} | {channel.Details} | {channel.Picture}");
        Log(channel.Items);
        Assert.True(channel.Items.Items.Count > 10);
        Assert.NotEmpty((await _client.GetMoreAsync(channel.Items.Next, Token)).Items);

        var playlists = await _client.GetChannelPlaylistsAsync(Channel, Token);
        Log(playlists.Items);
        var first = playlists.Items.Items.First(item => item.Kind == FeedItemKind.Playlist);
        var playlist = await _client.GetPlaylistAsync(first.Id, Token);
        Log($"{playlist.Title} | {playlist.Details} | {first.Badge}");
        Assert.NotEmpty(playlist.Items.Items);

        var uploads = await _client.GetPlaylistAsync("UU" + Channel[2..], Token); // все видео канала: заведомо длиннее одной части
        Assert.Equal(100, uploads.Items.Items.Count);
        Assert.NotEmpty((await _client.GetMoreAsync(uploads.Items.Next, Token)).Items);
    }

    [Fact]
    public async Task Search_finds_channels_playlists_and_suggestions()
    {
        var items = (await _client.SearchAsync("marques brownlee", null, Token)).Items;
        Assert.Contains(items, item => item.Kind == FeedItemKind.Channel && item.Id == Channel && item.Picture.StartsWith("https://"));
        var suggestions = await _client.SuggestAsync("windows ph", Token);
        Log(string.Join(", ", suggestions));
        Assert.Contains("windows phone", suggestions);
    }

    /// <summary>То же, что будет, когда YouTube переименует поле из нашего списка: ответ придёт целиком, но видео из него достать нужно.</summary>
    [Fact]
    public async Task Whole_answers_are_understood_too()
    {
        var http = new HttpClient(new WithoutMask(new HttpClientHandler { UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.GZip }));
        var client = new YouTubeClient(http, new YouTubeSession(), "ru", "RU");
        var search = await client.SearchAsync("windows phone", null, Token);
        Log(search);
        Assert.True(search.Items.Count > 5 && search.Next != null);
        var page = await client.GetPageAsync("dQw4w9WgXcQ", Token);
        Log(page.Related);
        Assert.True(page.Related.Items.Count > 5 && page.Comments != null && page.Title != "");
        var channel = await client.GetChannelAsync(Channel, Token);
        Log(channel.Items);
        Assert.True(channel.Items.Items.Count > 10 && channel.Items.Next != null);
        Assert.NotEmpty((await client.GetCommentsAsync(page.Comments, Token)).Comments);
    }

    [Fact]
    public async Task Captions_are_loaded()
    {
        var video = await _client.OpenAsync("8jPQjjsBbIc", null, Token); // TED: есть и авторские, и автоматические
        var tracks = await _client.GetCaptionTracksAsync(video, Token);
        Log(string.Join(", ", tracks.Take(5).Select(t => $"{t.Name} [{t.Language}]")) + $", всего {tracks.Count}");
        foreach (var track in new[] { tracks.First(t => t.IsAutomatic), CaptionTrack.Find(tracks, "en", out _) })
        {
            var captions = await _client.GetCaptionsAsync(track, null, Token);
            Log($"{track.Name}: {captions.Count} строк; на 30-й секунде: {captions.TextAt(TimeSpan.FromSeconds(30)).ReplaceLineEndings(" / ")}");
            Assert.True(captions.Count > 100);
            Assert.NotEqual("", captions.TextAt(TimeSpan.FromSeconds(30)));
        }
    }

    sealed class WithoutMask(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            request.Headers.Remove("X-Goog-FieldMask");
            return base.SendAsync(request, cancellation);
        }
    }

    /// <summary>Blender, Google и канал, которого нет: он не должен мешать остальным.</summary>
    [Fact]
    public async Task New_videos_of_channels_are_loaded()
    {
        var channels = new[] { "UCSMOQeBJ2RAnuFungnQOxLg", "UCK8sQmJBp8GCxrOtXWBpyEA", "UC0000000000000000000000" };
        var feed = new NewsFeed(_http, null);
        Assert.True(await feed.RefreshAsync([.. channels.Select(id => new Strizh.Google.Subscription { ChannelId = id, Title = id })], false, DateTime.UtcNow, null, Token));
        var items = feed.GetItems(DateTime.UtcNow);
        Log(new Feed { Items = items });
        Assert.Equal(channels.Take(2).Order(), items.Select(item => item.ChannelId).Distinct().Order());
        Assert.All(items, item => Assert.True(item.Id.Length == 11 && item.Title != "" && item.Author != "" && item.Details.Contains("назад")));
    }
}

using System.Net;
using Strizh.Google;
using Strizh.YouTube;

namespace Strizh.Tests;

/// <summary>То, что приложение помнит само: история, «посмотреть позже» и новые видео подписок.</summary>
public class LibraryTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    static readonly DateTime Now = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

    static FeedItem Video(string id) => FeedItem.Create(id, "Видео " + id, "Автор", "UC1", "10:00");

    static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

    #region История

    [Fact]
    public void Video_continues_from_where_it_was_stopped()
    {
        var library = new Library();
        library.Watch(Video("A"), Minutes(4), Minutes(10), Now.AddHours(-3));
        library.Watch(Video("B"), Minutes(9.9), Minutes(10), Now.AddHours(-2)); // досмотрено
        library.Watch(Video("C"), Minutes(0.1), Minutes(10), Now.AddHours(-1)); // едва начато
        Assert.Equal((Minutes(4), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero), (library.PositionOf("A"), library.PositionOf("B"), library.PositionOf("C"), library.PositionOf("нет")));
        Assert.Equal((0.4, 1, 0), (library.ShareOf("A"), library.ShareOf("B"), library.ShareOf("нет")));

        library.Watch(Video("A"), Minutes(5), Minutes(10), Now);
        var history = library.GetHistory(Now);
        Assert.Equal(["A", "C", "B"], history.Select(video => video.Id)); // последнее — сверху, без повторов
        Assert.Equal(("только что", 0.5), (history[0].Details, history[0].Watched));
        Assert.Equal("2 часа назад", history[2].Details);
    }

    [Fact]
    public void History_is_limited_and_can_be_cleared()
    {
        var library = new Library();
        for (var i = 0; i < 600; i++)
            library.Watch(Video("V" + i), Minutes(4), Minutes(10), Now.AddMinutes(i));
        Assert.Equal(500, library.GetHistory(Now).Count);
        Assert.Equal(TimeSpan.Zero, library.PositionOf("V0"));
        library.Forget("V599");
        library.Forget("нет");
        Assert.Equal("V598", library.GetHistory(Now)[0].Id);
        library.ClearHistory();
        Assert.Empty(library.GetHistory(Now));
        Assert.Equal(0, library.ShareOf("V598"));
    }

    [Fact]
    public void Later_list_has_no_repeats()
    {
        var library = new Library();
        library.SetLater(Video("A"), true);
        library.SetLater(Video("B"), true);
        library.SetLater(Video("A"), true);
        Assert.Equal(["B", "A"], library.GetLater().Select(video => video.Id));
        library.SetLater(Video("B"), false);
        library.SetLater(Video("B"), false);
        Assert.Equal((false, true), (library.IsLater("B"), library.IsLater("A")));
    }

    [Fact]
    public void Library_survives_a_restart()
    {
        var library = new Library();
        Assert.False(library.IsChanged);
        library.Watch(Video("A\"\\ы"), Minutes(4), Minutes(10), Now);
        library.SetLater(Video("B"), true);
        Assert.True(library.IsChanged);
        var restored = Library.Load(library.Save());
        Assert.False(library.IsChanged);
        var video = Assert.Single(restored.GetHistory(Now.AddDays(1)));
        Assert.Equal(("A\"\\ы", "Видео A\"\\ы", "Автор", "UC1", "10:00", "1 день назад"), (video.Id, video.Title, video.Author, video.ChannelId, video.Badge, video.Details));
        Assert.Equal(Minutes(4), restored.PositionOf(video.Id));
        Assert.Equal("https://i.ytimg.com/vi/B/mqdefault.jpg", Assert.Single(restored.GetLater()).Picture);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("испорчено")]
    [InlineData("""{"history":[{"video":{"id":"A"}},{"video":{"id":"B","title":"Б"},"time":"-5"},{"video":{"id":"B","title":"Б"}},7],"later":[{},{"id":"C","title":"В"}]}""")]
    public void Damaged_library_does_not_break_the_app(string? text)
    {
        var library = Library.Load(text);
        library.Watch(Video("A"), Minutes(4), Minutes(10), Now);
        Assert.InRange(library.GetHistory(Now).Count, 1, 2);
        Assert.InRange(library.GetLater().Count, 0, 1);
    }

    #endregion

    #region Новые видео подписок

    static string Rss(string channel, params (string Id, int DaysAgo)[] videos) => """<?xml version="1.0" encoding="UTF-8"?><feed xmlns:yt="http://y" xmlns:media="http://m" xmlns="http://a"><title>Videos</title><author><name>Не то</name></author><published>2021-10-13T07:10:08+00:00</published>"""
        + string.Join("\n", videos.Select(video => $"""
            <entry><id>yt:video:{video.Id}</id><yt:videoId>{video.Id}</yt:videoId><yt:channelId>{channel}</yt:channelId><title>Видео {video.Id} &amp; Ко</title><link rel="alternate"/>
             <author><name>Автор {channel}</name><uri>u</uri></author><published>{Now.AddDays(-video.DaysAgo):yyyy-MM-ddTHH:mm:ss}+00:00</published>
             <media:group><media:title>Не то</media:title><media:description>Длинное</media:description><media:community><media:statistics views="3847738"/></media:community></media:group></entry>
            """)) + "</feed>";

    static Subscription[] Channels(params string[] ids) => [.. ids.Select(id => new Subscription { ChannelId = id, Title = id })];

    static string ChannelOf(HttpRequestMessage request) => "UC" + request.RequestUri!.Query.Split("UULF")[1];

    static FakeServer Server(Func<string, HttpResponseMessage>? special = null) => new((request, _) =>
        special?.Invoke(ChannelOf(request)) ?? FakeServer.Text(Rss(ChannelOf(request), (ChannelOf(request) + "-old", 9), (ChannelOf(request) + "-new", ChannelOf(request) == "UC1" ? 1 : 2))));

    [Fact]
    public async Task New_videos_of_all_channels_are_mixed()
    {
        var server = Server(channel => channel == "UC3" ? new(HttpStatusCode.NotFound) : null!); // обычных видео у канала нет
        var feed = new NewsFeed(new HttpClient(server), null);
        var steps = new List<(int, int)>();
        Assert.True(await feed.RefreshAsync(Channels("UC1", "UC2", "UC3", "UC1"), false, Now, (ready, all) => { lock (steps) steps.Add((ready, all)); }, Token));
        var items = feed.GetItems(Now);
        Assert.Equal(["UC1-new", "UC2-new"], items.Take(2).Select(video => video.Id));
        Assert.Equal(4, items.Count);
        Assert.Equal(("Видео UC1-new & Ко", "Автор UC1", "UC1", "3,8 млн просмотров · 1 день назад"), (items[0].Title, items[0].Author, items[0].ChannelId, items[0].Details));
        Assert.Equal([(1, 3), (2, 3), (3, 3)], steps.Order());
    }

    /// <summary>Каналы спрашиваются не чаще, чем нужно: за полчаса ничего, а те, что молчат месяцами, — раз в сутки.</summary>
    [Fact]
    public async Task Channels_are_not_asked_too_often()
    {
        var server = new FakeServer((request, _) => FakeServer.Text(Rss("c", ("v" + ChannelOf(request), ChannelOf(request) == "UC1" ? 1 : 200))));
        var feed = new NewsFeed(new HttpClient(server), null);
        async Task<int> Ask(double minutes, bool isAsked = false)
        {
            server.Requests.Clear();
            await feed.RefreshAsync(Channels("UC1", "UC2"), isAsked, Now.AddMinutes(minutes), null, Token);
            return server.Requests.Count;
        }
        var counts = new List<int> { await Ask(0), await Ask(10), await Ask(30), await Ask(30.5), await Ask(32, true), await Ask(60 * 25) };
        Assert.Equal([2, 0, 1, 0, 2, 2], counts);
        Assert.True(feed.IsChanged);
        feed = new NewsFeed(new HttpClient(server), feed.Save()); // и после перезапуска тоже
        Assert.False(feed.IsChanged);
        Assert.Equal(0, await Ask(60 * 25 + 5));
        Assert.Equal(["vUC1", "vUC2"], feed.GetItems(Now).Select(video => video.Id));
    }

    [Fact]
    public async Task Unsubscribed_channels_disappear()
    {
        var feed = new NewsFeed(new HttpClient(Server()), null);
        await feed.RefreshAsync(Channels("UC1", "UC2"), false, Now, null, Token);
        Assert.True(await feed.RefreshAsync(Channels("UC2"), false, Now, null, Token));
        Assert.All(feed.GetItems(Now), video => Assert.Equal("UC2", video.ChannelId));
        feed.Clear();
        Assert.Empty(feed.GetItems(Now));
    }

    [Fact]
    public async Task One_broken_channel_does_not_hide_the_others()
    {
        var feed = new NewsFeed(new HttpClient(Server(channel => channel == "UC1" ? FakeServer.Text("<html>") : null!)), null);
        Assert.True(await feed.RefreshAsync(Channels("UC1", "UC2"), false, Now, null, Token));
        Assert.Equal(2, feed.GetItems(Now).Count);
    }

    [Fact]
    public async Task Lost_network_keeps_the_old_list()
    {
        var isOnline = true;
        var feed = new NewsFeed(new HttpClient(Server(_ => isOnline ? null! : throw new HttpRequestException("нет сети"))), null);
        await feed.RefreshAsync(Channels("UC1"), false, Now, null, Token);
        isOnline = false;
        await Assert.ThrowsAsync<HttpRequestException>(() => feed.RefreshAsync(Channels("UC1"), true, Now.AddHours(1), null, Token));
        Assert.Equal(2, feed.GetItems(Now).Count);
    }

    /// <summary>Если адрес заблокирован, остальные каналы не спрашиваются: это только продлило бы блокировку.</summary>
    [Fact]
    public async Task Blocked_address_stops_the_refresh()
    {
        var server = Server(_ => new(HttpStatusCode.TooManyRequests));
        var feed = new NewsFeed(new HttpClient(server), null);
        await Assert.ThrowsAsync<YouTubeException>(() => feed.RefreshAsync(Channels([.. Enumerable.Range(0, 50).Select(i => "UC" + i)]), false, Now, null, Token));
        Assert.InRange(server.Requests.Count, 1, 8);
    }

    #endregion
}

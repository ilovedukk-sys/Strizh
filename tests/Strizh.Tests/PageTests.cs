using Strizh.YouTube;

namespace Strizh.Tests;

/// <summary>Страницы видео, каналов и плейлистов, комментарии и настройки клиентов. Вид ответов снят с настоящих в декабре 2026 года.</summary>
public class PageTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    static YouTubeClient Create(Func<string, string> answer) => new(new HttpClient(new FakeServer((_, body) => FakeServer.Text(answer(body)))), new YouTubeSession(), "ru", "RU");

    static string Card(string id) => """{"lockupViewModel":{"contentId":"#","contentType":"LOCKUP_CONTENT_TYPE_VIDEO","metadata":{"lockupMetadataViewModel":{"title":{"content":"Видео #"}}}}}""".Replace("#", id);

    const string VideoAnswer = """
        {"contents":{"twoColumnWatchNextResults":{"results":{"results":{"contents":[{},
        {"videoPrimaryInfoRenderer":{"title":{"runs":[{"text":"Название"}]},"viewCount":{"videoViewCountRenderer":{"viewCount":{"simpleText":"5 просмотров"}}},"dateText":{"simpleText":"24 окт. 2009 г."},
        "videoActions":{"menuRenderer":{"topLevelButtons":[{"segmentedLikeDislikeButtonViewModel":{"likeCountEntity":{"likeCountIfIndifferent":{"content":"19 млн"}}}},{}]}}}},
        {"videoSecondaryInfoRenderer":{"owner":{"videoOwnerRenderer":{"title":{"runs":[{"text":"Канал","navigationEndpoint":{"browseEndpoint":{"browseId":"UC1"}}}]},
        "subscriberCountText":{"simpleText":"4 млн подписчиков"},"thumbnail":{"thumbnails":[{"url":"https://s"},{"url":"https://l"}]}}},"attributedDescription":{"content":"Описание"}}},
        {"itemSectionRenderer":{"sectionIdentifier":"comments-entry-point","contents":[{"continuationItemRenderer":{"continuationEndpoint":{"continuationCommand":{"token":"НЕ ТО"}}}}]}},
        {"itemSectionRenderer":{"sectionIdentifier":"comment-item-section","contents":[{"continuationItemRenderer":{"continuationEndpoint":{"continuationCommand":{"token":"COMMENTS"}}}}]}}]}},
        "secondaryResults":{"secondaryResults":{"results":[CARD,{"continuationItemRenderer":{"continuationEndpoint":{"continuationCommand":{"token":"MORE"}}}}]}}}}}
        """;

    [Fact]
    public async Task Video_page_is_read()
    {
        var page = await Create(_ => VideoAnswer.Replace("CARD", Card("V2"))).GetPageAsync("V1", Token);
        Assert.Equal(("Название", "5 просмотров", "24 окт. 2009 г.", "19 млн", "Описание"), (page.Title, page.Views, page.Date, page.Likes, page.Description));
        Assert.Equal(("UC1", "Канал", "https://l", "4 млн подписчиков"), (page.ChannelId, page.ChannelTitle, page.ChannelPicture, page.Subscribers));
        Assert.Equal(("V2", "MORE", "COMMENTS"), (Assert.Single(page.Related.Items).Id, page.Related.Next, page.Comments));
    }

    /// <summary>С 28 декабря 2026 года числа отдельно нет, оно осталось только на кнопке.</summary>
    [Theory]
    [InlineData("19 млн", "19 млн")]
    [InlineData("Нравится", null)] // автор скрыл число
    public async Task Likes_are_taken_from_the_button(string title, string? expected)
    {
        var button = """{"likeCountEntity":{"key":"unset"},"likeButtonViewModel":{"likeButtonViewModel":{"toggleButtonViewModel":{"toggleButtonViewModel":{"defaultButtonViewModel":{"buttonViewModel":{"title":"#"}}}}}}}""".Replace("#", title);
        var answer = VideoAnswer.Replace("CARD", Card("V2")).Replace("""{"likeCountEntity":{"likeCountIfIndifferent":{"content":"19 млн"}}}""", button);
        Assert.Contains("unset", answer);
        Assert.Equal(expected, (await Create(_ => answer).GetPageAsync("V1", Token)).Likes);
    }

    [Fact]
    public async Task Empty_video_page_is_not_an_error()
    {
        var page = await Create(_ => "{}").GetPageAsync("V1", Token);
        Assert.Equal(("", "", null, null), (page.Title, page.Description, page.Comments, page.Likes));
        Assert.Empty(page.Related.Items);
    }

    [Fact]
    public async Task Playlist_is_read_with_its_own_continuation()
    {
        var bodies = new List<string>();
        var client = Create(body =>
        {
            bodies.Add(body);
            return Json.Parse(body)["continuation"].Text == "MORE"
                ? """{"onResponseReceivedActions":[{"appendContinuationItemsAction":{"continuationItems":[""" + Card("V2") + "]}}]}"
                : """
                {"header":{"pageHeaderRenderer":{"pageTitle":"Плейлист","content":{"pageHeaderViewModel":{"metadata":{"contentMetadataViewModel":{"metadataRows":[{"metadataParts":[{}]},
                {"metadataParts":[{"text":{"content":"Плейлист"}},{"text":{"content":"160 видео"}}]}]}},"description":{"descriptionPreviewViewModel":{"description":{"content":"О нём"}}}}}}},
                "contents":{"twoColumnBrowseResultsRenderer":{"tabs":[{"tabRenderer":{"content":{"sectionListRenderer":{"contents":[{"itemSectionRenderer":{"contents":[CARD,
                {"continuationItemViewModel":{"continuationCommand":{"innertubeCommand":{"continuationCommand":{"token":"MORE"}}}}}]}}]}}}}]}}}
                """.Replace("CARD", Card("V1"));
        });
        var page = await client.GetPlaylistAsync("PL1", Token);
        Assert.Equal(("Плейлист", "Плейлист · 160 видео", "О нём", "V1"), (page.Title, page.Details, page.Description, Assert.Single(page.Items.Items).Id));
        Assert.Equal("VLPL1", Json.Parse(bodies[0])["browseId"].Text);
        var more = await client.GetMoreAsync(page.Items.Next, Token);
        Assert.Equal(("V2", null), (Assert.Single(more.Items).Id, more.Next));
    }

    [Fact]
    public async Task Missing_channel_is_explained()
    {
        var client = Create(_ => """{"alerts":[{"alertRenderer":{"text":{"simpleText":"Этот канал не существует."}}}]}""");
        Assert.Equal("Этот канал не существует.", (await Assert.ThrowsAsync<YouTubeException>(() => client.GetChannelAsync("UC0", Token))).Message);
    }

    static string Payload(string key, string extra = "") => """
        {"payload":{"commentEntityPayload":{"key":"KEY","properties":{"content":{"content":"Текст KEY"},"publishedTime":"вчера"},"author":{"displayName":"@KEY"EXTRA},
        "toolbar":{"likeCountNotliked":" ","replyCount":"2"}}}}
        """.Replace("KEY", key).Replace("EXTRA", extra);

    /// <summary>Порядок задаёт список, а не то, как лежат сами комментарии.</summary>
    [Fact]
    public async Task Comments_keep_their_order_and_replies()
    {
        var page = await Create(_ => """
            {"onResponseReceivedEndpoints":[{"reloadContinuationItemsCommand":{"continuationItems":[{"commentsHeaderRenderer":{"countText":{"runs":[{"text":"3"},{"text":" комментария"}]}}}]}},
            {"reloadContinuationItemsCommand":{"continuationItems":[
            {"commentThreadRenderer":{"commentViewModel":{"commentViewModel":{"commentKey":"B"}},"replies":{"commentRepliesRenderer":{"contents":[{"continuationItemRenderer":{"continuationEndpoint":{"continuationCommand":{"token":"REPLIES"}}}}]}}}},
            {"commentThreadRenderer":{"commentViewModel":{"commentViewModel":{"commentKey":"A"}}}},{"commentThreadRenderer":{"commentViewModel":{"commentViewModel":{"commentKey":"нет такого"}}}},
            {"continuationItemRenderer":{"continuationEndpoint":{"continuationCommand":{"token":"NEXT"}}}}]}}],
            "frameworkUpdates":{"entityBatchUpdate":{"mutations":[{"payload":{}},
            """ + Payload("A", ",\"isCreator\":true") + "," + Payload("B") + "]}}}").GetCommentsAsync("COMMENTS", Token);
        Assert.Equal(("3 комментария", "NEXT"), (page.Count, page.Next));
        Assert.Equal([("@B", "Текст B", false, "2", "REPLIES"), ("@A", "Текст A", true, null, null)],
            page.Comments.Select(c => (c.Author, c.Text, c.IsCreator, (string?)c.ReplyCount, (string?)c.Replies)));
        Assert.All(page.Comments, comment => Assert.Null(comment.Likes));
    }

    /// <summary>Ответы лежат не ветками, а просто комментариями, и продолжение у них — кнопка.</summary>
    [Fact]
    public async Task Replies_are_read()
    {
        var page = await Create(_ => """
            {"onResponseReceivedEndpoints":[{"appendContinuationItemsAction":{"continuationItems":[{"commentViewModel":{"commentKey":"A"}},
            {"continuationItemRenderer":{"button":{"buttonRenderer":{"command":{"continuationCommand":{"token":"NEXT"}}}}}}]}}],"frameworkUpdates":{"entityBatchUpdate":{"mutations":[
            """ + Payload("A") + "]}}}").GetCommentsAsync("REPLIES", Token);
        Assert.Equal(("@A", "NEXT"), (Assert.Single(page.Comments).Author, page.Next));
    }

    #region Стартовая лента

    [Fact]
    public async Task Starter_feed_mixes_related_videos()
    {
        var client = Create(body =>
        {
            var id = Json.Parse(body)["videoId"].Text;
            return VideoAnswer.Replace("CARD", string.Join(",", Card(id + "-1"), Card("ОБЩЕЕ"), Card("L2"), Card(id + "-2")));
        });
        FeedItem[] liked = [.. Enumerable.Range(1, 8).Select(i => new FeedItem { Id = "L" + i })];
        var ids = (await HomeFeed.FromLikedAsync(client, liked, new Random(1), Token)).Items.Select(item => item.Id).ToList();
        Assert.Equal(11, ids.Count); // по два своих у пяти видео и одно общее; понравившееся второй раз не советуем
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids.Take(5), id => Assert.EndsWith("-1", id));
    }

    [Fact]
    public async Task Starter_feed_without_likes_is_empty() =>
        Assert.Empty((await HomeFeed.FromLikedAsync(Create(_ => throw new InvalidOperationException()), [], new Random(1), Token)).Items);

    #endregion

    #region Настройки клиентов

    [Fact]
    public void Built_in_settings_are_valid() => Assert.Equal(["VISIONOS", "IOS_PRODUCER"], YouTubeSettings.BuiltIn.Clients.Select(client => client.Name));

    [Fact]
    public async Task New_settings_change_requests()
    {
        var text = YouTubeSettings.BuiltIn.Text.Replace("VISIONOS", "NEW_CLIENT").Replace("2.20261222.00.00", "2.2027");
        Json? context = null;
        var client = Create(body =>
        {
            context = Json.Parse(body)["context"]["client"];
            return """{"responseContext":{"visitorData":"V"}}""";
        });
        client.Settings = (await YouTubeSettings.DownloadAsync(new HttpClient(new FakeServer((_, _) => FakeServer.Text(text))), Token))!;
        await client.GetHomeAsync(null, Token);
        Assert.Equal("2.2027", context!["clientVersion"].Text);
        await Assert.ThrowsAsync<YouTubeException>(() => client.OpenAsync("V1", "IOS_PRODUCER", Token));
        Assert.Equal((text, 1), (client.Settings.Text, client.Settings.Revision));
    }

    [Theory]
    [InlineData("\"format\": 1", "\"format\": 2")] // для более нового приложения
    [InlineData("\"name\": \"VISIONOS\"", "\"name\": \"A\\r\\nCookie: x\"")]
    [InlineData("\"version\": \"1.02\"", "\"version\": \"\"")]
    [InlineData("\"clients\"", "\"other\"")]
    [InlineData("{", "")]
    public async Task Wrong_settings_are_refused(string from, string to)
    {
        var text = YouTubeSettings.BuiltIn.Text.Replace(from, to);
        Assert.Throws<FormatException>(() => YouTubeSettings.Parse(text));
        Assert.Null(await YouTubeSettings.DownloadAsync(new HttpClient(new FakeServer((_, _) => FakeServer.Text(text))), Token)); // остаются прежние
    }

    [Fact]
    public async Task Missing_settings_are_not_an_error()
    {
        Assert.Null(await YouTubeSettings.DownloadAsync(new HttpClient(new FakeServer((_, _) => FakeServer.Text("", System.Net.HttpStatusCode.NotFound))), Token));
        Assert.Null(await YouTubeSettings.DownloadAsync(new HttpClient(new FakeServer((_, _) => throw new HttpRequestException("нет сети"))), Token));
    }

    #endregion
}

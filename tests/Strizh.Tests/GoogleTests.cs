using System.Net;
using Strizh.Google;
using Strizh.YouTube;

namespace Strizh.Tests;

/// <summary>Вход по коду. Ответы — из документации Google.</summary>
public class GoogleTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    readonly List<TimeSpan> _delays = [];

    GoogleAccount Create(FakeServer server, string? refresh = null) => new(new HttpClient(server), new ClientKey("ID", "SECRET"), refresh, (time, _) =>
    {
        _delays.Add(time);
        return Task.CompletedTask;
    });

    static HttpResponseMessage Code() => FakeServer.Text("""{"device_code":"DEVICE","user_code":"GQVQ-JKEC","verification_url":"https://www.google.com/device","expires_in":1800,"interval":5}""");

    static HttpResponseMessage Error(string error, HttpStatusCode status = HttpStatusCode.BadRequest) => FakeServer.Text($$"""{"error":"{{error}}"}""", status);

    static HttpResponseMessage Access(string token = "ACCESS") => FakeServer.Text($$"""{"access_token":"{{token}}","expires_in":3599,"token_type":"Bearer"}""");

    [Fact]
    public async Task Sign_in_waits_for_the_code()
    {
        var answers = new Queue<HttpResponseMessage>([Code(), Error("authorization_pending", (HttpStatusCode)428), Error("slow_down", HttpStatusCode.Forbidden),
            Error("authorization_pending", (HttpStatusCode)428), FakeServer.Text("""{"access_token":"ACCESS","expires_in":3599,"refresh_token":"REFRESH"}""")]);
        var server = new FakeServer((_, _) => answers.Dequeue());
        var account = Create(server);
        var code = await account.StartAsync(Token);
        Assert.Equal(("GQVQ-JKEC", "https://www.google.com/device", TimeSpan.FromMinutes(30)), (code.UserCode, code.Address, code.Lifetime));
        Assert.False(account.IsSignedIn);
        await account.FinishAsync(code, Token);
        Assert.Equal("REFRESH", account.RefreshToken);
        Assert.Equal(new[] { 5.0, 5, 10, 10 }, _delays.Select(d => d.TotalSeconds)); // просьбу спрашивать реже надо выполнять
        Assert.Contains("scope=https%3A%2F%2Fwww.googleapis.com%2Fauth%2Fyoutube", server.Requests[0].Body);
        Assert.Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code", server.Requests[1].Body);
    }

    [Theory]
    [InlineData("access_denied")]
    [InlineData("expired_token")]
    public async Task Refusal_ends_the_sign_in(string reason)
    {
        var answers = new Queue<HttpResponseMessage>([Code(), Error(reason)]);
        var account = Create(new FakeServer((_, _) => answers.Dequeue()));
        var code = await account.StartAsync(Token);
        Assert.Equal(reason, (await Assert.ThrowsAsync<GoogleException>(() => account.FinishAsync(code, Token))).Error);
        Assert.False(account.IsSignedIn);
    }

    [Fact]
    public async Task Lost_network_does_not_end_the_sign_in()
    {
        var step = 0;
        var account = Create(new FakeServer((_, _) => step++ switch
        {
            0 => Code(),
            1 => throw new HttpRequestException("нет сети"),
            2 => FakeServer.Text("<html>", HttpStatusCode.BadGateway),
            _ => FakeServer.Text("""{"access_token":"ACCESS","expires_in":3599,"refresh_token":"REFRESH"}"""),
        }));
        await account.FinishAsync(await account.StartAsync(Token), Token);
        Assert.True(account.IsSignedIn);
    }

    [Fact]
    public async Task Wrong_key_is_explained() =>
        Assert.Contains("TVs and Limited", (await Assert.ThrowsAsync<GoogleException>(() => Create(new FakeServer((_, _) => Error("invalid_client", HttpStatusCode.Unauthorized))).StartAsync(Token))).Message);

    #region Свой ключ

    // Нарочно не похож на настоящий: иначе GitHub примет его за утечку.
    const string Id = "123-test.apps.googleusercontent.com";
    const string Secret = "GOCSPX-not_a-secret";

    [Theory]
    [InlineData(Id + "\n" + Secret)]
    [InlineData(Secret + "\r" + Id)] // так разделяет строки поле ввода телефона
    [InlineData("  Client ID: " + Id + ", Client secret: " + Secret + ".  ")]
    [InlineData("{\"installed\":{\"client_id\":\"" + Id + "\",\"project_id\":\"my-project-123456-abcdefg\",\"token_uri\":\"https://oauth2.googleapis.com/token\",\"client_secret\":\"" + Secret + "\"}}")]
    public void Key_is_found_in_any_text(string text)
    {
        var key = ClientKey.Parse(text);
        Assert.Equal((Id, Secret), (key.Id, key.Secret));
        var saved = ClientKey.Load(key.Save());
        Assert.Equal((Id, Secret), (saved.Id, saved.Secret));
    }

    [Fact]
    public void Old_secret_is_found_by_its_name() =>
        Assert.Equal("abcDEF123456abcDEF123456", ClientKey.Parse("{\"client_id\": \"123456789012.apps.googleusercontent.com\", \"client_secret\": \"abcDEF123456abcDEF123456\"}").Secret);

    [Theory]
    [InlineData(null, "no_id")]
    [InlineData("привет", "no_id")]
    [InlineData(Secret, "no_id")]
    [InlineData(Id, "no_secret")]
    public void Missing_part_of_the_key_is_named(string? text, string error) =>
        Assert.Equal(error, Assert.Throws<GoogleException>(() => ClientKey.Parse(text)).Error);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("что-то")]
    [InlineData("\n")]
    public void Damaged_key_is_ignored(string? saved) => Assert.Null(ClientKey.Load(saved));

    [Theory]
    [InlineData("authorization_pending")]
    [InlineData("slow_down")]
    public async Task Good_key_passes_the_check(string answer)
    {
        var answers = new Queue<HttpResponseMessage>([Code(), Error(answer, (HttpStatusCode)428)]);
        var server = new FakeServer((_, _) => answers.Dequeue());
        var account = Create(server);
        await account.CheckKeyAsync(Token);
        Assert.Contains("client_secret=SECRET", server.Requests[1].Body);
        Assert.False(account.IsSignedIn);
        Assert.Empty(_delays); // человек ждёт у экрана
    }

    [Fact]
    public async Task Wrong_id_and_wrong_secret_are_told_apart()
    {
        var id = await Assert.ThrowsAsync<GoogleException>(() => Create(new FakeServer((_, _) => Error("invalid_client", HttpStatusCode.Unauthorized))).CheckKeyAsync(Token));
        var answers = new Queue<HttpResponseMessage>([Code(), Error("invalid_client", HttpStatusCode.Unauthorized)]);
        var secret = await Assert.ThrowsAsync<GoogleException>(() => Create(new FakeServer((_, _) => answers.Dequeue())).CheckKeyAsync(Token));
        Assert.Contains("TVs and Limited", id.Message);
        Assert.Contains("секрет", secret.Message);
    }

    #endregion

    [Fact]
    public async Task Subscriptions_are_read_page_by_page()
    {
        var server = new FakeServer((request, _) => request.Method == HttpMethod.Post ? Access()
            : request.RequestUri!.Query.Contains("pageToken=P2") ? FakeServer.Text("""{"items":[{"snippet":{"title":"Б","resourceId":{"channelId":"UC2"}}}]}""")
            : FakeServer.Text("""{"nextPageToken":"P2","items":[{"snippet":{"title":"А","resourceId":{"channelId":"UC1"},"thumbnails":{"default":{"url":"https://yt3.ggpht.com/1"}}}}]}"""));
        var account = Create(server, "REFRESH");
        var list = await account.GetSubscriptionsAsync(Token);
        Assert.Equal(new[] { ("UC1", "А", "https://yt3.ggpht.com/1"), ("UC2", "Б", null) }, list.Select(s => (s.ChannelId, s.Title, (string?)s.Picture)));
        await account.GetSubscriptionsAsync(Token);
        Assert.Single(server.Requests, r => r.Request.Method == HttpMethod.Post); // доступ берётся один раз на час
        Assert.Equal("Bearer ACCESS", server.Requests[1].Request.Headers.GetValues("Authorization").Single());
    }

    [Fact]
    public async Task Revoked_access_signs_out()
    {
        var account = Create(new FakeServer((_, _) => Error("invalid_grant")), "REFRESH");
        await Assert.ThrowsAsync<GoogleException>(() => account.GetSubscriptionsAsync(Token));
        Assert.False(account.IsSignedIn);
    }

    [Fact]
    public async Task Exhausted_quota_is_explained_and_keeps_the_sign_in()
    {
        var account = Create(new FakeServer((request, _) => request.Method == HttpMethod.Post ? Access()
            : FakeServer.Text("""{"error":{"code":403,"message":"The request cannot be completed","errors":[{"reason":"quotaExceeded"}]}}""", HttpStatusCode.Forbidden)), "REFRESH");
        Assert.Contains("лимит", (await Assert.ThrowsAsync<GoogleException>(() => account.GetSubscriptionsAsync(Token))).Message);
        Assert.True(account.IsSignedIn);
    }

    [Fact]
    public async Task Sign_out_works_without_network()
    {
        var account = Create(new FakeServer((_, _) => throw new HttpRequestException("нет сети")), "REFRESH");
        await account.SignOutAsync(Token);
        Assert.False(account.IsSignedIn);
    }

    /// <summary>Действия в аккаунте: какой запрос уходит и что из ответа берётся. Вид запросов — из документации YouTube Data API.</summary>
    [Fact]
    public async Task Account_actions_send_documented_requests()
    {
        var server = new FakeServer((request, _) => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("POST", "/token") => Access(),
            ("GET", "/youtube/v3/videos/getRating") => FakeServer.Text("""{"items":[{"videoId":"V","rating":"like"}]}"""),
            ("GET", "/youtube/v3/subscriptions") => FakeServer.Text("""{"items":[{"id":"SUB"}]}"""),
            ("POST", "/youtube/v3/subscriptions") => FakeServer.Text("""{"id":"NEW"}"""),
            ("GET", "/youtube/v3/playlistItems") => FakeServer.Text("""{"items":[{"id":"I1"},{"id":"I2"}]}"""),
            _ => new(HttpStatusCode.NoContent) { Content = new StringContent("") },
        });
        var account = Create(server, "REFRESH");
        Assert.Equal(Rating.Like, await account.GetRatingAsync("V", Token));
        await account.RateAsync("V", Rating.Dislike, Token);
        await account.RateAsync("V", Rating.None, Token);
        Assert.Equal("SUB", await account.FindSubscriptionAsync("UC1", Token));
        Assert.Equal("NEW", await account.SubscribeAsync("UC1", Token));
        await account.UnsubscribeAsync("SUB", Token);
        await account.AddToPlaylistAsync("PL", "V", Token);
        await account.RemoveFromPlaylistAsync("PL", "V", Token);
        Assert.Equal([
            "GET videos/getRating?id=V ", "POST videos/rate?id=V&rating=dislike ", "POST videos/rate?id=V&rating=none ",
            "GET subscriptions?part=id&mine=true&fields=items/id&forChannelId=UC1 ",
            """POST subscriptions?part=snippet&fields=id {"snippet":{"resourceId":{"kind":"youtube#channel","channelId":"UC1"}}}""", "DELETE subscriptions?id=SUB ",
            """POST playlistItems?part=snippet&fields=id {"snippet":{"playlistId":"PL","resourceId":{"kind":"youtube#video","videoId":"V"}}}""",
            "GET playlistItems?part=id&maxResults=50&fields=items/id&playlistId=PL&videoId=V ", "DELETE playlistItems?id=I1 ", "DELETE playlistItems?id=I2 "],
            server.Requests.Skip(1).Select(r => r.Request.Method + " " + r.Request.RequestUri!.PathAndQuery.Replace("/youtube/v3/", "") + " " + r.Body));
    }

    [Fact]
    public async Task Liked_videos_and_playlists_are_read()
    {
        var account = Create(new FakeServer((request, _) => request.RequestUri!.AbsolutePath switch
        {
            "/token" => Access(),
            "/youtube/v3/videos" => FakeServer.Text("""{"nextPageToken":"P2","items":[{"id":"V1","snippet":{"title":"Видео","channelId":"UC1","channelTitle":"Автор"}}]}"""),
            "/youtube/v3/playlists" => FakeServer.Text("""{"items":[{"id":"PL1","snippet":{"title":"Мой","thumbnails":{"medium":{"url":"https://i.ytimg.com/1.jpg"}}},"contentDetails":{"itemCount":7}}]}"""),
            _ => FakeServer.Text("""{"items":[{"snippet":{"title":"Private video","resourceId":{"videoId":"V2"}}},{"snippet":{"title":"Есть","resourceId":{"videoId":"V3"},"videoOwnerChannelId":"UC3","videoOwnerChannelTitle":"Кто-то"}}]}"""),
        }), "REFRESH");
        var liked = await account.GetLikedAsync(null, Token);
        Assert.Equal(("V1", "Видео", "Автор", "UC1", "https://i.ytimg.com/vi/V1/mqdefault.jpg", "P2"),
            (liked.Items[0].Id, liked.Items[0].Title, liked.Items[0].Author, liked.Items[0].ChannelId, liked.Items[0].Picture, liked.Next));
        var playlist = Assert.Single((await account.GetPlaylistsAsync(null, Token)).Items);
        Assert.Equal((FeedItemKind.Playlist, "PL1", "Мой", "7"), (playlist.Kind, playlist.Id, playlist.Title, playlist.Badge));
        Assert.Equal("V3", Assert.Single((await account.GetPlaylistAsync("PL1", null, Token)).Items).Id); // удалённое видео не показывается
    }

    /// <summary>Google иногда отзывает часовой доступ раньше срока. Один раз его стоит обновить, но не до бесконечности.</summary>
    [Fact]
    public async Task Early_expiration_is_survived_once()
    {
        var tokens = 0;
        var good = 2;
        var server = new FakeServer((request, _) => request.Method == HttpMethod.Post ? Access("A" + ++tokens)
            : request.Headers.GetValues("Authorization").Single() == "Bearer A" + good ? FakeServer.Text("""{"items":[]}""")
            : FakeServer.Text("""{"error":{"code":401,"message":"Invalid Credentials","errors":[{"reason":"authError"}]}}""", HttpStatusCode.Unauthorized));
        var account = Create(server, "REFRESH");
        await account.GetLikedAsync(null, Token);
        good = 0;
        await Assert.ThrowsAsync<GoogleException>(() => account.GetLikedAsync(null, Token));
        Assert.Equal(3, tokens);
    }
}

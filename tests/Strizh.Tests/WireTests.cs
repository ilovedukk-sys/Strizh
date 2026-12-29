using System.Net.Security;
using System.Text;
using Golub.Tls;
using Golub.Tls.Tests;
using Strizh.Google;

namespace Strizh.Tests;

/// <summary>
/// Действия в аккаунте через настоящую Golub.Tls, байт в байт, как на телефоне. Отметка «нравится» — единственный запрос без
/// содержимого и с пустым ответом, поэтому поддельного HttpClient для неё мало. Без ядра на C тесты пропускаются.
/// </summary>
public class WireTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rating_goes_through_a_real_connection()
    {
        Core.Require();
        var requests = new List<string>();
        var platform = new PcPlatform();
        var certificates = new TestCertificates();
        await using var server = new TestServer(certificates.Issue("*.googleapis.com"), (stream, stop) => ServeAsync(stream, requests, stop));
        platform.Redirect = server.Address;
        using var http = new HttpClient(new TlsHttpHandler(platform, new() { Roots = certificates.RootPem, IdleTimeout = TimeSpan.FromSeconds(10) }));
        var account = new GoogleAccount(http, new ClientKey("ID", "SECRET"), "REFRESH");

        Assert.Equal(Rating.None, await account.GetRatingAsync("V", Token));
        for (var i = 0; i < 20; i++) // нажимают и по многу раз, и сразу на обе кнопки
        {
            await account.RateAsync("V", Rating.Like, Token);
            await Task.WhenAll(account.RateAsync("V", Rating.Dislike, Token), account.RateAsync("V", Rating.None, Token));
        }

        Assert.StartsWith("POST /token ", requests[0]);
        Assert.StartsWith("GET /youtube/v3/videos/getRating?id=V ", requests[1]);
        Assert.StartsWith("POST /youtube/v3/videos/rate?id=V&rating=like HTTP/1.1\r\n", requests[2]);
        Assert.Contains("\r\nContent-Length: 0\r\n", requests[2]); // без длины сервер Google такой запрос отвергнет
        Assert.Equal(62, requests.Count);
    }

    /// <summary>Отвечает на запросы по одному, как сервер Google.</summary>
    static async Task ServeAsync(SslStream stream, List<string> requests, CancellationToken stop)
    {
        while (await ReadHeadAsync(stream, stop) is { } head)
        {
            var length = head.Split("\r\n").FirstOrDefault(line => line.StartsWith("Content-Length: "))?[16..];
            await stream.ReadExactlyAsync(new byte[int.Parse(length ?? "0")], stop);
            lock (requests)
                requests.Add(head);
            var body = head.StartsWith("POST /token") ? """{"access_token":"ACCESS","expires_in":3599}""" : head.Contains("getRating") ? """{"items":[{"rating":"none"}]}""" : null;
            var answer = body == null ? "HTTP/1.1 204 No Content\r\nVary: Origin\r\nServer: ESF\r\nContent-Length: 0\r\n\r\n"
                : $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n{body}";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(answer), stop);
        }
    }

    // По одному байту, чтобы не забрать лишнего: следующий запрос приходит по тому же соединению.
    static async Task<string?> ReadHeadAsync(Stream stream, CancellationToken stop)
    {
        var head = new StringBuilder();
        var one = new byte[1];
        while (await stream.ReadAsync(one, stop) == 1)
        {
            head.Append((char)one[0]);
            if (head.Length > 4 && head.ToString(head.Length - 4, 4) == "\r\n\r\n")
                return head.ToString();
        }
        return null;
    }
}

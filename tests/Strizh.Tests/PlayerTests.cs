using System.Net;
using Strizh.Media;
using Strizh.YouTube;

namespace Strizh.Tests;

/// <summary>Всё, что плеер решает сам: откуда начать, какое качество взять и какие субтитры показать.</summary>
public class PlayerTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    static byte[] File(string name) => System.IO.File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    #region Перемотка

    static async Task<VideoStreams> OpenAsync(SpeedMeter? meter = null)
    {
        var files = new Dictionary<string, byte[]> { ["/video"] = File("video.mp4"), ["/audio"] = File("audio.mp4") };
        MediaFormat Format(string path, bool isVideo) => new()
        {
            Url = "https://test" + path, Size = files[path].Length, HeaderSize = Mp4Tests.HeaderSize(files[path]), IsVideo = isVideo, IsMain = true, Width = 128, Height = 72,
        };
        var http = new HttpClient(new FakeServer((request, _) => FakeServer.Part(files[request.RequestUri!.AbsolutePath], request)));
        var streams = new VideoStreams(http, new YouTubeClient(http, new(), "ru", "RU"), new Video { Formats = [Format("/video", true), Format("/audio", false)] }, 480, meter);
        await streams.OpenAsync(Token);
        return streams;
    }

    /// <summary>Опорные кадры в эталоне стоят раз в секунду.</summary>
    [Theory]
    [InlineData(2.6, true, 2.6)]
    [InlineData(2.6, false, 2)]
    [InlineData(3, true, 3)]
    [InlineData(0, true, 0)]
    public async Task Sound_starts_where_the_picture_is_shown(double place, bool isExact, double expected)
    {
        using var streams = await OpenAsync();
        Assert.Equal(expected, streams.Seek(TimeSpan.FromSeconds(place), isExact).TotalSeconds, 0.001);
        var picture = await streams.Picture.ReadAsync(Token);
        Assert.True(picture.IsKey); // без опорного кадра остальные не раскодировать
        Assert.Equal(Math.Floor(place), picture.Time.TotalSeconds, 0.001);
        var sound = await streams.Sound.ReadAsync(Token);
        Assert.InRange(sound.Time.TotalSeconds, expected - 0.024, expected + 0.001);
    }

    [Fact]
    public async Task Seeking_past_the_end_shows_the_last_seconds()
    {
        using var streams = await OpenAsync();
        Assert.Equal(4, streams.Seek(TimeSpan.FromSeconds(100), true).TotalSeconds, 0.001);
    }

    #endregion

    #region Качество

    static Video Create(params (int Side, int Bitrate, int Rate)[] formats) =>
        new() { Formats = [.. formats.Select(f => new MediaFormat { IsVideo = true, Width = f.Side * 16 / 9, Height = f.Side, Bitrate = f.Bitrate, FramesPerSecond = f.Rate })] };

    // Настоящие числа: Big Buck Bunny.
    static readonly Video Usual = Create((1080, 4400000, 60), (720, 2500000, 60), (480, 1200000, 30), (360, 650000, 30), (240, 310000, 30), (144, 170000, 30));

    [Theory]
    [InlineData(0, 720, 360)] // скорость ещё неизвестна
    [InlineData(4600, 720, 720)] // Wi-Fi, как на Lumia 435
    [InlineData(4600, 480, 480)] // больше экрану не нужно
    [InlineData(300, 720, 480)]
    [InlineData(150, 720, 360)]
    [InlineData(20, 720, 144)] // хуже некуда, но что-то показать надо
    public void Quality_follows_the_network(int kilobytes, int limit, int expected) => Assert.Equal(expected, Quality.Choose(Usual, kilobytes * 1024.0, limit));

    [Fact]
    public void Lower_quality_is_found()
    {
        Assert.Equal((480, 144, 144), (Quality.Lower(Usual, 720), Quality.Lower(Usual, 240), Quality.Lower(Usual, 144)));
        Assert.Equal([144, 240, 360, 480, 720, 1080], Quality.Of(Usual));
    }

    [Fact]
    public void Fewer_frames_are_better_at_the_same_size() => Assert.Equal(30, Create((720, 2, 60), (720, 1, 30)).FindVideo(720).FramesPerSecond);

    [Fact]
    public void Vertical_video_is_measured_by_its_width()
    {
        var video = new Video { Formats = [new() { IsVideo = true, Width = 480, Height = 854, Bitrate = 1 }, new() { IsVideo = true, Width = 720, Height = 1280, Bitrate = 1 }] };
        Assert.Equal(480, video.FindVideo(480).Width);
        Assert.Equal([480, 720], Quality.Of(video));
    }

    [Fact]
    public void Speed_forgets_the_old_network()
    {
        var meter = new SpeedMeter(1000000);
        Assert.Equal(1000000, meter.Speed);
        meter.Add(1000, TimeSpan.FromSeconds(5)); // крошечный файл о скорости не говорит
        Assert.Equal(1000000, meter.Speed);
        for (var i = 0; i < 10; i++)
            meter.Add(100000, TimeSpan.FromSeconds(1));
        Assert.InRange(meter.Speed, 90000, 115000);
        Assert.Equal(0, new SpeedMeter(0).Speed);
    }

    #endregion

    #region Субтитры

    const string Xml = """
        <?xml version="1.0" encoding="utf-8" ?><transcript><text start="13.24" dur="2.56">A few years ago,
        I broke into my own house.</text><text start="16.88" dur="1.216">it&amp;#39;s &amp;quot;ok&amp;quot; &lt; 5</text><text start="18" dur="4">first line</text><text start="20" dur="4">second line</text><text start="21" dur="4">third line</text><text start="30" dur="1"></text></transcript>
        """;

    static string At(Captions captions, double seconds) => captions.TextAt(TimeSpan.FromSeconds(seconds)).ReplaceLineEndings("|");

    [Fact]
    public void Captions_are_shown_in_time()
    {
        var captions = Captions.Parse(Xml);
        Assert.Equal(5, captions.Count); // соседние строки не теряются, а пустая не нужна
        Assert.Equal(["", "A few years ago,|I broke into my own house.", "", "it's \"ok\" < 5", "it's \"ok\" < 5", "first line", "first line|second line", "second line|third line", "third line", ""],
            new[] { 0, 13.24, 15.9, 17, 18 - 0.001, 19, 20.5, 21.5, 24.5, 30.5 }.Select(time => At(captions, time)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>Sorry...")]
    [InlineData("""<!DOCTYPE a [<!ENTITY b "c">]><transcript><text start="1" dur="1">&b;</text></transcript>""")]
    public void Wrong_captions_are_refused(string text) => Assert.Throws<FormatException>(() => Captions.Parse(text));

    static CaptionTrack Track(string language, bool isAutomatic, bool isTranslatable = true) => new() { Language = language, IsAutomatic = isAutomatic, IsTranslatable = isTranslatable, Name = language };

    [Fact]
    public void Best_captions_are_found()
    {
        (string?, bool?, bool) Find(string language, params CaptionTrack[] tracks)
        {
            var track = CaptionTrack.Find(tracks, language, out var isTranslated);
            return (track?.Language, track?.IsAutomatic, isTranslated);
        }
        Assert.Equal(("ru", false, false), Find("ru", Track("en", false), Track("ru", true), Track("ru", false)));
        Assert.Equal(("ru", true, false), Find("ru", Track("en", false), Track("ru", true)));
        Assert.Equal(("pt-BR", false, false), Find("pt", Track("pt-BR", false)));
        Assert.Equal(("en", false, true), Find("ru", Track("en", true), Track("en", false))); // перевод лучше делать с авторских
        Assert.Equal((null, null, false), Find("ru", Track("en", false, false)));
        Assert.Equal(("ru", true, false), Find("ru", Track("ru", true, false)));
        Assert.Equal((null, null, false), Find("ru"));
    }

    [Fact]
    public async Task Other_client_is_asked_for_captions()
    {
        var server = new FakeServer((request, body) => request.Method == HttpMethod.Get ? FakeServer.Text(Xml)
            : FakeServer.Text(body.Contains("VISIONOS") ? """{"captions":{"playerCaptionsTracklistRenderer":{"captionTracks":[{"baseUrl":"https://t/api?v=1","name":{"runs":[{"text":"Английский"}]},"languageCode":"en","kind":"asr","isTranslatable":true},{"name":{}}]}}}""" : "{}"));
        var client = new YouTubeClient(new HttpClient(server), new(), "ru", "RU");
        var video = new Video { Id = "V", Client = "IOS_PRODUCER", Captions = [] };
        var track = Assert.Single(await client.GetCaptionTracksAsync(video, Token));
        Assert.Equal(("Английский", "en", true), (track.Name, track.Language, track.IsAutomatic));
        await client.GetCaptionTracksAsync(video, Token);
        Assert.Single(server.Requests); // второй раз спрашивать незачем

        Assert.Equal(5, (await client.GetCaptionsAsync(track, "ru", Token)).Count);
        Assert.Equal("https://t/api?v=1&fmt=srv1&tlang=ru", server.Requests[1].Request.RequestUri!.ToString());
    }

    [Fact]
    public async Task Refused_translation_is_explained()
    {
        var client = new YouTubeClient(new HttpClient(new FakeServer((_, _) => new(HttpStatusCode.TooManyRequests))), new(), "ru", "RU");
        var error = await Assert.ThrowsAsync<YouTubeException>(() => client.GetCaptionsAsync(new CaptionTrack { Url = "https://t/api?v=1" }, "ru", Token));
        Assert.Contains("не переводит", error.Message);
    }

    #endregion
}

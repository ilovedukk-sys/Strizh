using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Strizh.Media;

namespace Strizh.YouTube
{
    /// <summary>Две дорожки одного видео. Новую ссылку берёт одну на двоих: обычно они перестают работать вместе.</summary>
    public sealed class VideoStreams : IDisposable
    {
        private readonly SemaphoreSlim _renewing = new SemaphoreSlim(1);
        private readonly YouTubeClient _client;
        private Video _video;

        /// <param name="maxHeight">Качество: 480 — это 480p или ниже, если такого нет.</param>
        /// <param name="meter">Куда записывать скорость загрузки.</param>
        public VideoStreams(HttpClient http, YouTubeClient client, Video video, int maxHeight, SpeedMeter meter = null)
        {
            _client = client;
            _video = video;
            var picture = video.FindVideo(maxHeight);
            var sound = video.FindAudio();
            if (picture == null || sound == null)
                throw new YouTubeException(video.IsLive ? "Эфиры пока не поддерживаются" : "У этого видео нет дорожек, которые понимает телефон");
            Picture = new TrackReader(http, picture, RenewAsync, meter);
            Sound = new TrackReader(http, sound, RenewAsync, meter);
        }

        public TrackReader Picture { get; }

        public TrackReader Sound { get; }

        /// <summary>Чьи ссылки работают сейчас.</summary>
        public string Client
        {
            get { return _video.Client; }
        }

        public TimeSpan Length
        {
            get { return Picture.Length > Sound.Length ? Picture.Length : Sound.Length; }
        }

        public Task OpenAsync(CancellationToken cancellation)
        {
            return Task.WhenAll(Picture.OpenAsync(cancellation), Sound.OpenAsync(cancellation));
        }

        /// <summary>Переходит к месту.</summary>
        /// <param name="isExact">
        /// true — показ начнётся ровно отсюда. Кадры всё равно идут с опорного, который раньше: без них картинку не раскодировать,
        /// а лишние проигрыватель пропускает. false — всё начнётся с опорного кадра: проще для телефона, но до нескольких секунд раньше.
        /// </param>
        /// <returns>С какого места начнётся показ.</returns>
        public TimeSpan Seek(TimeSpan position, bool isExact)
        {
            var key = Picture.Seek(position, false);
            var start = isExact && position < Length ? position : key;
            Sound.Seek(start, true);
            return start;
        }

        private async Task<MediaFormat> RenewAsync(MediaFormat refused, CancellationToken cancellation)
        {
            await _renewing.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                var known = _video.Find(refused.Itag, refused.Version);
                if (known != null && known.Url != refused.Url)
                    return known; // другая дорожка уже взяла новые ссылки
                var video = await _client.OpenAsync(_video.Id, _video.Client, cancellation).ConfigureAwait(false);
                var format = video.Find(refused.Itag, refused.Version);
                if (format == null)
                    throw new YouTubeException("Ссылка устарела, а новой для этого качества YouTube не дал");
                _video = video;
                return format;
            }
            finally
            {
                _renewing.Release();
            }
        }

        public void Dispose()
        {
            Picture.Dispose();
            Sound.Dispose();
        }
    }
}

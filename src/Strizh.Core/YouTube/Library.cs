using System;
using System.Collections.Generic;
using System.Globalization;

namespace Strizh.YouTube
{
    /// <summary>
    /// То, что приложение помнит само, без аккаунта: история с местами, на которых видео остановлено, и список «посмотреть позже».
    /// Обращаться к ней нужно из одного потока.
    /// </summary>
    public sealed class Library
    {
        private const int MaxHistory = 500;
        private const int MaxLater = 1000;

        // Начало и самый конец не в счёт: с них видео проще смотреть сначала.
        private static readonly TimeSpan Edge = TimeSpan.FromSeconds(15);

        private readonly List<Watched> _history = new List<Watched>(); // недавние — первыми
        private readonly List<FeedItem> _later = new List<FeedItem>();
        private readonly Dictionary<string, Watched> _known = new Dictionary<string, Watched>();
        private readonly HashSet<string> _saved = new HashSet<string>();

        /// <summary>Изменилось с последнего сохранения.</summary>
        public bool IsChanged { get; private set; }

        #region История

        /// <summary>Недавние сверху. Вместо даты выхода — когда смотрели.</summary>
        public IReadOnlyList<FeedItem> GetHistory(DateTime now)
        {
            var result = new List<FeedItem>();
            foreach (var watched in _history)
            {
                watched.Video.Details = Texts.Ago(watched.Time, now);
                watched.Video.Watched = watched.Share;
                result.Add(watched.Video);
            }
            return result;
        }

        /// <summary>Запоминает, докуда досмотрено.</summary>
        public void Watch(FeedItem video, TimeSpan position, TimeSpan length, DateTime now)
        {
            Watched watched;
            if (_known.TryGetValue(video.Id, out watched))
                _history.Remove(watched);
            else
                _known.Add(video.Id, watched = new Watched());
            watched.Video = video.Copy();
            watched.Position = position;
            watched.Length = length;
            watched.Time = now;
            _history.Insert(0, watched);
            if (_history.Count > MaxHistory)
            {
                _known.Remove(_history[MaxHistory].Video.Id);
                _history.RemoveAt(MaxHistory);
            }
            IsChanged = true;
        }

        /// <summary>С какого места продолжить; ноль — сначала.</summary>
        public TimeSpan PositionOf(string video)
        {
            Watched watched;
            return _known.TryGetValue(video, out watched) && watched.Position > Edge && watched.Position < watched.Length - Edge ? watched.Position : TimeSpan.Zero;
        }

        /// <summary>Какая часть видео уже просмотрена, от 0 до 1.</summary>
        public double ShareOf(string video)
        {
            Watched watched;
            return _known.TryGetValue(video, out watched) ? watched.Share : 0;
        }

        public void Forget(string video)
        {
            Watched watched;
            if (!_known.TryGetValue(video, out watched))
                return;
            _known.Remove(video);
            _history.Remove(watched);
            IsChanged = true;
        }

        public void ClearHistory()
        {
            _known.Clear();
            _history.Clear();
            IsChanged = true;
        }

        #endregion

        #region Посмотреть позже

        /// <summary>Добавленные последними — сверху.</summary>
        public IReadOnlyList<FeedItem> GetLater()
        {
            foreach (var video in _later)
                video.Watched = ShareOf(video.Id);
            return new List<FeedItem>(_later);
        }

        public bool IsLater(string video)
        {
            return _saved.Contains(video);
        }

        public void SetLater(FeedItem video, bool isLater)
        {
            if (isLater == _saved.Contains(video.Id))
                return;
            if (isLater)
            {
                _saved.Add(video.Id);
                var copy = video.Copy();
                copy.Details = null; // «вчера» через неделю будет неправдой
                _later.Insert(0, copy);
                if (_later.Count > MaxLater)
                {
                    _saved.Remove(_later[MaxLater].Id);
                    _later.RemoveAt(MaxLater);
                }
            }
            else
            {
                _saved.Remove(video.Id);
                _later.RemoveAll(other => other.Id == video.Id);
            }
            IsChanged = true;
        }

        #endregion

        #region Хранение

        public static Library Load(string text)
        {
            var library = new Library();
            if (string.IsNullOrEmpty(text))
                return library;
            Json saved;
            try
            {
                saved = Json.Parse(text);
            }
            catch (FormatException)
            {
                return library;
            }
            foreach (var item in saved["history"].Items)
            {
                var video = FeedItem.Read(item["video"]);
                if (video == null || library._known.ContainsKey(video.Id))
                    continue;
                var watched = new Watched
                {
                    Video = video,
                    Position = TimeSpan.FromSeconds(item["position"].Number),
                    Length = TimeSpan.FromSeconds(item["length"].Number),
                    Time = new DateTime(Math.Max(0, Math.Min(DateTime.MaxValue.Ticks, item["time"].Number)), DateTimeKind.Utc),
                };
                library._known.Add(video.Id, watched);
                library._history.Add(watched);
            }
            foreach (var item in saved["later"].Items)
            {
                var video = FeedItem.Read(item);
                if (video != null && library._saved.Add(video.Id))
                    library._later.Add(video);
            }
            return library;
        }

        public string Save()
        {
            var history = new List<object>();
            foreach (var watched in _history)
                history.Add(Json.Map("video", watched.Video.Write(), "position", (long)watched.Position.TotalSeconds, "length", (long)watched.Length.TotalSeconds,
                    "time", watched.Time.Ticks.ToString(CultureInfo.InvariantCulture)));
            var later = new List<object>();
            foreach (var video in _later)
                later.Add(video.Write());
            IsChanged = false;
            return Json.Write(Json.Map("history", history, "later", later));
        }

        #endregion

        private sealed class Watched
        {
            public FeedItem Video;
            public TimeSpan Position;
            public TimeSpan Length;
            public DateTime Time;

            public double Share
            {
                get { return Length <= TimeSpan.Zero ? 0 : Length - Position < Edge ? 1 : Math.Max(0, Math.Min(1, Position.TotalSeconds / Length.TotalSeconds)); }
            }
        }
    }
}

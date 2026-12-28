using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Xml;

namespace Strizh.YouTube
{
    /// <summary>Субтитры, которые есть у видео.</summary>
    public sealed class CaptionTrack
    {
        /// <summary>Название на языке запроса, например «Английский (создано автоматически)».</summary>
        public string Name { get; internal set; }

        /// <summary>Код языка: en, pt-BR.</summary>
        public string Language { get; internal set; }

        /// <summary>Их распознал сам YouTube, а не написал автор.</summary>
        public bool IsAutomatic { get; internal set; }

        internal string Url { get; set; }

        internal string UserAgent { get; set; }

        internal bool IsTranslatable { get; set; }

        /// <summary>Находит подходящие субтитры: на нужном языке, лучше авторские.</summary>
        /// <param name="isTranslated">На нужном языке ничего нет, и найденные придётся перевести.</param>
        /// <returns>null, если показать нечего.</returns>
        public static CaptionTrack Find(IReadOnlyList<CaptionTrack> tracks, string language, out bool isTranslated)
        {
            CaptionTrack best = null;
            var bestRank = 0;
            foreach (var track in tracks)
            {
                var rank = (IsSame(track.Language, language) ? 4 : track.IsTranslatable ? 1 : 0) + (track.IsAutomatic ? 0 : 1);
                if (rank > bestRank && (track.IsTranslatable || IsSame(track.Language, language)))
                {
                    best = track;
                    bestRank = rank;
                }
            }
            isTranslated = best != null && !IsSame(best.Language, language);
            return best;
        }

        // «pt-BR» подходит тому, кто читает по-португальски.
        private static bool IsSame(string first, string second)
        {
            return first != null && second != null && string.Equals(first.Split('-')[0], second.Split('-')[0], StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Загруженные субтитры.</summary>
    public sealed class Captions
    {
        // Строки автоматических субтитров набегают друг на друга: пока идёт новая, видна и прежняя. Больше двух не нужно.
        private const int MaxLines = 2;
        private const int MaxOverlap = 8;

        private readonly List<Line> _lines;

        private Captions(List<Line> lines)
        {
            _lines = lines;
        }

        public int Count
        {
            get { return _lines.Count; }
        }

        /// <summary>Что показать в этот момент; пустая строка, если ничего.</summary>
        public string TextAt(TimeSpan time)
        {
            var low = 0;
            var high = _lines.Count;
            while (low < high) // первая строка, которая ещё не началась
            {
                var middle = (low + high) / 2;
                if (_lines[middle].Start <= time)
                    low = middle + 1;
                else
                    high = middle;
            }
            var result = "";
            var shown = 0;
            for (var i = low - 1; i >= 0 && i >= low - MaxOverlap && shown < MaxLines; i--)
                if (_lines[i].End > time)
                {
                    result = shown++ == 0 ? _lines[i].Text : _lines[i].Text + "\n" + result;
                }
            return result;
        }

        /// <summary>Читает субтитры в простом формате YouTube: text с началом и длительностью в секундах.</summary>
        /// <exception cref="FormatException">Это не субтитры.</exception>
        internal static Captions Parse(string text)
        {
            var lines = new List<Line>();
            try
            {
                using (var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CheckCharacters = false }))
                    for (reader.Read(); !reader.EOF;)
                    {
                        if (reader.NodeType != XmlNodeType.Element || reader.Name != "text")
                        {
                            reader.Read();
                            continue;
                        }
                        var start = Seconds(reader.GetAttribute("start"));
                        var end = start + Seconds(reader.GetAttribute("dur"));
                        var content = reader.ReadInnerXml(); // сам переходит к следующей строке
                        // Знаки закодированы дважды: сначала для показа на сайте, потом для самого XML.
                        content = WebUtility.HtmlDecode(WebUtility.HtmlDecode(content)).Trim();
                        if (content.Length > 0)
                            lines.Add(new Line { Start = start, End = end, Text = content });
                    }
            }
            catch (XmlException e)
            {
                throw new FormatException("YouTube прислал непонятные субтитры", e);
            }
            lines.Sort((a, b) => a.Start.CompareTo(b.Start));
            return new Captions(lines);
        }

        private static TimeSpan Seconds(string text)
        {
            double seconds;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && seconds >= 0 && seconds < 1e6 ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;
        }

        private struct Line
        {
            public TimeSpan Start;
            public TimeSpan End;
            public string Text;
        }
    }
}

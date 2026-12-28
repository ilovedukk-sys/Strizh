using System;
using System.Collections.Generic;
using Strizh.Media;

namespace Strizh.YouTube
{
    /// <summary>Какое качество тянет сеть. Качество — это меньшая сторона кадра: 480 и для лежачего, и для стоячего видео.</summary>
    public static class Quality
    {
        /// <summary>Пока скорость неизвестна, начинать стоит с этого: такое видео пойдёт почти в любой сети.</summary>
        private const int Unknown = 360;

        // Сеть неровная, а звук загружается рядом: видео с запасом в полтора раза запас действительно накопит.
        private const double Margin = 1.5;
        private const int Sound = 130000;

        /// <summary>Качества этого видео по возрастанию.</summary>
        public static IReadOnlyList<int> Of(Video video)
        {
            var result = new List<int>();
            foreach (var format in video.Formats)
                if (format.IsVideo && !result.Contains(format.Side))
                    result.Add(format.Side);
            result.Sort();
            return result;
        }

        /// <summary>Лучшее качество, за которым успеет сеть.</summary>
        /// <param name="speed">Байтов в секунду; 0 — неизвестна.</param>
        /// <param name="limit">Больше этого не выбирать: на маленьком экране разницы не видно, а телефону тяжелее.</param>
        public static int Choose(Video video, double speed, int limit)
        {
            var sides = Of(video);
            if (sides.Count == 0)
                return limit;
            var best = sides[0];
            foreach (var side in sides)
            {
                var format = video.FindVideo(side);
                if (side <= limit && (speed > 0 ? (format.Bitrate + Sound) * Margin <= speed * 8 : side <= Unknown))
                    best = side;
            }
            return best;
        }

        /// <summary>Следующее качество ниже этого или то же самое, если ниже нет.</summary>
        public static int Lower(Video video, int side)
        {
            var result = side;
            foreach (var other in Of(video))
                if (other < side)
                    result = other;
            return result;
        }
    }
}

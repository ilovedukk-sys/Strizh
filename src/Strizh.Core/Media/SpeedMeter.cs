using System;

namespace Strizh.Media
{
    /// <summary>
    /// Скорость сети по последним загрузкам. Паузы между ними не считаются: когда запас полон, плеер ничего и не загружает.
    /// Методы можно вызывать из любых потоков.
    /// </summary>
    public sealed class SpeedMeter
    {
        // Маленький файл показывает не скорость, а задержку ответа.
        private const int MinBytes = 40 * 1024;

        // Каждая новая загрузка убавляет вес прежних: важно, какая сеть сейчас.
        private const double Memory = 0.7;

        private readonly object _lock = new object();
        private double _bytes;
        private double _seconds;

        /// <param name="last">Скорость с прошлого раза; 0 — неизвестна.</param>
        public SpeedMeter(double last)
        {
            if (last > 0)
            {
                _bytes = last;
                _seconds = 1;
            }
        }

        /// <summary>Байтов в секунду; 0, пока ничего не измерено.</summary>
        public double Speed
        {
            get
            {
                lock (_lock)
                    return _seconds > 0 ? _bytes / _seconds : 0;
            }
        }

        public void Add(int bytes, TimeSpan time)
        {
            if (bytes < MinBytes || time <= TimeSpan.Zero)
                return;
            lock (_lock)
            {
                _bytes = _bytes * Memory + bytes;
                _seconds = _seconds * Memory + time.TotalSeconds;
            }
        }
    }
}

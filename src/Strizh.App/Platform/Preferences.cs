using Windows.Foundation.Collections;
using Windows.Graphics.Display;
using Windows.Storage;
using Windows.UI.Xaml;

namespace Strizh.App
{
    /// <summary>Что человек выбрал в плеере и какой была сеть. Хранится только на этом телефоне.</summary>
    internal static class Preferences
    {
        // Выше 720p плеер не поднимается сам и не даёт поднять: на таких телефонах это заняло бы слишком много памяти.
        private const int MaxSide = 720;

        private static IPropertySet Values
        {
            get { return ApplicationData.Current.LocalSettings.Values; }
        }

        /// <summary>Язык приложения: ru или en; null — как в телефоне.</summary>
        public static string Language
        {
            get { return Values["language"] as string; }
            set { Values["language"] = value; }
        }

        /// <summary>Рассказывать YouTube, что смотрят: по этому он подбирает ленту.</summary>
        public static bool SendsViews
        {
            get { return Values["sendsViews"] as bool? ?? true; }
            set { Values["sendsViews"] = value; }
        }

        /// <summary>Вести историю на телефоне.</summary>
        public static bool KeepsHistory
        {
            get { return Values["keepsHistory"] as bool? ?? true; }
            set { Values["keepsHistory"] = value; }
        }

        /// <summary>Выбранное качество; 0 — по скорости сети.</summary>
        public static int Quality
        {
            get { return Values["quality"] as int? ?? 0; }
            set { Values["quality"] = value; }
        }

        /// <summary>Язык субтитров; null — выключены.</summary>
        public static string CaptionLanguage
        {
            get { return Values["captions"] as string; }
            set { Values["captions"] = value; }
        }

        /// <summary>Скорость сети с прошлого раза, байтов в секунду; 0 — неизвестна.</summary>
        public static double Speed
        {
            get { return Values["speed"] as double? ?? 0; }
            set { Values["speed"] = value; }
        }

        /// <summary>Лучшее качество, которое на этом экране ещё имеет смысл.</summary>
        public static int ScreenSide
        {
            get
            {
                var bounds = Window.Current.Bounds;
                var side = System.Math.Min(bounds.Width, bounds.Height) * DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel;
                return side < 600 ? 480 : MaxSide; // экран 480×800 или 540×960
            }
        }
    }
}

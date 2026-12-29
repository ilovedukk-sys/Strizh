using System;
using System.Globalization;

namespace Strizh
{
    /// <summary>Все надписи и сообщения, по-русски и по-английски. В остальном коде их быть не должно: за этим следит тест.</summary>
    public static class Texts
    {
        /// <summary>true — русский, false — английский.</summary>
        public static bool IsRussian { get; set; } = true;

        private static string T(string russian, string english)
        {
            return IsRussian ? russian : english;
        }

        #region Числа и даты

        private static string Plural(long count, string one, string few, string many)
        {
            var last = count % 10;
            var two = count % 100;
            return last == 1 && two != 11 ? one : last >= 2 && last <= 4 && (two < 12 || two > 14) ? few : many;
        }

        /// <summary>«12 345», «1,4 млн».</summary>
        public static string Short(long count)
        {
            if (count < 1000)
                return count.ToString(CultureInfo.InvariantCulture);
            string unit;
            double value;
            if (count < 999500)
            {
                value = count / 1e3;
                unit = T(" тыс.", "K");
            }
            else if (count < 999500000)
            {
                value = count / 1e6;
                unit = T(" млн", "M");
            }
            else
            {
                value = count / 1e9;
                unit = T(" млрд", "B");
            }
            var text = value.ToString(value < 9.95 ? "0.#" : "0", CultureInfo.InvariantCulture);
            return (IsRussian ? text.Replace('.', ',') : text) + unit;
        }

        public static string Views(long count)
        {
            return Short(count) + (IsRussian ? count < 1000 ? Plural(count, " просмотр", " просмотра", " просмотров") : " просмотров" : count == 1 ? " view" : " views");
        }

        /// <summary>Сколько времени прошло, крупно: «3 часа назад».</summary>
        public static string Ago(DateTime time, DateTime now)
        {
            var span = now - time;
            if (span < TimeSpan.FromMinutes(1))
                return T("только что", "just now");
            if (span < TimeSpan.FromHours(1))
                return Ago((long)span.TotalMinutes, "минуту", "минуты", "минут", "minute");
            if (span < TimeSpan.FromDays(1))
                return Ago((long)span.TotalHours, "час", "часа", "часов", "hour");
            if (span < TimeSpan.FromDays(7))
                return Ago((long)span.TotalDays, "день", "дня", "дней", "day");
            if (span < TimeSpan.FromDays(30))
                return Ago((long)span.TotalDays / 7, "неделю", "недели", "недель", "week");
            if (span < TimeSpan.FromDays(365))
                return Ago((long)(span.TotalDays / 30.4), "месяц", "месяца", "месяцев", "month");
            return Ago((long)(span.TotalDays / 365), "год", "года", "лет", "year");
        }

        private static string Ago(long count, string one, string few, string many, string english)
        {
            count = Math.Max(1, count);
            return IsRussian ? count + " " + Plural(count, one, few, many) + " назад" : count + " " + english + (count == 1 ? "" : "s") + " ago";
        }

        #endregion

        #region Ошибки сети, YouTube и Google

        public static string NoConnection(string details) => T("Нет связи с сервером. ", "No connection to the server. ") + details;
        internal static string BadJson(int position) => T("Это не JSON: ошибка в знаке ", "Not JSON: error at character ") + position;
        internal static string DamagedVideo => T("Файл MP4 повреждён", "The MP4 file is damaged");
        internal static string NoTrack => T("В начале файла нет описания дорожки H.264 или AAC", "The file has no H.264 or AAC track description");
        internal static string NoIndex => T("В начале файла нет оглавления", "The file has no index");
        internal static string NestedIndex => T("Оглавление ссылается на другое оглавление", "The index refers to another index");
        internal static string AbsoluteOffset => T("Место данных отсчитано от начала файла, а не куска", "Data offsets are counted from the file, not from the fragment");
        internal static string EmptySegment => T("В куске видео нет кадров", "The video segment has no frames");
        internal static string WrongIndex => T("Оглавление видео не сходится с размером файла", "The video index does not match the file size");
        internal static string VideoChanged => T("Видео изменилось, пока его смотрели", "The video has changed while it was playing");
        internal static string LinkRefused(int status) => T("YouTube не отдаёт видео: ответ ", "YouTube refuses to send the video: status ") + status;
        internal static string VideoServer(int status) => T("Сервер видео ответил ", "The video server answered ") + status;
        internal static string VideoCut => T("Сервер видео прислал меньше, чем обещал", "The video server sent less than it promised");
        internal static string YouTubeAnswered(int status, string method) => T("YouTube ответил ", "YouTube answered ") + status + T(" на запрос ", " to the request ") + method;
        internal static string YouTubeUnclear(string method) => T("YouTube прислал непонятный ответ на запрос ", "YouTube sent an unclear answer to the request ") + method;
        internal static string AddressBlocked => T("YouTube временно не отвечает на запросы с вашего адреса. Подождите немного или смените сеть.",
            "YouTube does not answer your address for now. Wait a little or switch to another network.");
        internal static string NoLinks => T("YouTube не дал ссылок на это видео", "YouTube gave no links to this video");
        internal static string NoPage => T("YouTube не показал эту страницу", "YouTube did not show this page");
        internal static string LiveUnsupported => T("Эфиры пока не поддерживаются", "Live streams are not supported yet");
        internal static string NoSuitableTracks => T("У этого видео нет дорожек, которые понимает телефон", "This video has no tracks that the phone understands");
        internal static string LinkExpired => T("Ссылка устарела, а новой для этого качества YouTube не дал", "The link has expired, and YouTube gave no new one for this quality");
        internal static string BadSettings(string what) => T("Настройки клиентов YouTube не подходят: ", "The YouTube client settings do not fit: ") + what;
        internal static string BadCaptions => T("YouTube прислал непонятные субтитры", "YouTube sent unclear captions");
        internal static string CaptionsBusy => T("YouTube сейчас не отдаёт субтитры: слишком много запросов.", "YouTube does not send captions now: too many requests.");
        internal static string TranslationBusy => T("YouTube сейчас не переводит субтитры: слишком много запросов.", "YouTube does not translate captions now: too many requests.");
        internal static string CaptionsRefused(int status) => T("YouTube не отдал субтитры: ответ ", "YouTube refused to send the captions: status ") + status;
        internal static string BadNews => T("YouTube прислал непонятный список новых видео", "YouTube sent an unclear list of new videos");
        internal static string GoogleUnclear(int status) => T("Google прислал непонятный ответ с кодом ", "Google sent an unclear answer with status ") + status;
        internal static string GoogleRefused => T("Google отказал", "Google refused");
        internal static string SignInNeeded => T("Нужно войти в аккаунт Google", "You need to sign in to your Google account");
        internal static string NoPermanentAccess => T("Google не дал постоянного доступа", "Google did not give permanent access");
        internal static string QuotaExceeded => T("На сегодня лимит запросов к YouTube исчерпан", "The daily limit of requests to YouTube is used up");
        internal static string ApiDisabled => T("В проекте Google Cloud не включён YouTube Data API v3", "YouTube Data API v3 is not enabled in the Google Cloud project");
        internal static string NoChannel => T("У этого аккаунта Google ещё нет канала YouTube: создайте его на сайте", "This Google account has no YouTube channel yet: create it on the website");
        internal static string AccessDenied => T("Вы не дали приложению доступ", "You did not give access to the app");
        internal static string CodeExpired => T("Код устарел: запросите новый", "The code has expired: ask for a new one");
        internal static string WrongKey => T("Ключ Google не подошёл: такого нет, или его тип не «TVs and Limited Input devices»",
            "The Google key does not fit: there is no such key, or its type is not “TVs and Limited Input devices”");
        internal static string WrongSecret => T("Google не принял секрет: он от другого ключа или скопирован не целиком", "Google refused the secret: it belongs to another key or is not complete");
        internal static string NoKeyId => T("Номера ключа (Client ID) здесь нет: он кончается на .apps.googleusercontent.com", "There is no Client ID here: it ends with .apps.googleusercontent.com");
        internal static string NoKeySecret => T("Секрета (Client secret) здесь нет: он начинается с GOCSPX-", "There is no Client secret here: it starts with GOCSPX-");
        internal static string AccessRevoked => T("Доступ отозван: войдите ещё раз", "Access was revoked: sign in again");

        #endregion

        #region Приложение

        public static string AppName => T("Стриж", "Strizh");
        public static string AppError => T("Ошибка в «Стриже»", "Error in Strizh");
        public static string Home => T("главная", "home");
        public static string Subscriptions => T("подписки", "subscriptions");
        public static string Search => T("поиск", "search");
        public static string Mine => T("моё", "library");
        public static string Refresh => T("обновить", "refresh");
        public static string Find => T("найти", "find");
        public static string Settings => T("настройки", "settings");
        public static string WhatToFind => T("что найти", "what to find");
        public static string NothingFound => T("Ничего не нашлось.", "Nothing found.");
        public static string NothingHere => T("Здесь пусто.", "Nothing here.");
        public static string EmptyHome => T("Лента пока пустая. Найдите что-нибудь через поиск и посмотрите хотя бы минуту: после двух-трёх видео YouTube начнёт её подбирать.",
            "The feed is still empty. Find something and watch it for at least a minute: after two or three videos YouTube will start choosing for you.");
        public static string SignInForSubscriptions => T("Войдите в аккаунт Google на вкладке «моё», чтобы увидеть новые видео своих подписок.",
            "Sign in to your Google account on the library tab to see new videos from your subscriptions.");
        public static string NoSubscriptions => T("Подписок в аккаунте нет.", "There are no subscriptions in this account.");
        public static string AllChannels => T("все каналы", "all channels");
        public static string CheckingChannels(int ready, int all) => T("Проверено каналов: ", "Channels checked: ") + ready + T(" из ", " of ") + all;
        public static string History => T("история", "history");
        public static string Later => T("посмотреть позже", "watch later");
        public static string Liked => T("понравившиеся", "liked videos");
        public static string Playlists => T("плейлисты", "playlists");
        public static string YourPlaylists => T("Ваши плейлисты", "Your playlists");
        public static string NoPlaylists => T("Своих плейлистов в аккаунте нет.", "There are no playlists of your own in this account.");
        public static string CreatePlaylist => T("Своих плейлистов в аккаунте нет: создайте их на сайте YouTube.", "There are no playlists of your own in this account: create one on the YouTube website.");
        public static string SignIn => T("войти", "sign in");
        public static string SignOut => T("выйти из аккаунта", "sign out");
        public static string Cancel => T("отмена", "cancel");
        public static string SignInNote => T("Войдите в аккаунт Google: появятся ваши подписки, плейлисты и понравившиеся видео. Пароль здесь вводить не придётся.",
            "Sign in to your Google account to see your subscriptions, playlists and liked videos. You will not have to enter your password here.");
        public static string NoKey => T("Эта сборка сделана без ключа Google. Чтобы войти в аккаунт, введите свой. Лента, поиск и видео работают и без него.",
            "This build has no Google key. To sign in, enter your own. The feed, search and videos work without it.");
        public static string EnterCode(string address) => IsRussian ? "На компьютере или другом телефоне откройте " + address + " и введите код. Приложение не сворачивайте."
            : "On a computer or another phone open " + address + " and enter the code. Keep the app open.";

        public static string Videos => T("видео", "videos");
        public static string AboutChannel => T("о канале", "about");
        public static string NoAbout => T("Автор ничего о канале не написал.", "The author wrote nothing about the channel.");
        public static string NoVideos => T("Обычных видео на канале нет.", "There are no regular videos on this channel.");
        public static string NoChannelPlaylists => T("Плейлистов на канале нет.", "There are no playlists on this channel.");
        public static string Subscribe => T("подписаться", "subscribe");
        public static string Subscribed => T("вы подписаны", "subscribed");

        public static string Description => T("описание", "about");
        public static string Related => T("похожие", "related");
        public static string Comments => T("комментарии", "comments");
        public static string Quality => T("качество", "quality");
        public static string Likes(string count) => T("нравится: ", "likes: ") + count;
        public static string Like => T("нравится", "like");
        public static string Dislike => T("не нравится", "dislike");
        public static string ToPlaylist => T("в плейлист", "to a playlist");
        public static string AddedTo(string playlist) => IsRussian ? "Добавлено в «" + playlist + "»." : "Added to “" + playlist + "”.";
        public static string LaterButton => T("позже", "later");
        public static string Share => T("поделиться", "share");
        public static string OpenChannel => T("открыть канал", "open the channel");
        public static string RemoveFromLater => T("убрать из «посмотреть позже»", "remove from watch later");
        public static string RemoveFromHistory => T("убрать из истории", "remove from history");
        public static string ClearHistory => T("очистить историю", "clear history");
        public static string ClearHistoryAsk => T("Стереть историю просмотров на этом телефоне? Места, на которых вы остановились, тоже забудутся.",
            "Erase the watch history on this phone? The places where you stopped will be forgotten too.");
        public static string NoDescription(string reason) => T("Описание не загрузилось. ", "The description did not load. ") + reason;
        public static string CommentsOff => T("Комментарии к этому видео отключены.", "Comments are turned off for this video.");
        public static string NoComments => T("Комментариев пока нет.", "No comments yet.");
        public static string Creator => T("автор", "author");
        public static string Loading => T("загрузка…", "loading…");
        public static string Replies(string count) => T("ответы", "replies") + (count == null ? "" : ": " + count);
        public static string MoreReplies => T("ещё ответы", "more replies");

        public static string TapToRetry => T("Нажмите на кадр, чтобы повторить с того же места.", "Tap the picture to try again from the same place.");
        public static string PhonePlayer(string error) => T("Проигрыватель телефона: ", "The phone’s player: ") + error;
        public static string Back10 => T("назад на 10 секунд", "back 10 seconds");
        public static string Forward10 => T("вперёд на 10 секунд", "forward 10 seconds");
        public static string FullScreen => T("на весь экран", "full screen");
        public static string Captions => T("субтитры", "captions");
        public static string CaptionsOff => T("выключены", "off");
        public static string NoCaptions => T("субтитров у этого видео нет", "this video has no captions");
        public static string Translate(string language) => T("перевести: ", "translate: ") + language;
        public static string Auto => T("авто", "auto");

        #endregion

        #region Свой ключ Google

        public static string OwnKey => T("свой ключ Google", "your own Google key");
        public static string CannotSignIn => T("не получается войти?", "cannot sign in?");
        public static string OwnKeyNote => T("Встроенным ключом пользуются все, у кого есть «Стриж». Google пускает через него в аккаунт только 100 человек, и дневной лимит запросов на всех один. "
            + "Со своим ключом счётчик и лимит только ваши. Он бесплатный.",
            "Everyone who has Strizh shares the built-in key. Google lets only 100 people sign in with it, and the daily request limit is shared too. "
            + "With your own key both are yours alone. It is free.");
        public static string HowToGetKey => T("Как получить ключ, написано здесь. Откройте этот адрес на компьютере:", "How to get a key is described here. Open this address on a computer:");
        public static string PasteKey => T("вставьте сюда Client ID и Client secret или весь файл JSON", "paste the Client ID and Client secret here, or the whole JSON file");
        public static string CheckAndSave => T("проверить и сохранить", "check and save");
        public static string UseBuiltInKey => T("вернуть встроенный ключ", "use the built-in key");
        public static string RemoveKey => T("убрать ключ", "remove the key");
        public static string RemoveKeyAsk => T("Убрать свой ключ? Из аккаунта Google придётся выйти.", "Remove your key? You will be signed out of your Google account.");
        public static string OwnKeyUsed => T("Сейчас работает ваш ключ.", "Your own key is in use.");
        public static string BuiltInKeyUsed => T("Сейчас работает встроенный ключ.", "The built-in key is in use.");
        public static string NoKeyUsed => T("Сейчас ключа нет.", "There is no key now.");
        public static string KeyAccepted => T("Google принял ключ.", "Google has accepted the key.");
        public static string NowSignIn => T("Теперь войдите в аккаунт на вкладке «моё».", "Now sign in to your account on the library tab.");
        public static string OwnKeyLimit => T("Со своим ключом лимит только ваш: настройки → «свой ключ Google».", "With your own key the limit is yours alone: settings → “your own Google key”.");

        #endregion

        #region Замеры плеера

        private static string Tenths(double seconds) => seconds.ToString("0.0", CultureInfo.InvariantCulture);
        public static string Seconds(double seconds) => Math.Max(0, seconds).ToString("0", CultureInfo.InvariantCulture) + T(" с", " s");
        public static string FrameRate(int frames) => frames + T(" к/с", " fps");
        public static string StatsAnswer(double seconds) => T("ответ YouTube ", "YouTube answered in ") + Tenths(seconds) + T(" с, ", " s, ");
        public static string StatsStart(double seconds) => T("начало через ", "started in ") + Tenths(seconds) + T(" с", " s");
        public static string StatsWatched(string time, int stops, double seconds) => T("просмотрено ", "watched ") + time + T(", остановок ", ", stops ") + stops + T(" на ", " for ") + Tenths(seconds)
            + T(" с", " s");
        public static string StatsClock(string time, double drift) => T("подряд идёт ", "playing for ") + time + T(", расхождение с часами ", ", clock drift ")
            + drift.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + T(" с", " s");
        public static string StatsSeek(double seconds) => T("перемотка ", "seeking ") + (seconds > 0 ? T("около ", "about ") + Seconds(seconds) : T("ещё не измерена", "not measured yet"));
        public static string StatsRough => T(", грубо", ", rough");
        public static string StatsLowered(int side) => T(", качество снижено до ", ", quality lowered to ") + side + "p";
        public static string StatsBuffer(double picture, double sound, double speed) => T("запас: видео ", "buffer: video ") + Seconds(picture) + T(", звук ", ", sound ") + Seconds(sound)
            + T(", сеть ", ", network ") + (speed / 1024).ToString("0", CultureInfo.InvariantCulture) + T(" КБ/с", " KB/s");
        public static string StatsFrames(int frames, int failures, int links, int reports) => T("кадров отдано ", "frames sent ") + frames + T(", сбоев сети ", ", network failures ") + failures
            + T(", новых ссылок ", ", new links ") + links + T(", сообщений о просмотре ", ", watch reports ") + reports;
        public static string StatsMemory(ulong used, ulong limit) => T("память ", "memory ") + used + T(" из ", " of ") + limit + T(" МБ", " MB");
        public static string StatsRefused => T("телефон не принял:", "the phone refused:");

        #endregion

        #region Настройки

        public static string Language => T("язык", "language");
        public const string RussianName = "русский"; // языки называются на них самих
        public const string EnglishName = "English";
        public static string PhoneLanguage => T("как в телефоне", "same as the phone");
        public static string VideoQuality => T("качество видео", "video quality");
        public static string QualityNote => T("«Авто» подбирает качество по скорости сети и размеру экрана.", "“Auto” follows the network speed and the screen size.");
        public static string TellYouTube => T("рассказывать YouTube, что я смотрю", "tell YouTube what I watch");
        public static string TellYouTubeNote => T("По этому YouTube подбирает главную. С аккаунтом Google это не связано. Если выключить, лента перестанет меняться.",
            "YouTube uses this to choose your home feed. It is not linked to your Google account. Without it the feed stops changing.");
        public static string KeepHistory => T("вести историю на телефоне", "keep history on the phone");
        public static string KeepHistoryNote => T("Нужна, чтобы продолжать видео с того места, где вы остановились.", "Lets videos continue from where you stopped.");
        public static string ResetFeed => T("подобрать главную заново", "start the home feed over");
        public static string ResetFeedAsk => T("YouTube забудет, что вы смотрели в «Стриже», и начнёт подбирать главную с нуля.", "YouTube will forget what you watched in Strizh and start choosing your home feed from scratch.");
        public static string About => T("о приложении", "about the app");
        public static string AboutApp(string version) => IsRussian ? "Версия " + version + ". Неофициальный клиент YouTube для Windows Phone 8.1. С YouTube и Google не связан."
            : "Version " + version + ". An unofficial YouTube client for Windows Phone 8.1. Not affiliated with YouTube or Google.";
        public static string SourceCode => T("исходный код", "source code");
        public static string Privacy => T("конфиденциальность", "privacy policy");
        public static string Yes => T("да", "yes");
        public static string On => T("Вкл.", "On");
        public static string Off => T("Откл.", "Off");

        #endregion
    }
}

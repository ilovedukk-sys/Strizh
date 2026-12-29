using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Golub.Tls;
using Strizh.Google;
using Strizh.YouTube;
using Windows.Storage;
using Windows.System.UserProfile;

namespace Strizh.App
{
    /// <summary>Всё, что в приложении одно: соединения, сеанс YouTube и аккаунт Google.</summary>
    internal static class Services
    {
        private const string CheckedKey = "settingsChecked";

        private static readonly TimeSpan SettingsAge = TimeSpan.FromHours(12);
        private static readonly SecretFile SessionFile = new SecretFile("session");
        private static readonly SecretFile AccountFile = new SecretFile("account");
        private static readonly SecretFile KeyFile = new SecretFile("key");
        private static readonly SecretFile SettingsFile = new SecretFile("clients");
        private static readonly SecretFile LibraryFile = new SecretFile("library");
        private static readonly SecretFile NewsFile = new SecretFile("news");
        private static ClientKey _key; // которым приложение пользуется сейчас
        private static IReadOnlyList<Subscription> _subscriptions;
        private static volatile bool _isChanged;

        /// <summary>Система не знает нынешних сертификатов Google, поэтому все соединения, даже за картинками, идут через Golub.Tls.</summary>
        public static HttpClient Http { get; } = new HttpClient(new TlsHttpHandler(PhoneTls.Platform));

        public static YouTubeClient YouTube { get; private set; }

        /// <summary>null, если приложение собрано без ключа Google и своего не ввели.</summary>
        public static GoogleAccount Google { get; private set; }

        /// <summary>История и «посмотреть позже» на этом телефоне.</summary>
        public static Library Library { get; private set; }

        /// <summary>Новые видео подписок.</summary>
        public static NewsFeed News { get; private set; }

        /// <summary>Язык, на котором YouTube присылает названия и подписи: выбранный в настройках или язык телефона.</summary>
        public static string Language
        {
            get { return Preferences.Language ?? GlobalizationPreferences.Languages[0].Split('-')[0]; }
        }

        public static bool IsSignedIn
        {
            get { return Google != null && Google.IsSignedIn; }
        }

        public static async Task StartAsync()
        {
            if (YouTube != null)
                return;
            ApplyLanguage();
            var session = YouTubeSession.Load(await SessionFile.ReadAsync());
            session.Changed += () => _isChanged = true;
            YouTube = new YouTubeClient(Http, session, Language, GlobalizationPreferences.HomeGeographicRegion, await ReadSettingsAsync());
            var ownKey = ClientKey.Load(await KeyFile.ReadAsync());
            HasOwnKey = ownKey != null;
            _key = ownKey ?? BuiltInKey;
            if (_key != null)
                Google = new GoogleAccount(Http, _key, await AccountFile.ReadAsync());
            Library = Library.Load(await LibraryFile.ReadAsync());
            News = new NewsFeed(Http, await NewsFile.ReadAsync());
            var ignored = RefreshSettingsAsync(false); // запуск этого не ждёт
        }

        /// <summary>Применяет язык из настроек. Открытые страницы после этого надо создать заново.</summary>
        public static void ApplyLanguage()
        {
            Texts.IsRussian = Language == "ru";
            if (YouTube != null)
                YouTube.Language = Language;
        }

        #region Аккаунт Google

        private static ClientKey BuiltInKey
        {
            get { return HasBuiltInKey ? new ClientKey(GoogleKey.Id, GoogleKey.Secret) : null; }
        }

        public static bool HasBuiltInKey
        {
            get { return GoogleKey.Id.Length > 0; }
        }

        public static bool HasOwnKey { get; private set; }

        /// <summary>Проверяет ключ и переходит на него.</summary>
        /// <param name="ownKey">null — вернуться к встроенному.</param>
        /// <exception cref="GoogleException">Ключ не годится. Прежний остаётся.</exception>
        public static async Task UseKeyAsync(ClientKey ownKey)
        {
            if (ownKey != null)
                await new GoogleAccount(Http, ownKey, null).CheckKeyAsync(CancellationToken.None);
            var key = ownKey ?? BuiltInKey;
            // Вход выдан прежнему ключу, и с другим работать не будет. А если поменялся только секрет, он ещё годится.
            if (IsSignedIn && key?.Id != _key.Id)
                await SignOutAsync();
            await KeyFile.WriteAsync(ownKey?.Save());
            HasOwnKey = ownKey != null;
            _key = key;
            Google = key == null ? null : new GoogleAccount(Http, key, Google?.RefreshToken);
        }

        public static async Task SignOutAsync()
        {
            await Google.SignOutAsync(CancellationToken.None);
            await SaveAccountAsync();
            ForgetSubscriptions();
            News.Clear();
            await SaveNewsAsync();
        }

        /// <summary>Сохраняет вход в Google или забывает его после выхода.</summary>
        public static Task SaveAccountAsync()
        {
            return AccountFile.WriteAsync(Google.RefreshToken);
        }

        #endregion

        #region Подписки

        /// <summary>Каналы, на которые подписан пользователь. За запуск у Google они спрашиваются один раз.</summary>
        public static async Task<IReadOnlyList<Subscription>> GetSubscriptionsAsync(bool isFresh)
        {
            if (_subscriptions == null || isFresh)
                _subscriptions = await Google.GetSubscriptionsAsync(CancellationToken.None);
            return _subscriptions;
        }

        /// <summary>Подписка изменилась или из аккаунта вышли.</summary>
        public static void ForgetSubscriptions()
        {
            _subscriptions = null;
        }

        public static async Task SaveNewsAsync()
        {
            if (!News.IsChanged)
                return;
            try
            {
                await NewsFile.WriteAsync(News.Save());
            }
            catch (Exception)
            {
                // Без сохранённого списка он в следующий раз просто загрузится заново.
            }
        }

        #endregion

        #region Настройки клиентов YouTube

        private static async Task<YouTubeSettings> ReadSettingsAsync()
        {
            var text = await SettingsFile.ReadAsync();
            if (text == null)
                return YouTubeSettings.BuiltIn;
            try
            {
                var saved = YouTubeSettings.Parse(text);
                return saved.Revision > YouTubeSettings.BuiltIn.Revision ? saved : YouTubeSettings.BuiltIn;
            }
            catch (FormatException)
            {
                return YouTubeSettings.BuiltIn;
            }
        }

        /// <summary>Берёт свежие настройки с GitHub.</summary>
        /// <param name="isNow">Не дожидаться срока: видео перестали открываться.</param>
        /// <returns>true, если настройки изменились и стоит попробовать ещё раз.</returns>
        public static async Task<bool> RefreshSettingsAsync(bool isNow)
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            var last = values[CheckedKey] as long? ?? 0;
            if (!isNow && DateTime.UtcNow.Ticks - last < SettingsAge.Ticks)
                return false;
            var settings = await YouTubeSettings.DownloadAsync(Http, CancellationToken.None);
            if (settings == null)
                return false;
            values[CheckedKey] = DateTime.UtcNow.Ticks;
            if (settings.Revision <= YouTube.Settings.Revision)
                return false;
            YouTube.Settings = settings;
            try
            {
                await SettingsFile.WriteAsync(settings.Text);
            }
            catch (Exception)
            {
                // До следующего запуска хватит и того, что в памяти.
            }
            return true;
        }

        #endregion

        /// <summary>Сохраняет сеанс и историю, если они изменились. Ошибка записи не повод закрываться.</summary>
        public static async Task SaveAsync()
        {
            if (Library != null && Library.IsChanged)
                try
                {
                    await LibraryFile.WriteAsync(Library.Save());
                }
                catch (Exception)
                {
                    // Сохранится в следующий раз, когда что-нибудь посмотрят.
                }
            if (!_isChanged)
                return;
            _isChanged = false;
            try
            {
                await SessionFile.WriteAsync(YouTube.Session.Save());
            }
            catch (Exception)
            {
                _isChanged = true;
            }
        }
    }
}

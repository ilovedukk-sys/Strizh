using System;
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
        private static readonly SecretFile SettingsFile = new SecretFile("clients");
        private static volatile bool _isChanged;

        /// <summary>Система не знает нынешних сертификатов Google, поэтому все соединения, даже за картинками, идут через Golub.Tls.</summary>
        public static HttpClient Http { get; } = new HttpClient(new TlsHttpHandler(PhoneTls.Platform));

        public static YouTubeClient YouTube { get; private set; }

        /// <summary>null, если приложение собрано без ключа Google.</summary>
        public static GoogleAccount Google { get; private set; }

        /// <summary>Язык телефона, например ru.</summary>
        public static string Language { get; } = GlobalizationPreferences.Languages[0].Split('-')[0];

        public static bool IsSignedIn
        {
            get { return Google != null && Google.IsSignedIn; }
        }

        public static async Task StartAsync()
        {
            if (YouTube != null)
                return;
            var session = YouTubeSession.Load(await SessionFile.ReadAsync());
            session.Changed += () => _isChanged = true;
            YouTube = new YouTubeClient(Http, session, Language, GlobalizationPreferences.HomeGeographicRegion, await ReadSettingsAsync());
            if (GoogleKey.Id.Length > 0)
                Google = new GoogleAccount(Http, GoogleKey.Id, GoogleKey.Secret, await AccountFile.ReadAsync());
            var ignored = RefreshSettingsAsync(false); // запуск этого не ждёт
        }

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

        /// <summary>Сохраняет сеанс, если он изменился. Ошибка записи не повод закрываться: в худшем случае лента начнётся заново.</summary>
        public static async Task SaveAsync()
        {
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

        /// <summary>Сохраняет вход в Google или забывает его после выхода.</summary>
        public static Task SaveAccountAsync()
        {
            return AccountFile.WriteAsync(Google.RefreshToken);
        }
    }
}

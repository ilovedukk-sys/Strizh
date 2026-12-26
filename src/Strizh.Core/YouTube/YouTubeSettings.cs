using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Strizh.YouTube
{
    /// <summary>Клиент YouTube, от имени которого приложение просит ссылки на видео.</summary>
    internal sealed class PlayerClient
    {
        private readonly Dictionary<string, object> _device;

        public PlayerClient(string name, int number, string version, string userAgent, Dictionary<string, object> device)
        {
            Name = name;
            Number = number;
            Version = version;
            UserAgent = userAgent;
            _device = device;
        }

        public string Name { get; }

        public int Number { get; }

        public string Version { get; }

        public string UserAgent { get; }

        public Dictionary<string, object> Describe(string language, string region, string visitor)
        {
            var result = Json.Map("clientName", Name, "clientVersion", Version, "userAgent", UserAgent, "hl", language, "gl", region, "visitorData", visitor);
            foreach (var field in _device)
                result[field.Key] = field.Value;
            return result;
        }
    }

    /// <summary>
    /// Чем приложение представляется YouTube. Годятся только клиенты, которым он отдаёт прямые ссылки на H.264 и AAC без токенов и
    /// JavaScript, а их список меняется. Поэтому он лежит в config/clients.json: одна копия вшита в приложение, более свежая берётся
    /// с GitHub. Адресов в файле нет: куда идут запросы, решает только само приложение.
    /// </summary>
    public sealed class YouTubeSettings
    {
        private const string Address = "https://raw.githubusercontent.com/ilovedukk-sys/Strizh/main/config/clients.json";
        private const int Format = 1;
        private const int MaxLength = 32 * 1024;

        private YouTubeSettings(string text, long revision, string web, List<PlayerClient> clients)
        {
            Revision = revision;
            Text = text;
            WebVersion = web;
            Clients = clients;
        }

        /// <summary>Файл целиком: его приложение и хранит.</summary>
        public string Text { get; }

        /// <summary>Номер правки. После обновления приложения вшитый файл может оказаться новее сохранённого.</summary>
        public long Revision { get; }

        /// <summary>Версия сайта, которой представляются запросы за списками.</summary>
        internal string WebVersion { get; }

        /// <summary>В порядке, в котором их пробовать.</summary>
        internal IReadOnlyList<PlayerClient> Clients { get; }

        /// <summary>Вшитые в приложение.</summary>
        public static YouTubeSettings BuiltIn { get; } = ReadBuiltIn();

        private static YouTubeSettings ReadBuiltIn()
        {
            using (var reader = new StreamReader(typeof(YouTubeSettings).GetTypeInfo().Assembly.GetManifestResourceStream("clients.json")))
                return Parse(reader.ReadToEnd());
        }

        /// <exception cref="FormatException">Файл испорчен или рассчитан на более новое приложение.</exception>
        public static YouTubeSettings Parse(string text)
        {
            if (text == null || text.Length > MaxLength)
                throw Wrong("размер");
            var json = Json.Parse(text);
            if (json["format"].Number != Format)
                throw Wrong("format");
            var clients = new List<PlayerClient>();
            foreach (var item in json["clients"].Items)
            {
                var device = new Dictionary<string, object>();
                foreach (var field in item["device"].Fields)
                    device[Check(field.Key)] = Check(field.Value.Text);
                clients.Add(new PlayerClient(Check(item["name"].Text), (int)item["number"].Number, Check(item["version"].Text), Check(item["userAgent"].Text), device));
            }
            if (clients.Count == 0 || clients.Count > 10)
                throw Wrong("clients");
            return new YouTubeSettings(text, json["revision"].Number, Check(json["web"].Text), clients);
        }

        /// <summary>Загружает свежий файл.</summary>
        /// <returns>null, если его не удалось получить или понять: тогда остаются прежние настройки.</returns>
        public static async Task<YouTubeSettings> DownloadAsync(HttpClient http, CancellationToken cancellation)
        {
            try
            {
                using (var response = await http.GetAsync(Address, cancellation).ConfigureAwait(false))
                    return response.IsSuccessStatusCode ? Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false)) : null;
            }
            catch (Exception e) when (e is HttpRequestException || e is IOException || e is FormatException || e is OperationCanceledException)
            {
                return null;
            }
        }

        // Значения уходят в заголовки запросов: перевод строки в них стал бы чужим заголовком.
        private static string Check(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 300)
                throw Wrong("значение");
            foreach (var letter in value)
                if (letter < ' ' || letter > '~')
                    throw Wrong("значение");
            return value;
        }

        private static FormatException Wrong(string what)
        {
            return new FormatException("Настройки клиентов YouTube не подходят: " + what);
        }
    }
}

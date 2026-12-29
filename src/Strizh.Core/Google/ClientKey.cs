using System;
using System.Text.RegularExpressions;

namespace Strizh.Google
{
    /// <summary>Ключ из Google Cloud, от имени которого приложение просит вход: его номер и секрет.</summary>
    public sealed class ClientKey
    {
        private const string IdPattern = @"[0-9]+(-[0-9a-z]+)?\.apps\.googleusercontent\.com";

        public ClientKey(string id, string secret)
        {
            Id = id;
            Secret = secret;
        }

        public string Id { get; }

        public string Secret { get; }

        /// <summary>
        /// Находит ключ во вставленном тексте: номер и секрет в любом порядке или весь файл JSON, который даёт скачать Google. Набирать
        /// такое на телефоне никто не станет, а копируется оно вместе с лишним.
        /// </summary>
        /// <exception cref="GoogleException">Номера или секрета в тексте нет.</exception>
        public static ClientKey Parse(string text)
        {
            text = text ?? "";
            var id = Regex.Match(text, IdPattern, RegexOptions.IgnoreCase);
            if (!id.Success)
                throw new GoogleException("no_id", Texts.NoKeyId);
            var secret = Regex.Match(text, "GOCSPX-[0-9A-Za-z_-]+").Value;
            if (secret.Length == 0) // у старых ключей секрет без приставки, узнать его можно только по имени
                secret = Regex.Match(text, "\"client_secret\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
            if (secret.Length == 0)
                throw new GoogleException("no_secret", Texts.NoKeySecret);
            return new ClientKey(id.Value.ToLowerInvariant(), secret);
        }

        /// <returns>null, если сохранённого ключа нет или он испорчен.</returns>
        public static ClientKey Load(string saved)
        {
            var parts = (saved ?? "").Split('\n');
            return parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0 ? new ClientKey(parts[0], parts[1]) : null;
        }

        public string Save()
        {
            return Id + "\n" + Secret;
        }
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;

namespace Strizh.YouTube
{
    public enum FeedItemKind
    {
        Video,
        Playlist,
        Channel,
    }

    /// <summary>Строка списка: видео, плейлист или канал.</summary>
    public sealed class FeedItem : INotifyPropertyChanged
    {
        private double _watched;

        public event PropertyChangedEventHandler PropertyChanged;

        public FeedItemKind Kind { get; internal set; }

        public string Id { get; internal set; }

        public string Title { get; internal set; }

        public string Author { get; internal set; }

        public string ChannelId { get; internal set; }

        /// <summary>Просмотры и когда вышло, на языке запроса. У канала — число подписчиков.</summary>
        public string Details { get; internal set; }

        /// <summary>Подпись на картинке: длина «12:05», у эфира — слово вместо неё, у плейлиста — сколько в нём видео.</summary>
        public string Badge { get; internal set; }

        /// <summary>Картинка в JPEG, поэтому телефон покажет её сам.</summary>
        public string Picture { get; internal set; }

        /// <summary>Какая часть уже просмотрена, от 0 до 1.</summary>
        public double Watched
        {
            get { return _watched; }
            set
            {
                if (value == _watched)
                    return;
                _watched = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Watched)));
            }
        }

        /// <summary>Когда вышло, если это известно точно.</summary>
        internal DateTime Published { get; set; }

        internal long Views { get; set; }

        /// <summary>Видео по тому, что известно на его странице.</summary>
        public static FeedItem Create(string id, string title, string author, string channel, string length)
        {
            return new FeedItem { Id = id, Title = title, Author = author, ChannelId = channel, Badge = length, Picture = PictureOf(id) };
        }

        internal FeedItem Copy()
        {
            return Read(Write());
        }

        internal Dictionary<string, object> Write()
        {
            return Json.Map("kind", Kind == FeedItemKind.Video ? null : Kind.ToString(), "id", Id, "title", Title, "author", Author, "channel", ChannelId, "badge", Badge,
                "picture", Picture == PictureOf(Id) ? null : Picture, "published", Published == default(DateTime) ? null : Published.Ticks.ToString(CultureInfo.InvariantCulture),
                "views", Views == 0 ? null : (object)Views);
        }

        /// <returns>null, если это не видео, не канал и не плейлист.</returns>
        internal static FeedItem Read(Json saved)
        {
            return saved["id"].Text == null || saved["title"].Text == null ? null : Read(name => saved[name].Text);
        }

        private static FeedItem Read(Dictionary<string, object> fields)
        {
            return Read(name =>
            {
                object value;
                return fields.TryGetValue(name, out value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
            });
        }

        private static FeedItem Read(Func<string, string> field)
        {
            FeedItemKind kind;
            long published, views;
            Enum.TryParse(field("kind") ?? "", out kind);
            long.TryParse(field("published"), out published);
            long.TryParse(field("views"), out views);
            var id = field("id");
            return new FeedItem
            {
                Kind = kind,
                Id = id,
                Title = field("title"),
                Author = field("author"),
                ChannelId = field("channel"),
                Badge = field("badge"),
                Picture = field("picture") ?? PictureOf(id),
                Published = new DateTime(Math.Max(0, Math.Min(DateTime.MaxValue.Ticks, published)), DateTimeKind.Utc),
                Views = views,
            };
        }

        internal static string PictureOf(string video)
        {
            return "https://i.ytimg.com/vi/" + video + "/mqdefault.jpg";
        }
    }

    /// <summary>Часть списка.</summary>
    public sealed class Feed
    {
        public IReadOnlyList<FeedItem> Items { get; internal set; }

        /// <summary>Чем запросить продолжение; null, если это конец.</summary>
        public string Next { get; internal set; }
    }

    /// <summary>
    /// Достаёт карточки из ответов YouTube. Карточки ищутся во всём ответе, а не по точному месту: сами они меняются редко, а то, во
    /// что они завёрнуты, — часто. Реклама, полки с Shorts и всё незнакомое пропускаются.
    /// </summary>
    internal static class FeedReader
    {
        /// <summary>Поля текста.</summary>
        public const string Text = "(simpleText,runs(text,navigationEndpoint.browseEndpoint.browseId))";

        /// <summary>Поля всех видов продолжения.</summary>
        public const string Next = "continuationItemRenderer(continuationEndpoint.continuationCommand.token,button.buttonRenderer.command.continuationCommand.token),"
            + "continuationItemViewModel.continuationCommand.innertubeCommand.continuationCommand.token";

        /// <summary>Поля карточек: остальное сервер не пришлёт, и ответ станет меньше в десятки раз.</summary>
        public const string Cards = "lockupViewModel(contentId,contentType,contentImage("
            + "thumbnailViewModel(image.sources.url,overlays.thumbnailBottomOverlayViewModel.badges.thumbnailBadgeViewModel.text),"
            + "collectionThumbnailViewModel.primaryThumbnail.thumbnailViewModel(image.sources.url,overlays.thumbnailOverlayBadgeViewModel.thumbnailBadges.thumbnailBadgeViewModel.text)),"
            + "metadata.lockupMetadataViewModel(title.content,metadata.contentMetadataViewModel.metadataRows.metadataParts.text"
            + "(content,commandRuns.onTap.innertubeCommand.browseEndpoint.browseId))),"
            + "videoRenderer(videoId,title" + Text + ",ownerText" + Text + ",lengthText" + Text + ",publishedTimeText" + Text + ",shortViewCountText" + Text + ",viewCountText" + Text + ")";

        public const string ChannelCard = "channelRenderer(channelId,title" + Text + ",videoCountText" + Text + ",thumbnail.thumbnails.url)";

        // Если сервер прислал ответ целиком, в этих местах лежат чужие карточки.
        private static readonly HashSet<string> Skipped = new HashSet<string>
        {
            "adSlotRenderer", "richSectionRenderer", "reelShelfRenderer", "gridShelfViewModel", "engagementPanels", "playerOverlays", "header", "topbar", "sidebar", "chipCloudRenderer",
            "feedFilterChipBarRenderer",
        };

        public static Feed Read(Json answer)
        {
            var items = new List<FeedItem>();
            string next = null;
            Collect(answer, items, new HashSet<string>(), ref next);
            return new Feed { Items = items, Next = next };
        }

        private static void Collect(Json place, List<FeedItem> items, HashSet<string> known, ref string next)
        {
            foreach (var field in place.Fields)
            {
                FeedItem item = null;
                switch (field.Key)
                {
                    case "lockupViewModel":
                        item = ReadCard(field.Value);
                        break;
                    case "videoRenderer":
                        item = ReadOldCard(field.Value);
                        break;
                    case "channelRenderer":
                        item = ReadChannel(field.Value);
                        break;
                    case "continuationItemRenderer":
                    case "continuationItemViewModel":
                        next = field.Value.Find("token").Text ?? next;
                        break;
                    default:
                        if (!Skipped.Contains(field.Key))
                            Collect(field.Value, items, known, ref next);
                        break;
                }
                if (item != null && known.Add(item.Kind + item.Id))
                    items.Add(item);
            }
            foreach (var part in place.Items)
                Collect(part, items, known, ref next);
        }

        private static FeedItem ReadCard(Json card)
        {
            var type = card["contentType"].Text;
            var isVideo = type == "LOCKUP_CONTENT_TYPE_VIDEO";
            var data = card["metadata"]["lockupMetadataViewModel"];
            var item = new FeedItem
            {
                Kind = isVideo ? FeedItemKind.Video : FeedItemKind.Playlist,
                Id = card["contentId"].Text,
                Title = data["title"]["content"].Text,
            };
            if ((!isVideo && type != "LOCKUP_CONTENT_TYPE_PLAYLIST" && type != "LOCKUP_CONTENT_TYPE_SHOW") || item.Id == null || item.Title == null)
                return null; // чего-то нового показать мы не сумеем
            if (item.Id.StartsWith("RD", StringComparison.Ordinal))
                return null; // «джем»: он составляется на ходу, и страницы у него нет
            var picture = card["contentImage"];
            item.Picture = isVideo ? FeedItem.PictureOf(item.Id) : picture.Find("url").Text;
            foreach (var overlay in picture.Find("overlays").Items)
                item.Badge = overlay.Find("text").Text ?? item.Badge;

            // У видео первая строка — канал, вторая — просмотры и дата; на странице самого канала первой строки нет. У плейлиста нужна
            // только первая: дальше идут видео из него и ссылка «Посмотреть весь плейлист».
            var details = new List<string>();
            var rows = data["metadata"]["contentMetadataViewModel"]["metadataRows"].Items;
            for (var i = 0; i < Math.Min(rows.Count, isVideo ? 2 : 1); i++)
                foreach (var part in rows[i]["metadataParts"].Items)
                {
                    var text = part["text"]["content"].Text;
                    if (string.IsNullOrEmpty(text))
                        continue;
                    var link = part.Find("browseId").Text;
                    if (i == 0 && item.Author == null && (isVideo ? rows.Count > 1 : link != null))
                    {
                        item.Author = text;
                        item.ChannelId = link;
                    }
                    else
                        details.Add(text);
                }
            item.Details = string.Join(" · ", details);
            return item;
        }

        private static FeedItem ReadOldCard(Json card)
        {
            var item = new FeedItem
            {
                Id = card["videoId"].Text,
                Title = TextOf(card["title"]),
                Author = TextOf(card["ownerText"]),
                ChannelId = card["ownerText"].Find("browseId").Text,
                Badge = TextOf(card["lengthText"]),
            };
            if (item.Id == null || item.Title == null)
                return null;
            item.Picture = FeedItem.PictureOf(item.Id);
            var views = TextOf(card["shortViewCountText"]) ?? TextOf(card["viewCountText"]);
            var date = TextOf(card["publishedTimeText"]);
            item.Details = views != null && date != null ? views + " · " + date : views ?? date;
            return item;
        }

        private static FeedItem ReadChannel(Json card)
        {
            var id = card["channelId"].Text;
            var title = TextOf(card["title"]);
            return id == null || title == null ? null : new FeedItem
            {
                Kind = FeedItemKind.Channel,
                Id = id,
                ChannelId = id,
                Title = title,
                Details = TextOf(card["videoCountText"]), // так YouTube называет поле с числом подписчиков
                Picture = LastPicture(card["thumbnail"]["thumbnails"]),
            };
        }

        /// <summary>Самая большая из картинок: YouTube перечисляет их по возрастанию.</summary>
        public static string LastPicture(Json pictures)
        {
            var url = pictures[pictures.Items.Count - 1]["url"].Text;
            return url != null && url.StartsWith("//", StringComparison.Ordinal) ? "https:" + url : url;
        }

        public static string TextOf(Json text)
        {
            if (text["simpleText"].Text != null)
                return text["simpleText"].Text;
            var result = "";
            foreach (var run in text["runs"].Items)
                result += run["text"].Text;
            return result.Length == 0 ? null : result;
        }
    }
}

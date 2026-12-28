using System.Collections.Generic;

namespace Strizh.YouTube
{
    /// <summary>Всё, что под видео: описание, канал и похожие.</summary>
    public sealed class VideoPage
    {
        internal const string Mask = "contents.twoColumnWatchNextResults(results.results.contents("
            + "videoPrimaryInfoRenderer(title" + FeedReader.Text + ",viewCount.videoViewCountRenderer.viewCount" + FeedReader.Text + ",dateText" + FeedReader.Text
            + ",videoActions.menuRenderer.topLevelButtons.segmentedLikeDislikeButtonViewModel(likeCountEntity.likeCountIfIndifferent.content,"
            + "likeButtonViewModel.likeButtonViewModel.toggleButtonViewModel.toggleButtonViewModel.defaultButtonViewModel.buttonViewModel.title)),"
            + "videoSecondaryInfoRenderer(owner.videoOwnerRenderer(title" + FeedReader.Text + ",subscriberCountText" + FeedReader.Text + ",thumbnail.thumbnails.url),attributedDescription.content),"
            + "itemSectionRenderer(sectionIdentifier,contents(" + FeedReader.Next + "))),secondaryResults.secondaryResults.results(" + FeedReader.Cards + "," + FeedReader.Next + "))";

        public string Title { get; private set; }

        public string Views { get; private set; }

        public string Date { get; private set; }

        /// <summary>null, если автор их скрыл.</summary>
        public string Likes { get; private set; }

        public string Description { get; private set; }

        public string ChannelId { get; private set; }

        public string ChannelTitle { get; private set; }

        public string ChannelPicture { get; private set; }

        public string Subscribers { get; private set; }

        public Feed Related { get; private set; }

        /// <summary>Чем запросить комментарии; null, если они отключены.</summary>
        public string Comments { get; private set; }

        internal static VideoPage Read(Json answer)
        {
            var page = answer["contents"]["twoColumnWatchNextResults"];
            var main = page["results"];
            var about = main.Find("videoPrimaryInfoRenderer");
            var more = main.Find("videoSecondaryInfoRenderer");
            var owner = more["owner"]["videoOwnerRenderer"];
            var result = new VideoPage
            {
                Title = FeedReader.TextOf(about["title"]) ?? "",
                Views = FeedReader.TextOf(about["viewCount"]["videoViewCountRenderer"]["viewCount"]),
                Date = FeedReader.TextOf(about["dateText"]),
                Likes = ReadLikes(about["videoActions"]),
                Description = more["attributedDescription"]["content"].Text ?? "",
                ChannelId = owner["title"].Find("browseId").Text,
                ChannelTitle = FeedReader.TextOf(owner["title"]) ?? "",
                ChannelPicture = FeedReader.LastPicture(owner["thumbnail"]["thumbnails"]),
                Subscribers = FeedReader.TextOf(owner["subscriberCountText"]),
                Related = FeedReader.Read(page["secondaryResults"]),
            };
            foreach (var section in main["results"]["contents"].Items)
                if (section["itemSectionRenderer"]["sectionIdentifier"].Text == "comment-item-section")
                    result.Comments = section.Find("token").Text;
            return result;
        }

        // Число то лежит отдельно, то есть только в надписи на кнопке. Если автор его скрыл, на кнопке написано «Нравится».
        private static string ReadLikes(Json actions)
        {
            var count = actions.Find("likeCountIfIndifferent")["content"].Text ?? actions.Find("likeButtonViewModel").Find("title").Text ?? "";
            foreach (var letter in count)
                if (letter >= '0' && letter <= '9')
                    return count;
            return null;
        }
    }

    /// <summary>Канал или плейлист: заголовок и список.</summary>
    public sealed class ListPage
    {
        internal const string Mask = "header(playlistHeaderRenderer(title" + FeedReader.Text + ",numVideosText" + FeedReader.Text + ",viewCountText" + FeedReader.Text
            + "),pageHeaderRenderer(pageTitle,content.pageHeaderViewModel("
            + "image.decoratedAvatarViewModel.avatar.avatarViewModel.image.sources.url,metadata.contentMetadataViewModel.metadataRows.metadataParts.text.content,"
            + "description.descriptionPreviewViewModel.description.content))),alerts.alertRenderer.text" + FeedReader.Text
            + ",contents.twoColumnBrowseResultsRenderer.tabs.tabRenderer.content(richGridRenderer.contents(richItemRenderer.content(" + FeedReader.Cards + ")," + FeedReader.Next + "),"
            + "sectionListRenderer.contents(itemSectionRenderer.contents(" + FeedReader.Cards + ",gridRenderer.items(" + FeedReader.Cards + "," + FeedReader.Next + ")," + FeedReader.Next + "),"
            + FeedReader.Next + "))";

        public string Title { get; private set; }

        /// <summary>Подписчики и число видео.</summary>
        public string Details { get; private set; }

        public string Description { get; private set; }

        public string Picture { get; private set; }

        public Feed Items { get; private set; }

        /// <exception cref="YouTubeException">Такого канала или плейлиста нет.</exception>
        internal static ListPage Read(Json answer)
        {
            var items = FeedReader.Read(answer["contents"]);
            var old = answer["header"]["playlistHeaderRenderer"]; // так до сих пор выглядит список всех видео канала
            if (old.Exists)
                return new ListPage
                {
                    Title = FeedReader.TextOf(old["title"]) ?? "",
                    Details = FeedReader.TextOf(old["numVideosText"]) + " · " + FeedReader.TextOf(old["viewCountText"]),
                    Description = "",
                    Items = items,
                };
            var header = answer["header"]["pageHeaderRenderer"];
            if (!header.Exists && items.Items.Count == 0)
                throw new YouTubeException(FeedReader.TextOf(answer["alerts"].Find("text")) ?? "YouTube не показал эту страницу");
            var details = new List<string>();
            foreach (var row in header["content"]["pageHeaderViewModel"]["metadata"]["contentMetadataViewModel"]["metadataRows"].Items)
                foreach (var part in row["metadataParts"].Items)
                    if (!string.IsNullOrEmpty(part["text"]["content"].Text))
                        details.Add(part["text"]["content"].Text);
            var view = header["content"]["pageHeaderViewModel"];
            return new ListPage
            {
                Title = header["pageTitle"].Text ?? "",
                Details = string.Join(" · ", details),
                Description = view["description"].Find("content").Text ?? "",
                Picture = FeedReader.LastPicture(view["image"].Find("sources")),
                Items = items,
            };
        }
    }

    public sealed class Comment
    {
        public string Author { get; internal set; }

        public string Picture { get; internal set; }

        public string Text { get; internal set; }

        public string Date { get; internal set; }

        /// <summary>null, если отметок нет.</summary>
        public string Likes { get; internal set; }

        /// <summary>Написал автор видео.</summary>
        public bool IsCreator { get; internal set; }

        /// <summary>Сколько ответов; null, если их нет.</summary>
        public string ReplyCount { get; internal set; }

        /// <summary>Чем запросить ответы.</summary>
        public string Replies { get; internal set; }
    }

    /// <summary>Часть комментариев или ответов на один из них.</summary>
    public sealed class CommentPage
    {
        private const string Items = "(commentThreadRenderer(commentViewModel.commentViewModel.commentKey,replies.commentRepliesRenderer(contents(" + FeedReader.Next + "),subThreads("
            + FeedReader.Next + "))),commentViewModel.commentKey,commentsHeaderRenderer.countText" + FeedReader.Text + "," + FeedReader.Next + ")";

        internal const string Mask = "onResponseReceivedEndpoints(reloadContinuationItemsCommand.continuationItems" + Items + ",appendContinuationItemsAction.continuationItems" + Items + "),"
            + "frameworkUpdates.entityBatchUpdate.mutations.payload.commentEntityPayload(key,properties(content.content,publishedTime),author(displayName,avatarThumbnailUrl,isCreator),"
            + "toolbar(likeCountNotliked,replyCount))";

        /// <summary>«2 464 222 комментария»; есть только в первой части.</summary>
        public string Count { get; private set; }

        public IReadOnlyList<Comment> Comments { get; private set; }

        public string Next { get; private set; }

        // Порядок и вложенность — в одном месте ответа, сами комментарии — в другом; связывает их ключ.
        internal static CommentPage Read(Json answer)
        {
            var known = new Dictionary<string, Json>();
            foreach (var mutation in answer["frameworkUpdates"]["entityBatchUpdate"]["mutations"].Items)
            {
                var comment = mutation["payload"]["commentEntityPayload"];
                if (comment["key"].Text != null)
                    known[comment["key"].Text] = comment;
            }
            var result = new CommentPage();
            var comments = new List<Comment>();
            foreach (var endpoint in answer["onResponseReceivedEndpoints"].Items)
                foreach (var item in endpoint.Find("continuationItems").Items)
                {
                    result.Count = FeedReader.TextOf(item["commentsHeaderRenderer"]["countText"]) ?? result.Count;
                    if (item["continuationItemRenderer"].Exists)
                        result.Next = item.Find("token").Text;
                    var key = item.Find("commentKey").Text;
                    Json data;
                    if (key != null && known.TryGetValue(key, out data))
                        comments.Add(Create(data, item["commentThreadRenderer"]["replies"].Find("token").Text));
                }
            result.Comments = comments;
            return result;
        }

        private static Comment Create(Json data, string replies)
        {
            return new Comment
            {
                Author = data["author"]["displayName"].Text ?? "",
                Picture = data["author"]["avatarThumbnailUrl"].Text,
                Text = data["properties"]["content"]["content"].Text ?? "",
                Date = data["properties"]["publishedTime"].Text,
                Likes = Clean(data["toolbar"]["likeCountNotliked"].Text),
                IsCreator = data["author"]["isCreator"].IsTrue,
                ReplyCount = replies == null ? null : Clean(data["toolbar"]["replyCount"].Text),
                Replies = replies,
            };
        }

        // Вместо нуля YouTube присылает пустоту, пробел или сам ноль.
        private static string Clean(string count)
        {
            return string.IsNullOrWhiteSpace(count) || count == "0" ? null : count.Trim();
        }
    }
}

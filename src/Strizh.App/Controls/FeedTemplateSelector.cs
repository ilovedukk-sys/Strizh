using Strizh.YouTube;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Strizh.App
{
    /// <summary>Канал в списке выглядит иначе, чем видео и плейлисты.</summary>
    public sealed class FeedTemplateSelector : DataTemplateSelector
    {
        public DataTemplate Card { get; set; }

        public DataTemplate Channel { get; set; }

        protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
        {
            return (item as FeedItem)?.Kind == FeedItemKind.Channel ? Channel : Card;
        }
    }
}

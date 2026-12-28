using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Strizh.YouTube;
using Windows.Foundation;
using Windows.UI.Xaml.Data;

namespace Strizh.App
{
    /// <summary>Список, который сам догружается при прокрутке.</summary>
    internal sealed class FeedList : ObservableCollection<FeedItem>, ISupportIncrementalLoading
    {
        private readonly HashSet<string> _known = new HashSet<string>();
        private readonly Func<string, Task<Feed>> _load;
        private string _next;
        private bool _isLoading;

        /// <param name="first">Уже загруженная первая часть.</param>
        /// <param name="load">Загружает продолжение.</param>
        public FeedList(Feed first, Func<string, Task<Feed>> load)
        {
            _load = load;
            Add(first);
        }

        public bool HasMoreItems
        {
            get { return _next != null; }
        }

        public IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count)
        {
            return AsyncInfo.Run(async cancellation => new LoadMoreItemsResult { Count = await LoadAsync() });
        }

        private async Task<uint> LoadAsync()
        {
            if (_isLoading || _next == null)
                return 0;
            _isLoading = true;
            try
            {
                return Add(await _load(_next));
            }
            catch (Exception)
            {
                _next = null; // без связи список просто кончается: обновить его можно кнопкой
                return 0;
            }
            finally
            {
                _isLoading = false;
            }
        }

        private uint Add(Feed feed)
        {
            var count = 0u;
            foreach (var item in feed.Items)
                if (_known.Add(item.Kind + item.Id))
                {
                    item.Watched = Services.Library.ShareOf(item.Id);
                    Add(item);
                    count++;
                }
            _next = feed.Items.Count == 0 ? null : feed.Next;
            return count;
        }
    }
}

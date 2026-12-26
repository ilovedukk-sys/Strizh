using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Strizh.YouTube;
using Windows.Foundation;
using Windows.UI.Xaml.Data;

namespace Strizh.App
{
    /// <summary>Комментарий на экране вместе с ответами, которые открываются по нажатию.</summary>
    public sealed class CommentRow : INotifyPropertyChanged
    {
        private readonly ObservableCollection<CommentRow> _answers = new ObservableCollection<CommentRow>();
        private readonly string _count;
        private string _next;
        private bool _isLoading;

        internal CommentRow(Comment comment)
        {
            Author = comment.IsCreator ? comment.Author + " · автор" : comment.Author;
            Picture = comment.Picture;
            Text = comment.Text;
            Details = comment.Date + (comment.Likes == null ? "" : " · нравится: " + comment.Likes);
            _count = comment.ReplyCount;
            _next = comment.Replies;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public string Author { get; }

        public string Picture { get; }

        public string Text { get; }

        public string Details { get; }

        public object Answers
        {
            get { return _answers; }
        }

        /// <summary>Подпись под комментарием; пустая, если загружать больше нечего.</summary>
        public string More
        {
            get { return _isLoading ? "загрузка…" : _next == null ? "" : _answers.Count > 0 ? "ещё ответы" : "ответы" + (_count == null ? "" : ": " + _count); }
        }

        internal async Task LoadAnswersAsync()
        {
            if (_isLoading || _next == null)
                return;
            _isLoading = true;
            Refresh();
            try
            {
                var page = await Services.YouTube.GetCommentsAsync(_next, CancellationToken.None);
                foreach (var comment in page.Comments)
                    _answers.Add(new CommentRow(comment));
                _next = page.Next;
            }
            catch (Exception)
            {
                // Подпись останется: можно нажать ещё раз.
            }
            _isLoading = false;
            Refresh();
        }

        private void Refresh()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(More)));
        }
    }

    /// <summary>Комментарии, которые догружаются при прокрутке.</summary>
    internal sealed class CommentList : ObservableCollection<CommentRow>, ISupportIncrementalLoading
    {
        private string _next;
        private bool _isLoading;

        public CommentList(CommentPage first)
        {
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
                var page = await Services.YouTube.GetCommentsAsync(_next, CancellationToken.None);
                Add(page);
                return (uint)page.Comments.Count;
            }
            catch (Exception)
            {
                _next = null;
                return 0;
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void Add(CommentPage page)
        {
            foreach (var comment in page.Comments)
                Add(new CommentRow(comment));
            _next = page.Comments.Count == 0 ? null : page.Next;
        }
    }
}

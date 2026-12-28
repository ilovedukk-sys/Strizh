using System;
using System.Collections.ObjectModel;
using Strizh.YouTube;
using Windows.Graphics.Display;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Strizh.App
{
    /// <summary>Списки, которые хранятся на телефоне: история или «посмотреть позже».</summary>
    public sealed partial class LibraryPage : Page
    {
        private bool _isHistory;
        private ObservableCollection<FeedItem> _items;

        public LibraryPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait;
            _isHistory = (bool)e.Parameter;
            TitleText.Text = _isHistory ? Texts.History : Texts.Later;
            _items = new ObservableCollection<FeedItem>(_isHistory ? Services.Library.GetHistory(DateTime.UtcNow) : Services.Library.GetLater());
            VideoList.ItemsSource = _items;
            ShowEmpty();
        }

        private void ShowEmpty()
        {
            Note.Text = _items.Count == 0 ? Texts.NothingHere : "";
        }

        private void OnItemClicked(object sender, ItemClickEventArgs e)
        {
            Navigation.Open(Frame, (FeedItem)e.ClickedItem);
        }

        private void OnItemHeld(object sender, HoldingRoutedEventArgs e)
        {
            Navigation.ShowMenu(Frame, e, _isHistory ? Texts.RemoveFromHistory : Texts.RemoveFromLater, Remove);
        }

        private async void Remove(FeedItem item)
        {
            if (_isHistory)
                Services.Library.Forget(item.Id);
            else
                Services.Library.SetLater(item, false);
            _items.Remove(item);
            ShowEmpty();
            await Services.SaveAsync();
        }
    }
}

using System;
using System.Threading;
using Windows.ApplicationModel;
using Windows.Graphics.Display;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Strizh.App
{
    public sealed partial class SettingsPage : Page
    {
        private static readonly string[] Languages = { null, "ru", "en" };
        private static readonly int[] Qualities = { 0, 360, 480, 720 };

        // Пока страница заполняется, списки и переключатели тоже сообщают об изменениях, но это ещё не выбор человека.
        private readonly bool _isReady;

        public SettingsPage()
        {
            InitializeComponent();
            TitleText.Text = Texts.Settings;
            LanguageText.Text = Texts.Language;
            LanguageBox.ItemsSource = new[] { Texts.PhoneLanguage, Texts.RussianName, Texts.EnglishName };
            LanguageBox.SelectedIndex = Math.Max(0, Array.IndexOf(Languages, Preferences.Language));
            QualityText.Text = Texts.VideoQuality;
            QualityBox.ItemsSource = new[] { Texts.Auto, "360p", "480p", "720p" };
            QualityBox.SelectedIndex = Math.Max(0, Array.IndexOf(Qualities, Preferences.Quality));
            QualityNote.Text = Texts.QualityNote;
            ViewsText.Text = Texts.TellYouTube;
            ViewsSwitch.OnContent = HistorySwitch.OnContent = Texts.On; // свои подписи у них на языке телефона
            ViewsSwitch.OffContent = HistorySwitch.OffContent = Texts.Off;
            ViewsSwitch.IsOn = Preferences.SendsViews;
            ViewsNote.Text = Texts.TellYouTubeNote;
            ResetButton.Content = Texts.ResetFeed;
            HistoryText.Text = Texts.KeepHistory;
            HistorySwitch.IsOn = Preferences.KeepsHistory;
            HistoryNote.Text = Texts.KeepHistoryNote;
            ClearButton.Content = Texts.ClearHistory;
            SignOutButton.Content = Texts.SignOut;
            SignOutButton.Visibility = Services.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;
            AboutTitle.Text = Texts.About;
            var version = Package.Current.Id.Version;
            AboutText.Text = Texts.AboutApp(version.Major + "." + version.Minor + "." + version.Build + "." + version.Revision);
            SourceLink.Content = Texts.SourceCode;
            PrivacyLink.Content = Texts.Privacy;
            _isReady = true;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait;
        }

        private async void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
        {
            // Сообщение может прийти и без выбора, а приложение от него открывается заново.
            if (!_isReady || LanguageBox.SelectedIndex < 0 || Languages[LanguageBox.SelectedIndex] == Preferences.Language)
                return;
            Preferences.Language = Languages[LanguageBox.SelectedIndex];
            Services.ApplyLanguage();
            // Не прямо сейчас: список ещё закрывается, и убирать страницу из-под него нельзя.
            await Dispatcher.RunAsync(CoreDispatcherPriority.Low, App.ShowStart);
        }

        private void OnQualityChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isReady && QualityBox.SelectedIndex >= 0)
                Preferences.Quality = Qualities[QualityBox.SelectedIndex];
        }

        private void OnViewsToggled(object sender, RoutedEventArgs e)
        {
            if (_isReady)
                Preferences.SendsViews = ViewsSwitch.IsOn;
        }

        private void OnHistoryToggled(object sender, RoutedEventArgs e)
        {
            if (_isReady)
                Preferences.KeepsHistory = HistorySwitch.IsOn;
        }

        private async void OnResetClicked(object sender, RoutedEventArgs e)
        {
            if (!await Navigation.AskAsync(Texts.ResetFeedAsk))
                return;
            Services.YouTube.Session.Reset();
            await Services.SaveAsync();
            App.ShowStart();
        }

        private async void OnClearClicked(object sender, RoutedEventArgs e)
        {
            if (!await Navigation.AskAsync(Texts.ClearHistoryAsk))
                return;
            Services.Library.ClearHistory();
            await Services.SaveAsync();
        }

        private async void OnSignOutClicked(object sender, RoutedEventArgs e)
        {
            SignOutButton.IsEnabled = false;
            await Services.Google.SignOutAsync(CancellationToken.None);
            await Services.SaveAccountAsync();
            Services.ForgetSubscriptions();
            Services.News.Clear();
            await Services.SaveNewsAsync();
            App.ShowStart();
        }
    }
}

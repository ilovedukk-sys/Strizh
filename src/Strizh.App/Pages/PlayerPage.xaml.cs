using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Strizh.Media;
using Strizh.YouTube;
using Windows.ApplicationModel;
using Windows.Devices.Sensors;
using Windows.Globalization;
using Windows.Graphics.Display;
using Windows.System;
using Windows.System.Display;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace Strizh.App
{
    /// <summary>Показывает видео. То, что под ним, — в PlayerPage.About.cs.</summary>
    public sealed partial class PlayerPage : Page, IBackHandler
    {
        private const DisplayOrientations Lying = DisplayOrientations.Landscape | DisplayOrientations.LandscapeFlipped;

        private static readonly TimeSpan ControlsShown = TimeSpan.FromSeconds(4);
        private static readonly TimeSpan Jump = TimeSpan.FromSeconds(10);

        // Пока палец ведёт ползунок, место меняется десятки раз в секунду. Перематывать стоит, когда он остановился.
        private static readonly TimeSpan SeekDelay = TimeSpan.FromMilliseconds(400);

        // Столько ждём, что видео пойдёт с нового места, прежде чем считать, что телефон так не умеет.
        private static readonly TimeSpan SeekLimit = TimeSpan.FromSeconds(10);

        // Если телефон внезапно закроет приложение, забудется не больше этого.
        private static readonly TimeSpan RememberPeriod = TimeSpan.FromMinutes(1);

        private static readonly TimeSpan Slack = TimeSpan.FromSeconds(1.5);

        // Одну заминку простим, но если загрузка не успевает столько времени подряд, качество пора снизить.
        private static readonly TimeSpan StarveLimit = TimeSpan.FromSeconds(3);

        private static readonly SpeedMeter Network = new SpeedMeter(Preferences.Speed);

        // Вид потока, который подошёл, остаётся и для следующих видео.
        private static PlayerMode _mode;
        private static bool _isExact = true;
        private static string _refusals = ""; // какие виды потока телефон не принял и почему

        private readonly DisplayRequest _display = new DisplayRequest();
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer _seeking = new DispatcherTimer { Interval = SeekDelay };
        private readonly DispatcherTimer _captionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        private readonly CancellationTokenSource _closed = new CancellationTokenSource();
        private readonly Measurements _measurements = new Measurements();
        private readonly SimpleOrientationSensor _sensor = SimpleOrientationSensor.GetDefault(); // null, если датчика нет
        private FeedItem _item;
        private string _id;
        private Video _video;
        private VideoStreams _streams;
        private PlayerSource _source;
        private WatchReporter _reporter;
        private Captions _captions;
        private Exception _error;
        private TimeSpan _position; // последнее известное место: после ошибки проигрыватель его забывает
        private TimeSpan _start; // откуда начать, когда видео откроется
        private DateTime? _soughtAt; // когда попросили перемотать; null, если видео уже идёт с нового места
        private DateTime _touched;
        private DateTime _remembered;
        private int _side; // нынешнее качество
        private int _opening;
        private bool _isMovingLine;
        private bool _isEnded;
        private bool _startsPaused;
        private bool _isFullScreenForced;
        private bool _isWide;

        public PlayerPage()
        {
            InitializeComponent();
            _timer.Tick += OnTick;
            _seeking.Tick += OnSeek;
            _captionTimer.Tick += OnCaptionTick;
            ShowTexts();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _item = (FeedItem)e.Parameter;
            _id = _item.Id;
            TitleText.Text = _item.Title ?? "";
            LaterButton.IsChecked = Services.Library.IsLater(_id);
            Rotate(DisplayOrientations.Portrait | Lying);
            _display.RequestActive(); // иначе экран погаснет посреди видео
            _touched = DateTime.UtcNow;
            _timer.Start();
            Panel.SelectionChanged += OnPanelChanged;
            Application.Current.Suspending += OnSuspending;
            Application.Current.Resuming += OnResuming;
            if (_sensor != null)
                _sensor.OrientationChanged += OnPhoneTurned;
            ShowQuality();
            await Task.WhenAll(OpenAsync(Services.Library.PositionOf(_id)), LoadPageAsync()); // продолжает с того места, где остановились
        }

        protected override async void OnNavigatedFrom(NavigationEventArgs e)
        {
            Application.Current.Suspending -= OnSuspending;
            Application.Current.Resuming -= OnResuming;
            if (_sensor != null)
                _sensor.OrientationChanged -= OnPhoneTurned;
            _closed.Cancel();
            _timer.Stop();
            _seeking.Stop();
            _captionTimer.Stop();
            Remember();
            Close();
            _display.RequestRelease();
            Preferences.Speed = Network.Speed;
            await Services.SaveAsync();
            await StatusBar.GetForCurrentView().ShowAsync();
            if (_reporter != null)
                await _reporter.FinishAsync();
        }

        #region Открытие

        /// <summary>Открывает видео заново: в первый раз, в другом качестве, после ошибки или возвращения в приложение.</summary>
        private async Task OpenAsync(TimeSpan start)
        {
            var opening = ++_opening;
            Close();
            _error = null;
            _isEnded = false;
            _soughtAt = null;
            _position = _start = start;
            ErrorPanel.Visibility = Visibility.Collapsed;
            Ring.IsActive = true;
            _measurements.Open();
            VideoStreams streams = null;
            try
            {
                if (_video == null)
                {
                    _video = await FindAsync();
                    _measurements.Answered();
                    _reporter = Preferences.SendsViews ? new WatchReporter(Services.YouTube, _video) : null;
                    TitleText.Text = _video.Title;
                    var ignored = LoadCaptionsAsync(Preferences.CaptionLanguage);
                }
                if (Preferences.Quality != 0)
                    _side = Preferences.Quality;
                else if (_side == 0)
                    _side = Quality.Choose(_video, Network.Speed, Preferences.ScreenSide);
                streams = new VideoStreams(Services.Http, Services.YouTube, _video, _side, Network);
                await streams.OpenAsync(_closed.Token);
                if (opening != _opening || _closed.IsCancellationRequested)
                {
                    streams.Dispose(); // пока открывалось, выбрали другое качество или ушли
                    return;
                }
                _streams = streams;
                _source = new PlayerSource(streams, _mode) { IsExact = _isExact };
                _source.Failed += OnSourceFailed;
                _isMovingLine = true; // новая длина может подвинуть ползунок, но это не перемотка
                Line.Maximum = Math.Max(1, streams.Length.TotalSeconds);
                BufferBar.Maximum = Line.Maximum;
                Line.Value = start.TotalSeconds;
                _isMovingLine = false;
                Player.SetMediaStreamSource(_source.Source);
            }
            catch (Exception e)
            {
                streams?.Dispose();
                if (opening == _opening && !_closed.IsCancellationRequested)
                    ShowError(e);
            }
        }

        /// <summary>Записывает в историю, докуда досмотрено.</summary>
        private void Remember()
        {
            _remembered = DateTime.UtcNow;
            if (Preferences.KeepsHistory && _streams != null && _position > TimeSpan.Zero)
                Services.Library.Watch(Describe(), _position, _streams.Length, _remembered);
        }

        private async Task<Video> FindAsync()
        {
            try
            {
                return await Services.YouTube.OpenAsync(_id, null, _closed.Token);
            }
            catch (YouTubeException)
            {
                // Может быть, YouTube закрыл прежних клиентов, а в репозитории уже лежат новые.
                if (!await Services.RefreshSettingsAsync(true))
                    throw;
            }
            return await Services.YouTube.OpenAsync(_id, null, _closed.Token);
        }

        private void Close()
        {
            Player.Stop();
            Player.ClearValue(MediaElement.SourceProperty);
            _source?.Dispose();
            _source = null;
            _streams = null;
        }

        private void OnOpened(object sender, RoutedEventArgs e)
        {
            _measurements.Opened();
            if (_start > TimeSpan.Zero)
                Seek(_start);
            _start = TimeSpan.Zero;
            if (_startsPaused)
                Player.Pause();
            _startsPaused = false;
        }

        // Приходит из фонового потока.
        private async void OnSourceFailed(Exception error)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => _error = _error ?? error);
        }

        private async void OnFailed(object sender, ExceptionRoutedEventArgs e)
        {
            if (_streams == null)
                return;
            await Task.Delay(100); // причина от загрузчика идёт сюда через очередь и может прийти чуть позже
            // Проигрыватель не открыл видео, хотя загрузка шла нормально: значит, ему не подошёл вид потока.
            if (_error == null && !_measurements.IsOpened)
            {
                _refusals += "\n" + _mode + ": " + e.ErrorMessage;
                if (_mode != PlayerMode.SoundOnly)
                {
                    _mode++;
                    await OpenAsync(_position);
                    return;
                }
                _mode = PlayerMode.Normal;
            }
            ShowError(_error ?? new Exception(Texts.PhonePlayer(e.ErrorMessage)));
        }

        private void ShowError(Exception e)
        {
            Ring.IsActive = false;
            ErrorText.Text = Navigation.Explain(e) + "\n" + Texts.TapToRetry;
            ErrorPanel.Visibility = Visibility.Visible;
            _error = e;
        }

        // Свёрнутое приложение система замораживает, и соединения с проигрывателем этого не переживают.
        private void OnSuspending(object sender, SuspendingEventArgs e)
        {
            _startsPaused = _isEnded || Player.CurrentState == MediaElementState.Paused; // досмотренное само заново не пойдёт
            Preferences.Speed = Network.Speed;
            Remember();
            Close();
        }

        private async void OnResuming(object sender, object e)
        {
            if (_error == null)
                await OpenAsync(_isEnded ? TimeSpan.Zero : _position);
        }

        #endregion

        #region Перемотка

        private void Seek(TimeSpan position)
        {
            if (_source == null)
                return;
            _isEnded = false;
            _measurements.Seek();
            _source.IsExact = _isExact;
            _soughtAt = DateTime.UtcNow;
            Player.Position = _position = position;
        }

        /// <summary>Ждёт, что после перемотки видео действительно пошло. Если нет, хотя всё загружено, перематывает грубее.</summary>
        private void CheckSeek()
        {
            var time = DateTime.UtcNow - _soughtAt.Value;
            var shown = Player.Position;
            // Первое время проигрыватель ещё называет прежнее место. Новое отличить просто: уйти от него дальше, чем прошло времени,
            // видео не могло. Грубая перемотка начинает раньше, с опорного кадра.
            var from = _isExact ? _position : _position - SeekLimit;
            if (Player.CurrentState == MediaElementState.Playing && shown > from && shown < _position + time + Slack)
            {
                _soughtAt = null;
                _measurements.Sought(time);
            }
            else if (Player.CurrentState == MediaElementState.Paused)
                _soughtAt = null; // на паузе видео и не должно идти
            else if (time > SeekLimit && _source.Waiting == TimeSpan.Zero)
            {
                _soughtAt = null;
                if (!_isExact)
                    return;
                _isExact = false;
                Seek(_position);
            }
        }

        private void JumpBy(TimeSpan time)
        {
            if (_streams == null)
                return;
            _touched = DateTime.UtcNow;
            // Не от места видео, а от ползунка: тогда три нажатия подряд — это полминуты.
            Line.Value = Math.Max(0, Math.Min(Line.Maximum, Line.Value + time.TotalSeconds));
        }

        private void OnBackClicked(object sender, RoutedEventArgs e)
        {
            JumpBy(-Jump);
        }

        private void OnForwardClicked(object sender, RoutedEventArgs e)
        {
            JumpBy(Jump);
        }

        private void OnLineMoved(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_isMovingLine)
                return; // это не палец, а само видео
            _touched = DateTime.UtcNow;
            ShowTime();
            _seeking.Stop();
            _seeking.Start();
        }

        private async void OnSeek(object sender, object e)
        {
            _seeking.Stop();
            var place = TimeSpan.FromSeconds(Line.Value);
            if (_isEnded && _streams != null)
                await OpenAsync(place); // досмотренное видео проигрыватель перематывать не хочет
            else
                Seek(place);
        }

        #endregion

        #region Управление

        private async void OnPictureTapped(object sender, TappedRoutedEventArgs e)
        {
            if (ErrorPanel.Visibility == Visibility.Visible)
            {
                _video = _error is YouTubeException ? null : _video;
                await OpenAsync(_position);
                return;
            }
            if (_isWide)
                ShowControls(Controls.Visibility == Visibility.Collapsed);
        }

        /// <summary>Двойное нажатие слева и справа перематывает, а посередине открывает на весь экран.</summary>
        private void OnPictureDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            var place = e.GetPosition(Picture).X / Picture.ActualWidth;
            ShowControls(true);
            if (ErrorPanel.Visibility == Visibility.Visible)
                return;
            if (place < 0.35)
                JumpBy(-Jump);
            else if (place > 0.65)
                JumpBy(Jump);
            else
                ToggleFullScreen();
        }

        private void ShowControls(bool isShown)
        {
            _touched = DateTime.UtcNow;
            Controls.Visibility = isShown ? Visibility.Visible : Visibility.Collapsed;
            PlaceCaptions();
        }

        private void OnControlsTapped(object sender, TappedRoutedEventArgs e)
        {
            _touched = DateTime.UtcNow;
        }

        private async void OnPlayClicked(object sender, RoutedEventArgs e)
        {
            _touched = DateTime.UtcNow;
            if (_isEnded)
                await OpenAsync(TimeSpan.Zero);
            else if (Player.CurrentState == MediaElementState.Playing || Player.CurrentState == MediaElementState.Buffering)
                Player.Pause();
            else
                Player.Play();
        }

        private void OnEnded(object sender, RoutedEventArgs e)
        {
            _isEnded = true;
            _soughtAt = null;
            _position = TimeSpan.FromSeconds(Line.Maximum);
            Remember();
            _measurements.Stop();
            PlayIcon.Symbol = Symbol.Refresh;
            ShowControls(true);
        }

        private void OnStateChanged(object sender, RoutedEventArgs e)
        {
            var state = Player.CurrentState;
            _measurements.Change(state);
            Ring.IsActive = _error == null && (state == MediaElementState.Buffering || state == MediaElementState.Opening);
            if (!_isEnded)
                PlayIcon.Symbol = state == MediaElementState.Playing || state == MediaElementState.Buffering ? Symbol.Pause : Symbol.Play;
        }

        #endregion

        #region Экран

        private static void Rotate(DisplayOrientations orientations)
        {
            DisplayInformation.AutoRotationPreferences = orientations;
        }

        private void OnFullScreenClicked(object sender, RoutedEventArgs e)
        {
            ToggleFullScreen();
        }

        private void ToggleFullScreen()
        {
            _touched = DateTime.UtcNow;
            _isFullScreenForced = !_isWide;
            Rotate(_isFullScreenForced ? Lying : DisplayOrientations.Portrait);
        }

        /// <summary>Кнопка «назад» сначала закрывает полный экран, если его открыли кнопкой.</summary>
        public bool OnBack()
        {
            if (!_isFullScreenForced || !_isWide)
                return false;
            ToggleFullScreen();
            return true;
        }

        // После выхода из полного экрана экран закреплён стоя, иначе он сразу лёг бы снова. Как только сам телефон поставят прямо,
        // закреплять больше незачем.
        private async void OnPhoneTurned(SimpleOrientationSensor sender, SimpleOrientationSensorOrientationChangedEventArgs e)
        {
            if (e.Orientation != SimpleOrientation.NotRotated)
                return;
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (!_isFullScreenForced && !_closed.IsCancellationRequested)
                    Rotate(DisplayOrientations.Portrait | Lying);
            });
        }

        private async void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            Arrange(e.NewSize.Width, e.NewSize.Height);
            if (_isWide)
                await StatusBar.GetForCurrentView().HideAsync();
            else
                await StatusBar.GetForCurrentView().ShowAsync();
        }

        /// <summary>Лёжа — видео во весь экран с кнопками поверх, стоя — видео, под ним кнопки в одну строку, ниже сведения.</summary>
        private void Arrange(double width, double height)
        {
            _isWide = width > height;
            Panel.Visibility = _isWide ? Visibility.Collapsed : Visibility.Visible;
            PictureRow.Height = _isWide ? new GridLength(1, GridUnitType.Star) : new GridLength(width * 9 / 16);
            PanelRow.Height = _isWide ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            CaptionText.FontSize = _isWide ? 22 : 16;

            Grid.SetRow(Controls, _isWide ? 0 : 1);
            Controls.Background = new SolidColorBrush(_isWide ? Color.FromArgb(0xA0, 0, 0, 0) : Color.FromArgb(0xFF, 0x1C, 0x1C, 0x1C));
            // На узком экране ползунок встаёт в строку с кнопками, а ±10 секунд остаются двойным нажатием на кадр.
            Grid.SetRow(LineBox, _isWide ? 0 : 1);
            Grid.SetColumn(LineBox, _isWide ? 0 : 3);
            Grid.SetColumnSpan(LineBox, _isWide ? 7 : 1);
            LineBox.Margin = _isWide ? new Thickness(16, 4, 16, -10) : new Thickness(8, 6, 8, 0);
            BackButton.Visibility = ForwardButton.Visibility = _isWide ? Visibility.Visible : Visibility.Collapsed;
            ShowControls(true);
        }

        #endregion

        #region Качество

        private async void OnQualityClicked(object sender, RoutedEventArgs e)
        {
            Preferences.Quality = int.Parse((string)((Button)sender).Tag);
            _side = 0;
            ShowQuality();
            if (_video != null)
                await OpenAsync(_position);
        }

        private void ShowQuality()
        {
            foreach (Button button in Qualities.Children)
                button.Background = int.Parse((string)button.Tag) == Preferences.Quality ? (Brush)Application.Current.Resources["PhoneAccentBrush"] : null;
        }

        /// <summary>Снижает качество, если загрузка не успевает за видео. Повышается оно только со следующего видео.</summary>
        private async Task FollowNetworkAsync()
        {
            if (Preferences.Quality != 0 || _source.Waiting < StarveLimit)
                return;
            // Скорость ни при чём, если связь просто пропала: тогда поможет только ждать.
            var side = Quality.Choose(_video, Network.Speed, Quality.Lower(_video, _side));
            if (side >= _side || Network.Speed <= 0 || Quality.Choose(_video, Network.Speed, _side) == _side)
                return;
            _side = side;
            _measurements.Lowered(side);
            await OpenAsync(_position);
        }

        #endregion

        #region Субтитры

        private async void OnCaptionsClicked(object sender, RoutedEventArgs e)
        {
            _touched = DateTime.UtcNow;
            if (_video == null)
                return;
            IReadOnlyList<CaptionTrack> tracks;
            try
            {
                tracks = await Services.YouTube.GetCaptionTracksAsync(_video, _closed.Token);
            }
            catch (Exception)
            {
                tracks = new CaptionTrack[0];
            }
            var names = new List<string> { Texts.CaptionsOff };
            foreach (var track in tracks)
                names.Add(track.Name);
            bool isTranslated;
            var original = CaptionTrack.Find(tracks, Services.Language, out isTranslated);
            if (isTranslated)
                names.Add(Texts.Translate(new Language(Services.Language).NativeName));

            var picker = new ListPickerFlyout { ItemsSource = names, SelectedIndex = 0 };
            PickerFlyoutBase.SetTitle(picker, (tracks.Count == 0 ? Texts.NoCaptions : Texts.Captions).ToUpper());
            picker.ItemsPicked += async (s, a) =>
            {
                var index = picker.SelectedIndex;
                if (index == 0)
                {
                    Preferences.CaptionLanguage = null;
                    HideCaptions();
                }
                else if (index <= tracks.Count)
                {
                    Preferences.CaptionLanguage = tracks[index - 1].Language;
                    await LoadCaptionsAsync(tracks[index - 1], null);
                }
                else
                {
                    Preferences.CaptionLanguage = Services.Language;
                    await LoadCaptionsAsync(original, Services.Language);
                }
            };
            await picker.ShowAtAsync(CaptionButton);
        }

        /// <summary>Включает субтитры на языке, выбранном в прошлый раз.</summary>
        private async Task LoadCaptionsAsync(string language)
        {
            if (language == null)
                return;
            try
            {
                var tracks = await Services.YouTube.GetCaptionTracksAsync(_video, _closed.Token);
                bool isTranslated;
                var track = CaptionTrack.Find(tracks, language, out isTranslated);
                if (track != null)
                    await LoadCaptionsAsync(track, isTranslated ? language : null);
            }
            catch (Exception)
            {
                // Без субтитров видео смотреть можно.
            }
        }

        private async Task LoadCaptionsAsync(CaptionTrack track, string translation)
        {
            HideCaptions();
            try
            {
                _captions = await Services.YouTube.GetCaptionsAsync(track, translation, _closed.Token);
                _captionTimer.Start();
            }
            catch (Exception e)
            {
                if (_closed.IsCancellationRequested)
                    return;
                // Причину видно там же, где были бы сами субтитры, и сама она потом уйдёт.
                ShowCaption(Navigation.Explain(e));
                await Task.Delay(ControlsShown);
                if (_captions == null)
                    ShowCaption("");
            }
        }

        private void HideCaptions()
        {
            _captions = null;
            _captionTimer.Stop();
            ShowCaption("");
        }

        private void OnCaptionTick(object sender, object e)
        {
            if (_captions != null && _soughtAt == null)
                ShowCaption(_captions.TextAt(Player.Position));
        }

        private void ShowCaption(string text)
        {
            if (CaptionText.Text == text)
                return;
            CaptionText.Text = text;
            CaptionPanel.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            PlaceCaptions();
        }

        private void OnControlsSizeChanged(object sender, SizeChangedEventArgs e)
        {
            PlaceCaptions();
        }

        // Пока кнопки лежат поверх кадра, субтитры стоят над ними.
        private void PlaceCaptions()
        {
            CaptionPanel.Margin = new Thickness(12, 0, 12, _isWide && Controls.Visibility == Visibility.Visible ? Controls.ActualHeight + 4 : 8);
        }

        #endregion

        private async void OnTick(object sender, object e)
        {
            var streams = _streams;
            if (streams == null)
                return;
            var isPlaying = Player.CurrentState == MediaElementState.Playing;
            if (_soughtAt != null)
                CheckSeek();
            else if (isPlaying && !_seeking.IsEnabled && _start == TimeSpan.Zero)
            {
                _position = Player.Position;
                _measurements.Play(_position);
                _reporter?.Show(_position);
                if (DateTime.UtcNow - _remembered > RememberPeriod)
                {
                    Remember();
                    var ignored = Services.SaveAsync(); // видео этого не ждёт
                }
                _isMovingLine = true;
                Line.Value = _position.TotalSeconds;
                _isMovingLine = false;
            }
            if (isPlaying && _isWide && Controls.Visibility == Visibility.Visible && DateTime.UtcNow - _touched > ControlsShown)
                ShowControls(false);
            BufferBar.Value = Math.Min(streams.Picture.BufferedUntil.TotalSeconds, streams.Sound.BufferedUntil.TotalSeconds);
            ShowTime();
            if (Panel.Visibility == Visibility.Visible)
                StatsText.Text = Describe(streams);
            await FollowNetworkAsync();
        }

        private void ShowTime()
        {
            TimeText.Text = Clock(TimeSpan.FromSeconds(Line.Value)) + " / " + Clock(TimeSpan.FromSeconds(Line.Maximum));
        }

        /// <summary>Как телефон справляется с видео. Помещается на один снимок экрана.</summary>
        private string Describe(VideoStreams streams)
        {
            var format = streams.Picture.Format;
            return format.Width + "×" + format.Height + ", " + Texts.FrameRate(format.FramesPerSecond) + ", " + streams.Client + ", " + _mode
                + "\n" + _measurements.Describe() + (_isExact ? "" : Texts.StatsRough)
                + "\n" + Texts.StatsBuffer((streams.Picture.BufferedUntil - _position).TotalSeconds, (streams.Sound.BufferedUntil - _position).TotalSeconds, Network.Speed)
                + "\n" + Texts.StatsFrames(_source.Frames, streams.Picture.Failures + streams.Sound.Failures, streams.Picture.Renewals + streams.Sound.Renewals, _reporter?.Sent ?? 0)
                + "\n" + Texts.StatsMemory(MemoryManager.AppMemoryUsage / 1048576, MemoryManager.AppMemoryUsageLimit / 1048576)
                + (_refusals.Length == 0 ? "" : "\n" + Texts.StatsRefused + _refusals);
        }

        internal static string Clock(TimeSpan time)
        {
            return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
        }
    }
}

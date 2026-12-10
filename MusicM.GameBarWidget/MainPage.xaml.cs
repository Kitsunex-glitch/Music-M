using System;
using System.Threading.Tasks;
using Microsoft.Gaming.XboxGameBar;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace MusicM.GameBarWidget
{
    /// <summary>
    /// Мини-плеер внутри Xbox Game Bar: показывает метаданные текущего трека
    /// и отправляет команды управления в приложение WinUI 3 через Named Pipe.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        /// <summary>
        /// Желаемый размер окна виджета. Должен совпадать с <Size> в
        /// Package.appxmanifest (иначе при ресайзе окно «прыгает»).
        /// </summary>
        private static readonly Windows.Foundation.Size DesiredSize =
            new Windows.Foundation.Size(360, 200);

        /// <summary>Сколько раз пробовать применить размер, прежде чем сдаться.</summary>
        private const int ResizeAttempts = 3;

        /// <summary>Пауза между попытками ресайза (хост Game Bar применяет размер асинхронно).</summary>
        private static readonly TimeSpan ResizeRetryDelay = TimeSpan.FromMilliseconds(250);

        /// <summary>Хост-виджет Game Bar (передаётся при навигации из WidgetApp).</summary>
        private XboxGameBarWidget _widget;

        public MainPage()
        {
            this.InitializeComponent();

            // Ресайз делаем ПОСЛЕ полной загрузки страницы: в OnNavigatedTo хост
            // Game Bar ещё не готов принять команду изменения размера.
            this.Loaded += MainPage_Loaded;
            // Отписка от событий окна при выгрузке — иначе обработчики накапливаются
            // при переиспользовании страницы (Frame-кэш Game Bar).
            this.Unloaded += MainPage_Unloaded;
        }

        /// <summary>
        /// Game Bar вызывает это событие при клике по системной шестерёнке в шапке
        /// виджета (её показывает хост, т.к. в манифесте включён SettingsSupported).
        /// Открываем системное окно настроек виджета.
        /// </summary>
        private async void Widget_SettingsClicked(XboxGameBarWidget sender, object args)
        {
            try
            {
                await sender.ActivateSettingsAsync();
            }
            catch (Exception ex)
            {
                WidgetLog.Info("ActivateSettingsAsync error: " + ex.Message);
            }
        }

        /// <summary>
        /// Флаг активных подписок — защищает от двойной подписки/отписки, когда
        /// Game Bar выгружает и снова показывает страницу без пересоздания инстанса
        /// (кэш Frame). Подписки живут ровно между OnNavigatedTo и OnNavigatedFrom.
        /// </summary>
        private bool _subscribed;

        /// <summary>
        /// Принимает экземпляр XboxGameBarWidget, переданный из WidgetApp при активации.
        /// </summary>
        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _widget = e.Parameter as XboxGameBarWidget;

            // Диагностика: подтверждает, что хост Game Bar передал валидный виджет.
            // Если в логе _widget=False — проблема в манифесте/активации окна.
            WidgetLog.Info($"MainPage.OnNavigatedTo: _widget={_widget != null}");

            Subscribe();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            Unsubscribe();
        }

        /// <summary>
        /// Вешает подписки на системную шестерёнку Game Bar и на изменения настроек.
        /// Идемпотентно: повторный вызов не приводит к двойным подпискам.
        /// </summary>
        private void Subscribe()
        {
            if (_subscribed)
                return;
            _subscribed = true;

            if (_widget != null)
                _widget.SettingsClicked += Widget_SettingsClicked;

            WidgetSettings.Changed += OnSettingsChanged;
        }

        /// <summary>Снимает подписки (идемпотентно).</summary>
        private void Unsubscribe()
        {
            if (!_subscribed)
                return;
            _subscribed = false;

            if (_widget != null)
                _widget.SettingsClicked -= Widget_SettingsClicked;

            WidgetSettings.Changed -= OnSettingsChanged;
        }

        /// <summary>
        /// Флаг активных подписок на события окна. Loaded/Unloaded могут вызываться
        /// многократно при переиспользовании страницы — защищаемся от накопления
        /// дублирующих обработчиков (иначе ApplyButtonVisibilitySettings зовётся
        /// N раз за одно событие).
        /// </summary>
        private bool _windowEventsSubscribed;

        /// <summary>
        /// По загрузке страницы задаём размер окна виджета и применяем настройки
        /// видимости. Game Bar применяет размер асинхронно — пробуем несколько раз.
        /// </summary>
        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            // Видимость элементов применяем ВСЕГДА при каждой загрузке страницы:
            // после сворачивания/разворачивания Game Bar может пересоздать дерево
            // XAML, и без повторного применения настройки теряются (элементы
            // «пропадают», пока полностью не закроешь виджет).
            ApplyButtonVisibilitySettings();

            // Дублируем применение на события видимости/размера окна — это самый
            // надёжный способ вернуть элементы после разворота Game Bar.
            // Подписываемся один раз: перед подпиской всегда отписываемся.
            Window.Current.VisibilityChanged -= OnWindowVisibilityChanged;
            Window.Current.SizeChanged -= OnWindowSizeChanged;
            Window.Current.VisibilityChanged += OnWindowVisibilityChanged;
            Window.Current.SizeChanged += OnWindowSizeChanged;
            _windowEventsSubscribed = true;

            await ApplyDesiredWindowSizeAsync();
        }

        private void MainPage_Unloaded(object sender, RoutedEventArgs e)
        {
            if (!_windowEventsSubscribed)
                return;
            _windowEventsSubscribed = false;

            Window.Current.VisibilityChanged -= OnWindowVisibilityChanged;
            Window.Current.SizeChanged -= OnWindowSizeChanged;
        }

        private void OnWindowVisibilityChanged(object sender, Windows.UI.Core.VisibilityChangedEventArgs e)
        {
            if (e.Visible)
                ApplyButtonVisibilitySettings();
        }

        private void OnWindowSizeChanged(object sender, Windows.UI.Core.WindowSizeChangedEventArgs e)
        {
            ApplyButtonVisibilitySettings();
        }

        /// <summary>
        /// Обработчик изменения настроек из отдельного окна настроек Game Bar.
        /// Может прийти из другого потока — маршалим в UI-поток страницы.
        /// </summary>
        private async void OnSettingsChanged()
        {
            try
            {
                await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                {
                    ApplyButtonVisibilitySettings();
                    SyncTrackInfoVisibility();
                });
            }
            catch (Exception ex)
            {
                WidgetLog.Info("OnSettingsChanged error: " + ex.Message);
            }
        }

        private async Task ApplyDesiredWindowSizeAsync()
        {
            if (_widget == null)
            {
                WidgetLog.Info("Resize: _widget is null — не удалось задать размер");
                return;
            }

            for (int attempt = 0; attempt < ResizeAttempts; attempt++)
            {
                try
                {
                    var ok = await _widget.TryResizeWindowAsync(DesiredSize);
                    WidgetLog.Info($"Resize attempt {attempt}: TryResizeWindowAsync => {ok}");
                    if (ok)
                        return;
                }
                catch (Exception ex)
                {
                    WidgetLog.Info($"Resize attempt {attempt}: exception {ex.Message}");
                }

                await Task.Delay(ResizeRetryDelay);
            }
        }

        #region Status handling (from WinUI 3)

        /// <summary>
        /// Применяет статус (JSON-строку), присланный приложением WinUI 3.
        /// Вызывается из UI-потока (см. WidgetApp.OnStatusReceivedFromApp).
        /// </summary>
        public void ApplyStatusJson(string json)
        {
            var status = TrackStatus.TryParse(json);
            if (status == null)
                return;

            ApplyStatus(status);
        }

        /// <summary>
        /// Флаг программного обновления слайдеров: пока true, обработчики
        /// ValueChanged игнорируют изменения (чтобы статус от приложения не
        /// воспринимался как действие пользователя и не слал команды обратно).
        /// </summary>
        private bool _updatingSliders;

        /// <summary>Последний применённый статус — для обновления только изменившихся полей.</summary>
        private TrackStatus _lastStatus;

        /// <summary>URL последней установленной обложки — чтобы не пересоздавать BitmapImage.</summary>
        private string _lastCoverUrl;

        /// <summary>Закэшированная обложка — переиспользуется, пока URL не изменился.</summary>
        private BitmapImage _lastCoverImage;

        /// <summary>
        /// Применяет разобранный статус к контролам страницы.
        /// Обновляет ТОЛЬКО те поля, которые действительно изменились —
        /// это убирает «перезагрузку» виджета при каждом пакете статуса
        /// (например, при обновлении позиции раз в секунду) и избавляет от
        /// мерцания обложки.
        /// </summary>
        private async void ApplyStatus(TrackStatus status)
        {
            var prev = _lastStatus;

            bool titleChanged = prev == null || prev.Title != status.Title;
            bool artistChanged = prev == null || prev.Artist != status.Artist;
            bool hasTrackChanged = prev == null || prev.HasTrack != status.HasTrack;

            if (titleChanged)
                TitleText.Text = status.Title;
            if (artistChanged)
                ArtistText.Text = status.Artist;

            // Title/Artist и EmptyText делят один блок: при отсутствии трека
            // скрываем название и исполнителя, чтобы не оставлять пустое место.
            // ВАЖНО: если пользователь скрыл блок текста в настройках (TrackInfo),
            // не показываем его обратно — учитываем настройку видимости.
            if (hasTrackChanged || titleChanged || artistChanged)
            {
                bool trackInfoVisible = WidgetSettings.IsVisible(WidgetButton.TrackInfo);
                TitleText.Visibility = status.HasTrack && trackInfoVisible ? Visibility.Visible : Visibility.Collapsed;
                ArtistText.Visibility = status.HasTrack && trackInfoVisible ? Visibility.Visible : Visibility.Collapsed;
                EmptyText.Visibility = !status.HasTrack && trackInfoVisible ? Visibility.Visible : Visibility.Collapsed;
            }

            // Обложку обновляем только если сменился URL (иначе переиспользуем BitmapImage —
            // это устраняет перезагрузку/мерцание картинки).
            if (prev == null || prev.CoverUrl != status.CoverUrl)
            {
                _lastCoverUrl = status.CoverUrl;
                _lastCoverImage = BuildCoverSource(status.CoverUrl);
                CoverImage.Source = _lastCoverImage;
            }

            if (prev == null || prev.IsPlaying != status.IsPlaying)
                PlayPauseIcon.Glyph = status.IsPlaying ? PlayPauseGlyph : PauseGlyph;

            if (prev == null || prev.IsMuted != status.IsMuted)
            {
                // Кнопка беззвучного режима одна — иконка у слайдера громкости.
                VolumeIcon.Glyph = status.IsMuted ? MutedGlyph : VolumeGlyph;
            }

            // Слайдеры обновляем под флагом, чтобы не отправлять команды обратно.
            // Значения меняем только при реальном отличии — иначе лишние обновления
            // вызывают перерисовку и «дрожание» ползунков.
            _updatingSliders = true;
            try
            {
                double duration = status.DurationSeconds;
                double max = duration > 0 ? duration : 1;

                if (Math.Abs(PositionSlider.Maximum - max) > 0.001)
                    PositionSlider.Maximum = max;

                bool posEnabled = duration > 0;
                if (PositionSlider.IsEnabled != posEnabled)
                    PositionSlider.IsEnabled = posEnabled;

                double pos = Math.Min(status.PositionSeconds, PositionSlider.Maximum);
                if (Math.Abs(PositionSlider.Value - pos) > 0.01)
                    PositionSlider.Value = pos;

                string posText = FormatTime(status.PositionSeconds);
                if (PositionText.Text != posText)
                    PositionText.Text = posText;

                string durText = FormatTime(duration);
                if (DurationText.Text != durText)
                    DurationText.Text = durText;

                double vol = Math.Max(0, Math.Min(100, status.VolumePercent));
                if (Math.Abs(VolumeSlider.Value - vol) > 0.5)
                    VolumeSlider.Value = vol;

                string volText = ((int)vol) + "%";
                if (VolumeText.Text != volText)
                    VolumeText.Text = volText;
            }
            finally
            {
                _updatingSliders = false;
            }

            _lastStatus = status;
        }

        /// <summary>Форматирует секунды как m:ss (или h:mm:ss для длинных треков).</summary>
        private static string FormatTime(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
                seconds = 0;

            var ts = TimeSpan.FromSeconds(seconds);
            return ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
                : $"{ts.Minutes}:{ts.Seconds:00}";
        }

        // Глифы Segoe Fluent Icons / MDL2: Play / Pause / Volume / Mute.
        private const string PlayPauseGlyph = "\uE768";
        private const string PauseGlyph = "\uE769";
        private const string VolumeGlyph = "\uE767";
        private const string MutedGlyph = "\uE74F";

        private static BitmapImage BuildCoverSource(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return null;

            try
            {
                // Локальный файл в LocalFolder -> ms-appdata; сетевой URL -> как есть.
                if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    return new BitmapImage(new Uri(url));

                return new BitmapImage(new Uri("ms-appdata:///local/" + url));
            }
            catch
            {
                // Некорректный URL не должен ронять виджет — просто без обложки.
                return null;
            }
        }

        #endregion

        #region Commands (to WinUI 3)

        private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
            => SendCommand(PlayerCommand.TogglePlayPause);

        private void NextButton_Click(object sender, RoutedEventArgs e)
            => SendCommand(PlayerCommand.Next);

        private void PreviousButton_Click(object sender, RoutedEventArgs e)
            => SendCommand(PlayerCommand.Previous);

        private void MuteButton_Click(object sender, RoutedEventArgs e)
            => SendCommand(PlayerCommand.ToggleMute);

        private void StopButton_Click(object sender, RoutedEventArgs e)
            => SendCommand(PlayerCommand.Stop);

        private void PlaybackModeButton_Click(object sender, RoutedEventArgs e)
            => SendCommand(PlayerCommand.CyclePlaybackMode);

        /// <summary>
        /// Слайдер позиции: перемотка. Отправляем команду Seek только при
        /// действии пользователя (не при программном обновлении из статуса).
        /// </summary>
        private void PositionSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_updatingSliders)
                return;

            WidgetLog.Info($"PositionSlider_ValueChanged: {e.OldValue} -> {e.NewValue}");
            PositionText.Text = FormatTime(e.NewValue);
            SendCommand(PlayerCommand.Seek, e.NewValue);
        }

        /// <summary>Слайдер громкости: установка громкости в процентах.</summary>
        private void VolumeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_updatingSliders)
                return;

            WidgetLog.Info($"VolumeSlider_ValueChanged: {e.OldValue} -> {e.NewValue}");
            VolumeText.Text = ((int)e.NewValue) + "%";
            SendCommand(PlayerCommand.SetVolume, e.NewValue);
        }

        /// <summary>
        /// Отправляет команду управления в основное приложение через Named Pipe.
        /// Соединение живёт в этом же (UI) процессе виджета.
        /// </summary>
        private static void SendCommand(PlayerCommand command)
            => SendCommandCore(command.ToProtocolName(), null);

        /// <summary>Отправляет команду с числовым значением (Seek/SetVolume).</summary>
        private static void SendCommand(PlayerCommand command, double value)
            => SendCommandCore(command.ToProtocolName(), value);

        private static void SendCommandCore(string protocolName, double? value)
        {
            var client = WidgetApp.PipeClient;
            if (client == null)
            {
                WidgetLog.Info("SendCommand: PipeClient is null — команда не отправлена");
                return;
            }

            if (!client.IsConnected)
            {
                WidgetLog.Info("SendCommand: нет соединения с основным приложением");
                return;
            }

            if (value.HasValue)
                client.SendCommand(protocolName, value.Value);
            else
                client.SendCommand(protocolName);
        }

        #endregion

        #region Settings (button visibility)

        /// <summary>
        /// Сопоставление идентификатора кнопки настроек с контролом на странице.
        /// </summary>
        private FrameworkElement GetButtonControl(WidgetButton button)
        {
            switch (button)
            {
                case WidgetButton.Cover: return CoverBorder;
                case WidgetButton.TrackInfo: return TrackInfoPanel;
                case WidgetButton.Mute: return VolumeIconButton;
                case WidgetButton.Previous: return PreviousButton;
                case WidgetButton.PlayPause: return PlayPauseButton;
                case WidgetButton.Next: return NextButton;
                case WidgetButton.PlaybackMode: return PlaybackModeButton;
                case WidgetButton.Stop: return StopButton;
                case WidgetButton.PositionSlider: return PositionPanel;
                case WidgetButton.VolumeSlider: return VolumePanel;
                default: return null;
            }
        }

        /// <summary>
        /// Применяет сохранённые настройки видимости ко ВСЕМ элементам виджета
        /// (обложка, текст, кнопки, слайдеры). Вызывается при загрузке, при
        /// сворачивании/разворачивании и при изменении настроек из отдельного
        /// окна настроек Game Bar.
        /// </summary>
        private void ApplyButtonVisibilitySettings()
        {
            foreach (WidgetButton button in Enum.GetValues(typeof(WidgetButton)))
            {
                bool visible = WidgetSettings.IsVisible(button);

                var control = GetButtonControl(button);
                if (control != null)
                    control.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }

            // Блок текста управляет и дочерними элементами, которые ApplyStatus
            // может переопределить — синхронизируем их отдельно.
            SyncTrackInfoVisibility();
        }

        /// <summary>
        /// Синхронизирует видимость названия/исполнителя/заглушки с настройкой
        /// TrackInfo и текущим статусом трека. Если блок текста скрыт пользователем —
        /// оставляем всё скрытым, даже когда трек есть.
        /// </summary>
        private void SyncTrackInfoVisibility()
        {
            bool trackInfoVisible = WidgetSettings.IsVisible(WidgetButton.TrackInfo);
            bool hasTrack = _lastStatus?.HasTrack ?? false;

            TitleText.Visibility = hasTrack && trackInfoVisible ? Visibility.Visible : Visibility.Collapsed;
            ArtistText.Visibility = hasTrack && trackInfoVisible ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Visibility = !hasTrack && trackInfoVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        #endregion
    }
}

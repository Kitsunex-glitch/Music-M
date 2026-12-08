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
        }

        /// <summary>
        /// Принимает экземпляр XboxGameBarWidget, переданный из WidgetApp при активации.
        /// </summary>
        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _widget = e.Parameter as XboxGameBarWidget;
        }

        /// <summary>
        /// По загрузке страницы задаём размер окна виджета. Game Bar применяет размер
        /// асинхронно, поэтому пробуем несколько раз с небольшой задержкой.
        /// </summary>
        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            this.Loaded -= MainPage_Loaded;
            ApplyButtonVisibilitySettings();
            await ApplyDesiredWindowSizeAsync();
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

        /// <summary>Применяет разобранный статус к контролам страницы.</summary>
        private void ApplyStatus(TrackStatus status)
        {
            TitleText.Text = status.Title;
            ArtistText.Text = status.Artist;

            // Title/Artist и EmptyText делят один блок: при отсутствии трека
            // скрываем название и исполнителя, чтобы не оставлять пустое место.
            TitleText.Visibility = status.HasTrack ? Visibility.Visible : Visibility.Collapsed;
            ArtistText.Visibility = status.HasTrack ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Visibility = status.HasTrack ? Visibility.Collapsed : Visibility.Visible;

            CoverImage.Source = BuildCoverSource(status.CoverUrl);

            PlayPauseIcon.Glyph = status.IsPlaying ? PlayPauseGlyph : PauseGlyph;
            MuteIcon.Glyph = status.IsMuted ? MutedGlyph : VolumeGlyph;
            VolumeIcon.Glyph = status.IsMuted ? MutedGlyph : VolumeGlyph;

            // Слайдеры обновляем под флагом, чтобы не отправлять команды обратно.
            _updatingSliders = true;
            try
            {
                double duration = status.DurationSeconds;
                PositionSlider.Maximum = duration > 0 ? duration : 1;
                PositionSlider.Value = Math.Min(status.PositionSeconds, PositionSlider.Maximum);
                PositionSlider.IsEnabled = duration > 0;

                PositionText.Text = FormatTime(status.PositionSeconds);
                DurationText.Text = FormatTime(duration);

                VolumeSlider.Value = Math.Max(0, Math.Min(100, status.VolumePercent));
                VolumeText.Text = ((int)VolumeSlider.Value) + "%";
            }
            finally
            {
                _updatingSliders = false;
            }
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

        /// <summary>Сопоставление идентификатора кнопки с чекбоксом настроек.</summary>
        private CheckBox GetButtonCheck(WidgetButton button)
        {
            switch (button)
            {
                case WidgetButton.Mute: return ShowMuteCheck;
                case WidgetButton.Previous: return ShowPreviousCheck;
                case WidgetButton.PlayPause: return ShowPlayPauseCheck;
                case WidgetButton.Next: return ShowNextCheck;
                case WidgetButton.PlaybackMode: return ShowPlaybackModeCheck;
                case WidgetButton.Stop: return ShowStopCheck;
                case WidgetButton.PositionSlider: return ShowPositionCheck;
                case WidgetButton.VolumeSlider: return ShowVolumeCheck;
                default: return null;
            }
        }

        /// <summary>Применяет сохранённые настройки видимости к кнопкам и чекбоксам.</summary>
        private void ApplyButtonVisibilitySettings()
        {
            foreach (WidgetButton button in Enum.GetValues(typeof(WidgetButton)))
            {
                bool visible = WidgetSettings.IsVisible(button);

                var control = GetButtonControl(button);
                if (control != null)
                    control.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

                var check = GetButtonCheck(button);
                if (check != null)
                    check.IsChecked = visible;
            }
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            SettingsOverlay.Visibility = SettingsOverlay.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void SettingsCloseButton_Click(object sender, RoutedEventArgs e)
        {
            SettingsOverlay.Visibility = Visibility.Collapsed;
        }

        /// <summary>
        /// Обработчик любого чекбокса настроек: сохраняет видимость и сразу
        /// применяет её к соответствующей кнопке. Идентификатор берётся из Tag.
        /// </summary>
        private void ButtonVisibilityCheck_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is CheckBox check) || !(check.Tag is string tag))
                return;

            if (!Enum.TryParse(tag, out WidgetButton button))
                return;

            bool visible = check.IsChecked == true;
            WidgetSettings.SetVisible(button, visible);

            var control = GetButtonControl(button);
            if (control != null)
                control.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        #endregion
    }
}

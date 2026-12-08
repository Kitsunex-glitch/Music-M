using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using VK_UI3.Services;

namespace VK_UI3.Views.Tray
{
    /// <summary>
    /// Мини-плеер для системного трея. Содержимое Flyout, показываемого при правом клике
    /// по иконке трея (<c>DevWinUI.SystemTrayIcon</c>).
    ///
    /// Жизненный цикл: экземпляр создаётся при каждом показе меню (в обработчике RightClick),
    /// вызывается <see cref="Attach"/> перед показом и <see cref="Detach"/> при закрытии —
    /// чтобы не держать постоянные подписки на события плеера.
    /// </summary>
    public sealed partial class TrayPlayerFlyout : UserControl
    {
        /// <summary>Модель состояния мини-плеера (привязка через x:Bind).</summary>
        public TrayPlayerViewModel ViewModel { get; } = new TrayPlayerViewModel();

        /// <summary>Событие запроса «Открыть окно» (обрабатывается в MainWindow).</summary>
        public event EventHandler OpenWindowRequested;

        /// <summary>Событие запроса «Выход» (обрабатывается в MainWindow).</summary>
        public event EventHandler ExitRequested;

        /// <summary>
        /// Контекстное меню действий с треком (переиспользуется из проекта).
        /// Создаётся лениво при первом открытии и живёт в XamlRoot окна трей-иконки.
        /// </summary>
        private VK_UI3.Controls.AudioControlFlyOut _trackActionsFlyout;

        public TrayPlayerFlyout()
        {
            this.InitializeComponent();
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            UpdateCover();
        }

        /// <summary>Подключает VM к событиям плеера и синхронизирует состояние.</summary>
        public void Attach()
        {
            ViewModel.Attach();
            UpdateCover();
        }

        /// <summary>Отключает VM от событий плеера.</summary>
        public void Detach() => ViewModel.Detach();

        private void OnViewModelPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TrayPlayerViewModel.Thumbnail))
                UpdateCover();
        }

        /// <summary>
        /// Обновляет обложку трека. Устанавливаем Source вручную, потому что прямая
        /// привязка строки к Image.Source падает, когда URL пустой ("" нельзя
        /// преобразовать в ImageSource).
        /// </summary>
        private void UpdateCover()
        {
            try
            {
                var url = ViewModel.Thumbnail;
                if (string.IsNullOrEmpty(url))
                {
                    CoverImage.Source = null;
                    return;
                }

                CoverImage.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(url));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TrayPlayerFlyout] Cover error: {ex.Message}");
                CoverImage.Source = null;
            }
        }

        private void PrevButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                MediaPlayerService.PlayPreviousTrack();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TrayPlayerFlyout] Prev error: {ex.Message}");
            }
        }

        private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // TogglePlayPause — async; ошибки логируются внутри сервиса.
                _ = MediaPlayerService.TogglePlayPause();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TrayPlayerFlyout] PlayPause error: {ex.Message}");
            }
        }

        private void NextButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                MediaPlayerService.PlayNextTrack();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TrayPlayerFlyout] Next error: {ex.Message}");
            }
        }

        private void MuteButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                MediaPlayerService.IsMuted = !MediaPlayerService.IsMuted;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TrayPlayerFlyout] Mute error: {ex.Message}");
            }
        }

        private void TrackActionsButton_Click(object sender, RoutedEventArgs e)
        {
            // Показываем контекстное меню действий с текущим треком прямо из трей-меню.
            // Меню живёт в XamlRoot окна трей-иконки, поэтому главное окно открывать не нужно.
            try
            {
                var track = MediaPlayerService.PlayingTrack;
                if (track == null)
                    return;

                _trackActionsFlyout ??= new VK_UI3.Controls.AudioControlFlyOut();
                _trackActionsFlyout.dataTrack = track;
                _trackActionsFlyout.ShowAt((FrameworkElement)sender);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TrayPlayerFlyout] TrackActions error: {ex.Message}");
            }
        }

        private void OpenButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowRequested?.Invoke(this, EventArgs.Empty);
            CloseParentFlyout();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Закрывает содержащий Flyout (если есть) — чтобы меню скрывалось после действия.
        /// </summary>
        private void CloseParentFlyout()
        {
            try
            {
                // Ищем родительский Flyout через XamlRoot-хостовую иерархию.
                var current = this.Parent;
                while (current != null)
                {
                    if (current is FlyoutPresenter presenter && presenter.Parent is Popup popup)
                    {
                        popup.IsOpen = false;
                        return;
                    }
                    current = (current as FrameworkElement)?.Parent;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TrayPlayerFlyout] CloseParentFlyout error: {ex.Message}");
            }
        }
    }
}

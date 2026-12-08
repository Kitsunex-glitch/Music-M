using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using VK_UI3.Services;
using VK_UI3.Services.Player;
using Windows.Media.Playback;

namespace VK_UI3.Views.Tray
{
    /// <summary>
    /// Состояние мини-плеера в системном трее: метаданные текущего трека, состояние
    /// воспроизведения и громкость. Реализует <see cref="INotifyPropertyChanged"/> вручную
    /// (в проекте нет CommunityToolkit.Mvvm).
    /// Логика повторяет <c>FullScreenPlayerViewModel</c>, но урезана до нужд трей-меню.
    /// Все уведомления приходят из UI-потока: сервис плеера сам маршалит события
    /// через DispatcherQueue.
    /// </summary>
    public sealed class TrayPlayerViewModel : INotifyPropertyChanged
    {
        #region Fields

        private bool _subscribed;

        private string _title = string.Empty;
        private string _artist = string.Empty;
        private string _thumbnail = string.Empty;

        private double _volumePercent = 100;
        private bool _isMuted;

        private bool _isPlaying;
        private bool _hasTrack;

        #endregion

        #region Properties

        public string Title
        {
            get => _title;
            private set => SetProperty(ref _title, value);
        }

        public string Artist
        {
            get => _artist;
            private set => SetProperty(ref _artist, value);
        }

        /// <summary>URL обложки трека (может быть пустым).</summary>
        public string Thumbnail
        {
            get => _thumbnail;
            private set
            {
                if (SetProperty(ref _thumbnail, value))
                    OnPropertyChanged(nameof(HasThumbnail));
            }
        }

        /// <summary>Есть ли обложка для отображения.</summary>
        public bool HasThumbnail => !string.IsNullOrEmpty(_thumbnail);

        /// <summary>Есть ли загруженный трек (для скрытия пустого состояния).</summary>
        public bool HasTrack
        {
            get => _hasTrack;
            private set
            {
                if (SetProperty(ref _hasTrack, value))
                    OnPropertyChanged(nameof(HasNoTrack));
            }
        }

        /// <summary>Обратное к <see cref="HasTrack"/> — удобно для видимости плейсхолдера.</summary>
        public bool HasNoTrack => !_hasTrack;

        /// <summary>Громкость в процентах (0..100).</summary>
        public double VolumePercent
        {
            get => _volumePercent;
            set
            {
                if (SetProperty(ref _volumePercent, value))
                {
                    var normalized = Math.Clamp(value / 100.0, 0.0, 1.0);
                    MediaPlayerService.Volume = normalized;
                    DB.SettingsTable.SetSetting("Volume", normalized.ToString());
                }
            }
        }

        public bool IsMuted
        {
            get => _isMuted;
            private set
            {
                if (SetProperty(ref _isMuted, value))
                    OnPropertyChanged(nameof(VolumeGlyph));
            }
        }

        public bool IsPlaying
        {
            get => _isPlaying;
            private set
            {
                if (SetProperty(ref _isPlaying, value))
                {
                    OnPropertyChanged(nameof(PlayPauseGlyph));
                    OnPropertyChanged(nameof(PlayPauseTooltip));
                }
            }
        }

        /// <summary>Глиф основной кнопки: пауза, если играет, иначе «воспроизвести».</summary>
        public string PlayPauseGlyph => _isPlaying ? "\uE769" : "\uE768";

        public string PlayPauseTooltip => _isPlaying ? "Пауза" : "Воспроизвести";

        /// <summary>Глиф кнопки громкости (динамик / без звука).</summary>
        public string VolumeGlyph => _isMuted ? "\uE74F" : "\uE767";

        #endregion

        #region Lifecycle

        /// <summary>
        /// Подписывается на события сервисов и синхронизирует начальное состояние.
        /// Вызывать в UI-потоке (перед показом Flyout).
        /// </summary>
        public void Attach()
        {
            if (_subscribed)
            {
                // Уже подписаны — просто синхронизируем состояние (трек мог измениться).
                RefreshAll();
                return;
            }
            _subscribed = true;

            MediaPlayerService.AudioPlayedChangeEvent += OnAudioPlayedChange;
            MediaPlayerService.VolumeChanged += OnVolumeChanged;

            var player = MediaPlayerService.MediaPlayer;
            if (player != null)
                player.CurrentStateChanged += OnCurrentStateChanged;

            RefreshAll();
        }

        /// <summary>Отписывается от всех событий. Вызывать в UI-потоке (после скрытия Flyout).</summary>
        public void Detach()
        {
            if (!_subscribed)
                return;
            _subscribed = false;

            MediaPlayerService.AudioPlayedChangeEvent -= OnAudioPlayedChange;
            MediaPlayerService.VolumeChanged -= OnVolumeChanged;

            var player = MediaPlayerService.MediaPlayer;
            if (player != null)
                player.CurrentStateChanged -= OnCurrentStateChanged;
        }

        #endregion

        #region Event handlers

        private void OnAudioPlayedChange(object sender, EventArgs e)
        {
            RefreshTrackInfo();
            RefreshPlayState();
        }

        private void OnVolumeChanged(object sender, VolumeChangedEventArgs e)
        {
            RefreshVolume();
        }

        private void OnCurrentStateChanged(MediaPlayer sender, object args)
        {
            // Вызывается на потоке MediaPlayer — маршалим в UI.
            var queue = MainWindow.mainWindow?.DispatcherQueue;
            if (queue == null)
            {
                RefreshPlayState();
                return;
            }

            if (queue.HasThreadAccess)
                RefreshPlayState();
            else
                queue.TryEnqueue(RefreshPlayState);
        }

        #endregion

        #region Private refresh helpers

        private void RefreshAll()
        {
            RefreshTrackInfo();
            RefreshVolume();
            RefreshPlayState();
        }

        private void RefreshTrackInfo()
        {
            // ВАЖНО: только PlayingTrack — без TrackDataThis (.Result на UI-потоке).
            var track = MediaPlayerService.PlayingTrack;
            if (track?.audio == null)
            {
                Title = string.Empty;
                Artist = string.Empty;
                Thumbnail = string.Empty;
                HasTrack = false;
                return;
            }

            Title = track.audio.Title ?? string.Empty;
            Artist = track.audio.Artist ?? string.Empty;
            HasTrack = true;

            var album = track.audio.Album;
            Thumbnail = album?.Thumb?.Photo600
                        ?? album?.Thumb?.Photo300
                        ?? album?.Thumb?.Photo270
                        ?? album?.Thumb?.Photo68
                        ?? album?.Thumb?.Photo34
                        ?? string.Empty;
        }

        private void RefreshVolume()
        {
            var volume = MediaPlayerService.MediaPlayer?.Volume ?? 1.0;
            _volumePercent = Math.Round(volume * 100);
            IsMuted = MediaPlayerService.IsMuted;
            OnPropertyChanged(nameof(VolumePercent));
            OnPropertyChanged(nameof(VolumeGlyph));
        }

        private void RefreshPlayState()
        {
            var player = MediaPlayerService.MediaPlayer;
            IsPlaying = player?.PlaybackSession?.PlaybackState == MediaPlaybackState.Playing;
        }

        #endregion

        #region INotifyPropertyChanged

        public event PropertyChangedEventHandler PropertyChanged;

        private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (Equals(field, value))
                return false;

            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        #endregion
    }
}

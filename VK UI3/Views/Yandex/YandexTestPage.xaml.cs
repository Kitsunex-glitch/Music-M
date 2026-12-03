using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using VK_UI3.Services.Yandex;
using Windows.Media.Core;
using Windows.Media.Playback;
using static VK_UI3.Services.Yandex.YandexMusicApi;

namespace VK_UI3.Views.Yandex
{
    /// <summary>
    /// Тестовая страница Яндекс.Музыки: базовая авторизация, поиск трека,
    /// получение ссылки и воспроизведение одного трека.
    /// <para>
    /// Воспроизведение намеренно идёт через собственный <see cref="MediaPlayer"/>,
    /// чтобы не затрагивать очередь VK (<c>MediaPlayerService.iVKGetAudio</c>).
    /// После успешного теста источник можно перенести в основной плеер.
    /// </para>
    /// </summary>
    public sealed partial class YandexTestPage : Page
    {
        private readonly YandexAuthService _auth;
        private readonly YandexMusicApi _api;
        private readonly ObservableCollection<string> _log = new();
        private readonly MediaPlayer _player = new();

        private YandexTrack _selectedTrack;
        private YandexMusicApi.StreamResult _currentStream;
        private string _currentTrackTitle;
        private string _currentTempFile;
        private FFmpegInteropX.FFmpegMediaSource _ffmpegSource;
        private Microsoft.UI.Dispatching.DispatcherQueueTimer _infoTimer;

        public YandexTestPage()
        {
            InitializeComponent();

            _auth = App._host.Services.GetService(typeof(YandexAuthService)) as YandexAuthService
                    ?? new YandexAuthService();
            _api = App._host.Services.GetService(typeof(YandexMusicApi)) as YandexMusicApi
                   ?? new YandexMusicApi(_auth);

            TracksList.ItemsSource = null;
            LogList.ItemsSource = _log;

            _player.AudioCategory = MediaPlayerAudioCategory.Media;
            _player.MediaOpened += Player_MediaOpened;
            _player.MediaEnded += Player_MediaEnded;
            _player.MediaFailed += Player_MediaFailed;

            _auth.SessionChanged += Auth_SessionChanged;
            _api.RequestLogged += Api_RequestLogged;

            Loaded += YandexTestPage_Loaded;
            Unloaded += YandexTestPage_Unloaded;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            RefreshAuthState();
        }

        private void YandexTestPage_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshAuthState();
            RefreshKeys();
        }

        private void YandexTestPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _auth.SessionChanged -= Auth_SessionChanged;
            _api.RequestLogged -= Api_RequestLogged;

            try
            {
                _player.MediaOpened -= Player_MediaOpened;
                _player.MediaEnded -= Player_MediaEnded;
                _player.MediaFailed -= Player_MediaFailed;
                _player.Pause();
                _player.Source = null;
                _infoTimer?.Stop();
                DeleteCurrentTempFile();
            }
            catch (Exception ex)
            {
                Log($"Ошибка освобождения плеера: {ex.Message}");
            }
        }

        private void Auth_SessionChanged(object sender, EventArgs e)
        {
            DispatcherQueue.TryEnqueue(RefreshAuthState);
        }

        private void Api_RequestLogged(string entry)
        {
            // Каждый HTTP-обмен API пишем в лог (ответ + фрагмент тела).
            Log("[HTTP] " + entry.Replace("\n", " ⏎ "));
        }

        private void RefreshAuthState()
        {
            if (_auth.IsAuthorized)
            {
                var login = string.IsNullOrWhiteSpace(_auth.Login) ? "(логин неизвестен)" : _auth.Login;
                var uid = string.IsNullOrWhiteSpace(_auth.MultiAuthUid) ? "?" : _auth.MultiAuthUid;
                AuthStatusText.Text = $"Сессия активна: {login}, uid={uid}";
            }
            else
            {
                AuthStatusText.Text = "Не авторизован";
            }
        }

        #region Авторизация

        private async void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            AuthProgress.IsActive = true;
            Log("Открываю окно входа в Яндекс…");

            try
            {
                var window = new YandexLoginWindow(_auth);
                window.Activate();

                var ok = await window.Completion;
                if (!ok)
                {
                    Log("Вход отменён или сессия не сохранена");
                }
                else
                {
                    Log("Сессия сохранена");
                    await VerifyTokenAsync();
                }
            }
            catch (Exception ex)
            {
                Log($"Ошибка входа: {ex.Message}");
            }
            finally
            {
                AuthProgress.IsActive = false;
                RefreshAuthState();
            }
        }

        private async void CheckButton_Click(object sender, RoutedEventArgs e)
        {
            await VerifyTokenAsync();
        }

        private async Task VerifyTokenAsync()
        {
            if (!_auth.IsAuthorized)
            {
                Log("Сессии нет — сначала войдите");
                return;
            }

            AuthProgress.IsActive = true;
            try
            {
                var profile = await _api.GetAccountAsync();
                _auth.UpdateUserInfo(profile.DisplayName, profile.Uid);
                Log($"account/about OK: uid={profile.Uid}, имя={profile.DisplayName}");
                RefreshAuthState();
            }
            catch (YandexApiException apiEx)
            {
                Log($"account/about ошибка {apiEx.StatusCode}: {apiEx.Message}");
            }
            catch (Exception ex)
            {
                Log($"account/about ошибка: {ex.Message}");
            }
            finally
            {
                AuthProgress.IsActive = false;
            }
        }

        private void LogoutButton_Click(object sender, RoutedEventArgs e)
        {
            _auth.SignOut();
            Log("Выполнен выход, сессия удалена");
            RefreshAuthState();
        }

        #endregion

        #region Поиск и ссылка

        private async void SearchButton_Click(object sender, RoutedEventArgs e)
        {
            var query = SearchBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(query))
            {
                Log("Введите запрос для поиска");
                return;
            }

            if (!_auth.IsAuthorized)
            {
                Log("Нужен токен: войдите в Яндекс");
                return;
            }

            TrackProgress.IsActive = true;
            try
            {
                Log($"Поиск: «{query}»");
                var tracks = await _api.SearchTracksAsync(query, 8);
                TracksList.ItemsSource = tracks;
                Log($"Найдено треков: {tracks.Count}");
            }
            catch (YandexApiException apiEx)
            {
                Log($"Поиск ошибка {apiEx.StatusCode}: {apiEx.Message}");
            }
            catch (Exception ex)
            {
                Log($"Поиск ошибка: {ex.Message}");
            }
            finally
            {
                TrackProgress.IsActive = false;
            }
        }

        private void TracksList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TracksList.SelectedItem is YandexTrack track)
            {
                _selectedTrack = track;
                TrackIdBox.Text = track.Id;
                Log($"Выбран трек: {track.Display} ({track.Id})");
                UpdateSignPreview();
            }
        }

        private async void ResolveButton_Click(object sender, RoutedEventArgs e)
        {
            var trackId = TrackIdBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(trackId))
            {
                Log("Введите trackId или выберите трек из поиска");
                return;
            }

            if (!_auth.IsAuthorized)
            {
                Log("Нужен токен: войдите в Яндекс");
                return;
            }

            TrackProgress.IsActive = true;
            StreamStatusText.Text = string.Empty;
            try
            {
                Log($"download-info для {trackId}…");
                var stream = await _api.ResolveStreamAsync(trackId);
                _currentStream = stream;

                StreamStatusText.Text =
                    $"OK: {stream.Codec} {stream.BitrateKbps}kbps, вариантов: {stream.AllUrls.Count}\n{Truncate(stream.Url, 160)}";

                Log($"Ссылка получена: {stream.Codec} {stream.BitrateKbps}kbps");
            }
            catch (YandexApiException apiEx)
            {
                StreamStatusText.Text = $"Ошибка {apiEx.StatusCode}: {apiEx.Message}";
                Log(StreamStatusText.Text);
            }
            catch (Exception ex)
            {
                StreamStatusText.Text = $"Ошибка: {ex.Message}";
                Log(StreamStatusText.Text);
            }
            finally
            {
                TrackProgress.IsActive = false;
            }
        }

        #endregion

        #region Воспроизведение

        private async void PlayButton_Click(object sender, RoutedEventArgs e)
        {
            var trackId = TrackIdBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(trackId))
            {
                Log("Введите trackId или выберите трек из поиска");
                return;
            }

            if (!_auth.IsAuthorized)
            {
                Log("Нужен токен: войдите в Яндекс");
                return;
            }

            TrackProgress.IsActive = true;
            PlaybackStatusText.Text = "Получаем поток…";

            try
            {
                // Всегда резолвим заново: ссылки Яндекса временные.
                var stream = await _api.ResolveStreamAsync(trackId);
                _currentStream = stream;

                var title = _selectedTrack?.Id == trackId ? _selectedTrack.Display : trackId;
                _currentTrackTitle = title;
                NowPlayingText.Text = title;

                PlaybackStatusText.Text = $"Источник: {stream.Codec} {stream.BitrateKbps}kbps";
                Log($"Воспроизведение: {title}");

                // strm.yandex.net отдаёт Content-Type: application/octet-stream, из-за чего
                // MediaSource.CreateFromUri даёт SourceNotSupported. Используем FFmpegInteropX
                // (уже есть в проекте): он открывает URL потоком и определяет формат по содержимому.
                PlaybackStatusText.Text += "\nоткрытие потока через FFmpeg…";
                await PlayWithFfmpegAsync(stream.Url);
                PlaybackStatusText.Text = $"Источник: {stream.Codec} {stream.BitrateKbps}kbps (FFmpeg)";
            }
            catch (YandexApiException apiEx)
            {
                PlaybackStatusText.Text = $"Ошибка {apiEx.StatusCode}: {apiEx.Message}";
                Log(PlaybackStatusText.Text);
            }
            catch (Exception ex)
            {
                PlaybackStatusText.Text = $"Ошибка: {ex.Message}";
                Log(PlaybackStatusText.Text);
            }
            finally
            {
                TrackProgress.IsActive = false;
            }
        }

        private void DeleteCurrentTempFile()
        {
            // Поток идёт через FFmpeg, временных файлов нет; метод оставлен для совместимости.
            _currentTempFile = null;
        }

        /// <summary>
        /// Открывает поток Яндекса через FFmpegInteropX (<see cref="MusicX.Services.Player.Sources.MediaSourceBase.CreateWinRtMediaSource(string, IReadOnlyDictionary{string, string}, CancellationToken)"/>).
        /// <para>
        /// Почему: <c>strm.yandex.net</c> отдаёт <c>Content-Type: application/octet-stream</c>,
        /// и обычный <c>MediaSource.CreateFromUri</c> отвечает <c>SourceNotSupported</c>.
        /// FFmpeg определяет формат по содержимому и декодирует поток на лету.
        /// </para>
        /// </summary>
        private async Task PlayWithFfmpegAsync(string url)
        {
            var rtMediaSource = await MusicX.Services.Player.Sources.MediaSourceBase
                .CreateWinRtMediaSource(url);

            await rtMediaSource.OpenWithMediaPlayerAsync(_player);

            _ffmpegSource = rtMediaSource;
            _player.Play();

            Log($"FFmpeg открыл поток, длительность: {_player.PlaybackSession?.NaturalDuration}");
            UpdateTrackInfo();
        }

        #region Информация о треке

        private void RefreshInfoButton_Click(object sender, RoutedEventArgs e)
        {
            UpdateTrackInfo();
        }

        /// <summary>
        /// Читает длительность/позицию/кодек из MediaPlayer и обновляет блок «Информация о треке».
        /// </summary>
        private void UpdateTrackInfo()
        {
            try
            {
                var session = _player.PlaybackSession;
                if (session == null)
                {
                    InfoDurationText.Text = "нет сессии";
                    return;
                }

                InfoDurationText.Text = FormatTime(session.NaturalDuration);
                InfoPositionText.Text = $"{FormatTime(session.Position)} / {FormatTime(session.NaturalDuration)}";
                InfoStateText.Text = $"{session.PlaybackState}";
                InfoBufferingText.Text = $"{session.BufferingProgress:P0}";

                var src = _player.Source as Windows.Media.Playback.MediaPlaybackItem;
                var audioTracks = src?.AudioTracks;
                if (audioTracks != null && audioTracks.Count > 0)
                {
                    var at = audioTracks[0];
                    var fmt = at.GetEncodingProperties();
                    InfoCodecText.Text = fmt?.Subtype ?? at.Name ?? "—";
                    InfoBitrateText.Text = fmt?.Bitrate is uint b ? $"{b / 1000} kbps" : "—";
                    InfoAudioFormatText.Text = fmt == null
                        ? "—"
                        : $"{fmt.ChannelCount} канал(ов), {fmt.SampleRate} Гц";
                }
                else
                {
                    InfoCodecText.Text = _currentStream?.Codec ?? "—";
                    InfoBitrateText.Text = _currentStream?.BitrateKbps is int kb ? $"{kb} kbps" : "—";
                    InfoAudioFormatText.Text = "—";
                }
            }
            catch (Exception ex)
            {
                Log($"Ошибка чтения информации о треке: {ex.Message}");
            }
        }

        private static string FormatTime(TimeSpan t)
        {
            if (t == TimeSpan.Zero) return "0:00";
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }

        #endregion

        private void PauseButton_Click(object sender, RoutedEventArgs e)
        {
            _player.Pause();
            PlaybackStatusText.Text = "Пауза";
        }

        private void StopButton_Click(object sender, RoutedEventArgs e)
        {
            _player.Pause();
            _player.Source = null;
            _currentStream = null;
            _ffmpegSource = null;
            NowPlayingText.Text = string.Empty;
            PlaybackStatusText.Text = "Остановлено";
            UpdateTrackInfo();
        }

        private void Player_MediaOpened(MediaPlayer sender, object args)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                PlaybackStatusText.Text = $"Играет: {_currentTrackTitle}";
                Log("MediaOpened — звук пошёл");
                UpdateTrackInfo();

                // Периодическое обновление позиции/буферизации, пока играет.
                if (_infoTimer == null)
                {
                    _infoTimer = DispatcherQueue.CreateTimer();
                    _infoTimer.Interval = TimeSpan.FromMilliseconds(500);
                    _infoTimer.Tick += (_, _) => UpdateTrackInfo();
                }
                _infoTimer.Start();
            });
        }

        private void Player_MediaEnded(MediaPlayer sender, object args)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                PlaybackStatusText.Text = "Трек завершён";
                Log("MediaEnded");
            });
        }

        private void Player_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                PlaybackStatusText.Text = $"Ошибка воспроизведения: {args.Error} {args.ErrorMessage}";
                Log(PlaybackStatusText.Text);
            });
        }

        #endregion

        #region Диагностика ключей и запросов

        private void ShowHeadersButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var diag = _api.DescribeRequest();
                DiagnosticsText.Text = FormatRequestDiagnostics(diag);
                Log("Заголовки запроса построены (см. блок «Ключи и запросы»)");
            }
            catch (Exception ex)
            {
                DiagnosticsText.Text = $"Ошибка: {ex.Message}";
                Log(DiagnosticsText.Text);
            }
        }

        private async void InspectDownloadInfoButton_Click(object sender, RoutedEventArgs e)
        {
            var trackId = TrackIdBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(trackId))
            {
                Log("Введите trackId или выберите трек из поиска");
                return;
            }

            if (!_auth.IsAuthorized)
            {
                Log("Нужна сессия: войдите в Яндекс");
                return;
            }

            DiagnosticsProgress.IsActive = true;
            try
            {
                Log($"Проверяю download-info для {trackId}…");
                var info = await _api.InspectDownloadInfoAsync(trackId);
                DiagnosticsText.Text = FormatDownloadInfoDiagnostics(info);
                Log($"download-info: вариантов {info.VariantCount}, ссылок {info.UrlCount}, подпись полей {info.SignatureKeys.Count}");
            }
            catch (YandexApiException apiEx)
            {
                DiagnosticsText.Text = $"Ошибка {apiEx.StatusCode}: {apiEx.Message}";
                Log(DiagnosticsText.Text);
            }
            catch (Exception ex)
            {
                DiagnosticsText.Text = $"Ошибка: {ex.Message}";
                Log(DiagnosticsText.Text);
            }
            finally
            {
                DiagnosticsProgress.IsActive = false;
            }
        }

        private void CopyCurlButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var trackId = TrackIdBox.Text?.Trim();
                var url = string.IsNullOrWhiteSpace(trackId)
                    ? "https://api.music.yandex.net/account/about"
                    : $"https://api.music.yandex.net/tracks/{Uri.EscapeDataString(trackId)}/download-info?direct=false";

                var curl = _api.BuildCurl(url);
                DiagnosticsText.Text = curl;

                var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
                data.SetText(curl);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
                Log("curl скопирован в буфер обмена (секреты замаскированы)");
            }
            catch (Exception ex)
            {
                Log($"Ошибка копирования: {ex.Message}");
            }
        }

        #region Ключи

        /// <summary>
        /// Заполняет поля раздела «Ключи» восстановленными из APK константами.
        /// </summary>
        private void RefreshKeys()
        {
            KeySecretStorageBox.Text = YandexMusicApi.FileInfoSecretKey;
            KeyCodecsBox.Text = YandexMusicApi.FileInfoCodecs;
            KeyTransportsBox.Text = YandexMusicApi.FileInfoTransport;
            KeyQualityBox.Text = YandexMusicApi.FileInfoDefaultQuality;
            KeyClientIdBox.Text = YandexMusicApi.MusicClientId;
            KeySignFormulaBox.Text =
                "Base64(HMACSHA256(secretStorageKey, ts + trackId + quality + codecs(без запятых) + \"encraw\")).TrimEnd('=')";

            UpdateSignPreview();
        }

        private void UpdateSignPreview()
        {
            try
            {
                var trackId = TrackIdBox.Text?.Trim();
                if (string.IsNullOrWhiteSpace(trackId))
                    trackId = "(trackId)";

                var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var sign = YandexMusicApi.BuildFileInfoSign(
                    trackId, YandexMusicApi.FileInfoDefaultQuality, YandexMusicApi.FileInfoCodecs, ts);

                KeySignPreviewBox.Text = $"ts={ts}\n{sign}";
            }
            catch (Exception ex)
            {
                KeySignPreviewBox.Text = $"Ошибка: {ex.Message}";
            }
        }

        private void ComputeSignButton_Click(object sender, RoutedEventArgs e)
        {
            UpdateSignPreview();
            Log("sign посчитан (см. блок «Ключи»)");
        }

        private void CopyKeysButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"secretStorageKey = {YandexMusicApi.FileInfoSecretKey}");
                sb.AppendLine($"codecs = {YandexMusicApi.FileInfoCodecs}");
                sb.AppendLine($"transports = {YandexMusicApi.FileInfoTransport}");
                sb.AppendLine($"quality = {YandexMusicApi.FileInfoDefaultQuality}");
                sb.AppendLine($"client_id = {YandexMusicApi.MusicClientId}");
                sb.AppendLine("sign = Base64(HMACSHA256(secretStorageKey, ts + trackId + quality + codecs(без запятых) + \"encraw\")).TrimEnd('=')");

                var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
                data.SetText(sb.ToString());
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
                Log("Ключи скопированы в буфер обмена");
            }
            catch (Exception ex)
            {
                Log($"Ошибка копирования ключей: {ex.Message}");
            }
        }

        #endregion

        private static string FormatRequestDiagnostics(YandexRequestDiagnostics d)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("GET " + d.Url);
            sb.AppendLine($"cookie-сессия: {(d.HasCookieSession ? "да" : "нет")} (cookie: {d.CookieCount})");
            sb.AppendLine($"OAuth-токен: {(d.HasOAuthToken ? "есть" : "нет")}");
            sb.AppendLine($"multi-auth-user-id: {(string.IsNullOrWhiteSpace(d.MultiAuthUid) ? "?" : d.MultiAuthUid)}");
            sb.AppendLine("--- заголовки ---");
            foreach (var h in d.Headers)
                sb.AppendLine($"{h.Key}: {h.Value}");
            sb.AppendLine("--- cookie (маскировано) ---");
            sb.Append(d.CookieHeaderMasked);
            return sb.ToString();
        }

        private static string FormatDownloadInfoDiagnostics(YandexDownloadInfoDiagnostics info)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"trackId: {info.TrackId}");
            sb.AppendLine($"вариантов download-info: {info.VariantCount}");
            if (info.VariantCount == 0)
            {
                sb.Append("сервер не вернул вариантов (проверьте формат id:albumId и сессию)");
                return sb.ToString();
            }

            sb.AppendLine($"лучший: {info.Codec} {info.BitrateKbps}kbps, {info.Container}");
            sb.AppendLine($"downloadInfoUrl: {info.DownloadInfoUrl}");
            sb.AppendLine($"статус downloadInfoUrl: {info.DownloadInfoStatus}");
            sb.AppendLine($"ссылок на аудио: {info.UrlCount}");
            if (!string.IsNullOrWhiteSpace(info.SampleUrl))
                sb.AppendLine($"sample: {Truncate(info.SampleUrl, 160)}");

            if (info.SignatureKeys.Count > 0)
            {
                sb.AppendLine("--- подпись в URL (выдаёт сервер) ---");
                foreach (var k in info.SignatureKeys)
                    sb.AppendLine($"{k.Key}: {k.Value}");
            }

            if (!string.IsNullOrWhiteSpace(info.Error))
                sb.AppendLine($"ошибка: {info.Error}");

            return sb.ToString();
        }

        #endregion

        private void LogList_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            // Выделяем строку под курсором, чтобы контекстное меню копировало именно её.
            if (sender is ListView list)
            {
                var item = (e.OriginalSource as FrameworkElement)?.DataContext;
                if (item != null)
                    list.SelectedItem = item;
            }
        }

        private void CopyLogLine_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var line = LogList.SelectedItem as string;
                if (string.IsNullOrEmpty(line))
                {
                    Log("Строка не выбрана — щёлкните по ней правой кнопкой");
                    return;
                }

                var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
                data.SetText(line);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            }
            catch (Exception ex)
            {
                Log($"Ошибка копирования строки: {ex.Message}");
            }
        }

        private void CopyAllLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // В _log новые записи вставляются сверху — для копирования разворачиваем в хронологию.
                var text = string.Join(Environment.NewLine, _log.Reverse());
                if (string.IsNullOrEmpty(text))
                {
                    Log("Лог пуст — нечего копировать");
                    return;
                }

                var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
                data.SetText(text);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
                Log($"Лог скопирован в буфер обмена ({_log.Count} строк)");
            }
            catch (Exception ex)
            {
                Log($"Ошибка копирования лога: {ex.Message}");
            }
        }

        private void ClearLog_Click(object sender, RoutedEventArgs e)
        {
            _log.Clear();
        }

        private void Log(string message)
        {
            var line = $"{DateTime.Now:HH:mm:ss}  {message}";
            if (DispatcherQueue.HasThreadAccess)
            {
                _log.Insert(0, line);
            }
            else
            {
                DispatcherQueue.TryEnqueue(() => _log.Insert(0, line));
            }

            System.Diagnostics.Debug.WriteLine($"[YandexTest] {message}");
        }

        private static string Truncate(string text, int max)
            => string.IsNullOrEmpty(text) ? string.Empty : (text.Length <= max ? text : text.Substring(0, max) + "…");
    }
}

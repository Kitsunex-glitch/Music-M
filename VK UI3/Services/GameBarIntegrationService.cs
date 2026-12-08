using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VK_UI3.Helpers;
using VK_UI3.Services.Player;
using Windows.System;

namespace VK_UI3.Services
{
    /// <summary>
    /// Двусторонняя интеграция основного приложения (WinUI 3, full-trust) с UWP-виджетом
    /// Xbox Game Bar.
    ///
    /// ПОЧЕМУ NAMED PIPE, А НЕ APPSERVICE:
    ///  - AppService-сервер обязан быть UWP-фоновым IBackgroundTask (см. официальную
    ///    документацию). Full-trust WinUI 3 не может быть сервером AppService.
    ///  - Если сервером AppService сделать виджет, то его фоновая активация идёт в
    ///    ОТДЕЛЬНОМ процессе, а кнопки нажимаются в UI-процессе Game Bar — статическое
    ///    соединение между процессами не разделяется, команды не уходят.
    ///  - Named Pipe (локальный именованный канал) работает между ЛЮБЫМИ процессами,
    ///    не требует Package Identity и позволяет каждой стороне держать ОДНО
    ///    постоянное соединение в своём UI-процессе.
    ///
    /// Схема:
    ///  - основное приложение — СЕРВЕР именованного канала (всегда запущено);
    ///  - виджет Game Bar — КЛИЕНТ (подключается при UI-активации);
    ///  - команды управления (play/pause, next, previous) идут виджет -> приложение;
    ///  - метаданные трека и статус воспроизведения идут приложение -> виджет.
    ///
    /// Формат протокола: построчный JSON (UTF-8), одно сообщение = одна строка,
    /// завершённая '\n'. Это позволяет читать поток через StreamReader.ReadLineAsync
    /// без ручного разбора границ.
    /// </summary>
    public sealed class GameBarIntegrationService : IDisposable
    {
        /// <summary>
        /// Имя именованного канала (без префикса \\.\pipe\). Должно совпадать в
        /// основном приложении и в виджете.
        /// </summary>
        public const string PipeName = "MusicM_GameBarWidget";

        /// <summary>Id приложения виджета в манифесте (Application Id="App").</summary>
        public const string WidgetAppId = "App";

        /// <summary>Id расширения виджета в манифесте (uap3:AppExtension Id).</summary>
        public const string WidgetExtensionId = "MusicMMiniWidgetId";

        /// <summary>
        /// Имя ОТДЕЛЬНОГО пакета виджета (Identity Name в его манифесте).
        /// Нужно только для активации Game Bar через ms-gamebar://.
        /// </summary>
        public const string WidgetPackageName = "FDW.MusicM.GameBarWidget";

        // Текущее активное соединение с виджетом (канал). Может отсутствовать, если
        // виджет не открыт. Защищаем lock-ом: сервер и рассылка статуса из разных потоков.
        private NamedPipeServerStream _server;
        private StreamWriter _writer;
        private readonly object _connLock = new object();

        // Асинхронная отправка статусов: статусы складываются в канал, а один
        // фоновый воркер сериализует и пишет их в pipe. Ёмкость 1 + DropOldest —
        // серия быстрых обновлений (например, позиция) сворачивается в последнее
        // состояние, и UI-поток НИКОГДА не блокируется на записи в канал.
        private System.Threading.Channels.Channel<object> _sendChannel;
        private Task _sendWorker;

        private CancellationTokenSource _cts;
        private bool _initialized;
        private bool _disposed;
        private bool _subscribedToPlayer;

        /// <summary>Готово ли соединение с виджетом (есть ли активный клиент).</summary>
        public bool IsConnected
        {
            get
            {
                lock (_connLock)
                {
                    return _writer != null;
                }
            }
        }

        /// <summary>
        /// Инициализирует интеграцию: запускает сервер именованного канала и активирует
        /// виджет в Game Bar. Безопасно вызывать из UI-потока при старте приложения.
        /// </summary>
        public async Task InitializeAsync()
        {
            // Ни одна ошибка интеграции не должна ронять основное приложение.
            try
            {
                if (_initialized || _disposed)
                    return;
                _initialized = true;

                _cts = new CancellationTokenSource();

                // Запускаем фоновый воркер асинхронной отправки статусов.
                StartSendWorker();

                // Подписываемся на плеер сразу — статус шлём, когда подключится виджет.
                SubscribeToPlayer();

                Log("Initialize: запускаю Named Pipe сервер, канал=" + PipeName);

                // Сервер именованного канала работает в фоне (accept-loop).
                _ = Task.Run(() => ServerLoopAsync(_cts.Token));

                // Активируем виджет в Game Bar (если пакет виджета установлен).
                await ActivateWidgetAsync();
            }
            catch (Exception)
            {
                // Любая непредвиденная ошибка — глушим, чтобы не сломать запуск.
            }
        }

        /// <summary>
        /// Запускает виджет в Xbox Game Bar. Требует Package Identity основного
        /// приложения (в режиме Unpacked пропускается) и установленного пакета виджета.
        /// </summary>
        private async Task ActivateWidgetAsync()
        {
            // В режиме Unpacked нет идентичности пакета — активация недоступна.
            if (!Packaged.IsPackaged())
                return;

            string widgetFamilyName;
            try
            {
                widgetFamilyName = await FindWidgetPackageFamilyNameAsync();
            }
            catch (Exception)
            {
                return;
            }

            if (string.IsNullOrEmpty(widgetFamilyName))
            {
                // Пакет виджета не установлен — интеграция недоступна.
                return;
            }

            try
            {
                // Формат: ms-gamebar://activate/{PackageFamilyName}!{AppId}/{WidgetId}
                var uri = new Uri($"ms-gamebar://activate/{widgetFamilyName}!{WidgetAppId}/{WidgetExtensionId}");
                await Launcher.LaunchUriAsync(uri);
            }
            catch (Exception)
            {
                // Game Bar может быть недоступен (не запущен) — игнорируем.
            }
        }

        /// <summary>
        /// Находит PackageFamilyName отдельного пакета виджета по его Identity Name.
        /// Возвращает null, если пакет не установлен.
        /// </summary>
        private static Task<string> FindWidgetPackageFamilyNameAsync()
        {
            return Task.Run(() =>
            {
                try
                {
                    var manager = new Windows.Management.Deployment.PackageManager();
                    // FindPackagesForUser("") — пакеты текущего пользователя.
                    var pkg = manager.FindPackagesForUser(string.Empty, WidgetPackageName)
                                      .FirstOrDefault();
                    return pkg?.Id?.FamilyName;
                }
                catch (Exception)
                {
                    return null;
                }
            });
        }

        #region Named Pipe server

        /// <summary>
        /// Бесконечный цикл приёма подключений виджета. Для каждого подключения
        /// поднимаем отдельную задачу чтения команд, а писатель сохраняем для
        /// отправки статуса. Клиентов одновременно не больше одного (виджет один).
        /// </summary>
        private async Task ServerLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                NamedPipeServerStream server = null;
                try
                {
                    // ВАЖНО: виджет — UWP AppContainer, поэтому канал создаём с ACL,
                    // разрешающим доступ пакетам приложений (SID "ALL APPLICATION
                    // PACKAGES"). Без этого подключение клиента зависает/таймаутит.
                    // Максимум 1 экземпляр канала: виджет подключается единственным клиентом.
                    server = NamedPipeServerStreamAcl.Create(
                        PipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous,
                        0,
                        0,
                        CreatePipeSecurity());

                    Log("Server: канал создан, ожидаю подключения виджета...");

                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);

                    Log("Server: виджет подключился!");

                    SetConnection(server);

                    // Отправляем текущее состояние сразу после подключения виджета.
                    SendCurrentStatus();

                    // Читаем команды до разрыва соединения.
                    await ReadCommandsAsync(server, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Штатная остановка сервера.
                    break;
                }
                catch (Exception ex)
                {
                    // Разрыв/ошибка канала — закрываем и ждём новое подключение.
                    Log("ServerLoop: " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    ClearConnection();
                    try { server?.Dispose(); } catch { /* ignore */ }
                }

                // Небольшая пауза, чтобы не крутить цикл вхолостую при мгновенных сбоях.
                try { await Task.Delay(200, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }

        /// <summary>Читает построчные JSON-команды от виджета и исполняет их.</summary>
        private async Task ReadCommandsAsync(NamedPipeServerStream server, CancellationToken token)
        {
            using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
            while (!token.IsCancellationRequested)
            {
                string line;
                try
                {
                    line = await reader.ReadLineAsync().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Канал закрыт клиентом.
                    break;
                }

                if (line == null)
                    break; // Клиент отключился.

                if (string.IsNullOrWhiteSpace(line))
                    continue;

                HandleCommand(line);
            }
        }

        /// <summary>Сохраняет активное соединение для последующей отправки статуса.</summary>
        private void SetConnection(NamedPipeServerStream server)
        {
            lock (_connLock)
            {
                try { _writer?.Dispose(); } catch { /* ignore */ }
                _server = server;
                _writer = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true };
            }
        }

        /// <summary>Сбрасывает активное соединение (клиент отключился).</summary>
        private void ClearConnection()
        {
            lock (_connLock)
            {
                try { _writer?.Dispose(); } catch { /* ignore */ }
                _writer = null;
                _server = null;
            }
        }

        /// <summary>
        /// Формирует ACL для именованного канала: полный доступ текущему пользователю,
        /// а также Read/Write для SID "ALL APPLICATION PACKAGES" (S-1-15-2-1).
        /// Без последнего UWP AppContainer виджета не сможет подключиться к каналу,
        /// созданному full-trust процессом, и подключение зависнет до таймаута.
        /// </summary>
        private static PipeSecurity CreatePipeSecurity()
        {
            var security = new PipeSecurity();

            // Текущий пользователь — полный доступ.
            try
            {
                security.AddAccessRule(new PipeAccessRule(
                    WindowsIdentity.GetCurrent().User,
                    PipeAccessRights.FullControl,
                    AccessControlType.Allow));
            }
            catch { /* ignore */ }

            // SID "ALL APPLICATION PACKAGES" — доступ из UWP-песочницы виджета.
            var appPackages = new SecurityIdentifier("S-1-15-2-1");
            security.AddAccessRule(new PipeAccessRule(
                appPackages,
                PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
                AccessControlType.Allow));

            return security;
        }

        /// <summary>Пишет диагностическую строку в LocalAppData\MusicM_gamebar.log.</summary>
        private static void Log(string text)
        {
            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MusicM");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "gamebar-pipe.log");
                File.AppendAllText(path, $"[{DateTime.Now:O}] {text}\n");
            }
            catch { /* логирование не должно мешать */ }
        }

        #endregion

        #region Player -> Widget (status updates)

        private void SubscribeToPlayer()
        {
            if (_subscribedToPlayer)
                return;
            _subscribedToPlayer = true;

            MediaPlayerService.AudioPlayedChangeEvent += OnPlayerChanged;
            MediaPlayerService.VolumeChanged += OnVolumeChanged;
            MediaPlayerService.PositionChanged += OnPositionChanged;
        }

        private void UnsubscribeFromPlayer()
        {
            if (!_subscribedToPlayer)
                return;
            _subscribedToPlayer = false;

            MediaPlayerService.AudioPlayedChangeEvent -= OnPlayerChanged;
            MediaPlayerService.VolumeChanged -= OnVolumeChanged;
            MediaPlayerService.PositionChanged -= OnPositionChanged;
        }

        private void OnPlayerChanged(object sender, EventArgs e) => SendCurrentStatus();

        private void OnVolumeChanged(object sender, VolumeChangedEventArgs e) => SendCurrentStatus();

        // Позиция меняется очень часто (~несколько раз в секунду). Чтобы не
        // забивать канал, шлём статус не чаще, чем раз в секунду.
        private DateTime _lastPositionSent = DateTime.MinValue;
        private static readonly TimeSpan PositionThrottle = TimeSpan.FromSeconds(1);

        private void OnPositionChanged(object sender, TimeSpan position)
        {
            var now = DateTime.UtcNow;
            if ((now - _lastPositionSent) < PositionThrottle)
                return;
            _lastPositionSent = now;
            SendCurrentStatus();
        }

        /// <summary>
        /// Собирает текущие метаданные плеера и отправляет их в виджет.
        /// Метаданные читаются из <see cref="MediaPlayerService.PlayingTrack"/>
        /// (по образцу <c>TrayPlayerViewModel.RefreshTrackInfo</c>).
        /// </summary>
        public void SendCurrentStatus()
        {
            if (_disposed)
                return;

            var track = MediaPlayerService.PlayingTrack;
            var audio = track?.audio;

            string title = audio?.Title ?? string.Empty;
            string artist = audio?.Artist ?? string.Empty;

            // Обложку передаём строкой URL (не bitmap!). Виджет сам подгрузит картинку.
            var album = audio?.Album;
            string coverUrl = album?.Thumb?.Photo600
                              ?? album?.Thumb?.Photo300
                              ?? album?.Thumb?.Photo270
                              ?? album?.Thumb?.Photo68
                              ?? album?.Thumb?.Photo34
                              ?? string.Empty;

            var session = MediaPlayerService.MediaPlayer?.PlaybackSession;
            bool isPlaying = session?.PlaybackState == Windows.Media.Playback.MediaPlaybackState.Playing;

            double positionSeconds = session?.Position.TotalSeconds ?? 0;
            double durationSeconds = session?.NaturalDuration.TotalSeconds ?? 0;
            if (double.IsNaN(durationSeconds) || double.IsInfinity(durationSeconds))
                durationSeconds = 0;

            bool hasTrack = !string.IsNullOrEmpty(title);

            var status = new WidgetStatus
            {
                Type = "status",
                Title = title,
                Artist = artist,
                CoverUrl = coverUrl,
                IsPlaying = isPlaying,
                HasTrack = hasTrack,
                IsMuted = MediaPlayerService.IsMuted,
                PositionSeconds = positionSeconds,
                DurationSeconds = durationSeconds,
                VolumePercent = Math.Round(MediaPlayerService.Volume * 100)
            };

            SendLine(status);
        }

        /// <summary>
        /// Запускает единственный фоновый воркер, который читает статусы из канала,
        /// сериализует и пишет их в pipe. Воркер живёт до отмены (_cts).
        /// </summary>
        private void StartSendWorker()
        {
            // Ёмкость 1 + DropOldest: при серии быстрых обновлений в канале всегда
            // лежит только самый свежий статус — лишние не накапливаются.
            _sendChannel = System.Threading.Channels.Channel.CreateBounded<object>(
                new System.Threading.Channels.BoundedChannelOptions(1)
                {
                    FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest,
                    SingleReader = true,
                    SingleWriter = false
                });

            _sendWorker = Task.Run(() => SendWorkerLoopAsync(_cts.Token));
        }

        /// <summary>
        /// Фоновый цикл отправки: забирает статус из канала и пишет в канал-пайп.
        /// Всё выполняется вне UI-потока, поэтому запись не может подвиснуть интерфейс.
        /// </summary>
        private async Task SendWorkerLoopAsync(CancellationToken token)
        {
            var reader = _sendChannel.Reader;
            while (!token.IsCancellationRequested)
            {
                object payload;
                try
                {
                    payload = await reader.ReadAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception)
                {
                    continue;
                }

                string json;
                try
                {
                    json = JsonSerializer.Serialize(payload);
                }
                catch (Exception)
                {
                    continue;
                }

                lock (_connLock)
                {
                    if (_writer == null)
                        continue; // Виджет не подключён.
                    try
                    {
                        _writer.WriteLine(json);
                    }
                    catch (Exception)
                    {
                        // Соединение могло закрыться (виджет закрыт Game Bar).
                        try { _writer?.Dispose(); } catch { /* ignore */ }
                        _writer = null;
                    }
                }
            }
        }

        /// <summary>
        /// Ставит статус в очередь на асинхронную отправку. Метод НЕ блокирует
        /// вызывающий (обычно UI) поток: сериализация и запись выполняются
        /// фоновым воркером.
        /// </summary>
        private void SendLine(object payload)
        {
            // Быстро отсекаем случай, когда виджета нет — не плодим работу впустую.
            lock (_connLock)
            {
                if (_writer == null)
                    return;
            }

            try
            {
                _sendChannel?.Writer.TryWrite(payload);
            }
            catch
            {
                // Канал закрыт/утилизирован — игнорируем.
            }
        }

        #endregion

        #region Widget -> Player (commands)

        /// <summary>Разбирает JSON-команду от виджета и выполняет её в UI-потоке.</summary>
        private void HandleCommand(string json)
        {
            string command;
            double value = 0;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("command", out var cmdEl))
                    return;
                command = cmdEl.GetString();

                // Необязательное числовое значение (для Seek/SetVolume).
                if (doc.RootElement.TryGetProperty("value", out var valEl) &&
                    valEl.ValueKind == JsonValueKind.Number)
                {
                    value = valEl.GetDouble();
                }
            }
            catch (Exception)
            {
                // Некорректный JSON — игнорируем.
                return;
            }

            if (string.IsNullOrEmpty(command))
                return;

            // Все действия плеера должны выполняться на UI-потоке.
            var queue = MainWindow.mainWindow?.DispatcherQueue;
            if (queue == null)
                return;

            queue.TryEnqueue(async () =>
            {
                switch (command)
                {
                    case "TogglePlayPause":
                        await MediaPlayerService.TogglePlayPause();
                        break;
                    case "Next":
                        MediaPlayerService.PlayNextTrack();
                        break;
                    case "Previous":
                        MediaPlayerService.PlayPreviousTrack();
                        break;
                    case "Stop":
                        MediaPlayerService.StopPlayback();
                        break;
                    case "SeekBackward":
                        MediaPlayerService.SeekBy(-MediaPlayerService.SeekStepSeconds);
                        break;
                    case "SeekForward":
                        MediaPlayerService.SeekBy(MediaPlayerService.SeekStepSeconds);
                        break;
                    case "VolumeDown":
                        MediaPlayerService.Volume = Math.Max(0.0, MediaPlayerService.Volume - 0.05);
                        break;
                    case "VolumeUp":
                        MediaPlayerService.Volume = Math.Min(1.0, MediaPlayerService.Volume + 0.05);
                        break;
                    case "Seek":
                        SeekTo(value);
                        break;
                    case "SetVolume":
                        MediaPlayerService.Volume = Math.Clamp(value / 100.0, 0.0, 1.0);
                        break;
                    case "ToggleMute":
                        MediaPlayerService.IsMuted = !MediaPlayerService.IsMuted;
                        break;
                    case "CyclePlaybackMode":
                        PlaybackModeService.CycleMode();
                        break;
                }

                // После команды сразу отправляем актуальный статус обратно.
                SendCurrentStatus();
            });
        }

        /// <summary>
        /// Перематывает текущий трек на абсолютную позицию (в секундах).
        /// Значение зажимается в диапазон [0, длительность].
        /// </summary>
        private static void SeekTo(double seconds)
        {
            try
            {
                var session = MediaPlayerService.MediaPlayer?.PlaybackSession;
                if (session == null)
                    return;

                var target = TimeSpan.FromSeconds(Math.Max(0, seconds));

                var duration = session.NaturalDuration;
                if (duration > TimeSpan.Zero && target > duration)
                    target = duration;

                session.Position = target;
            }
            catch (Exception ex)
            {
                Log("SeekTo error: " + ex.Message);
            }
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            try { _cts?.Cancel(); } catch { /* ignore */ }
            UnsubscribeFromPlayer();
            ClearConnection();

            try { _cts?.Dispose(); } catch { /* ignore */ }
            _cts = null;
        }

        #endregion

        /// <summary>Схема статуса, отправляемого в виджет (сериализуется в JSON).</summary>
        private sealed class WidgetStatus
        {
            public string Type { get; set; }
            public string Title { get; set; }
            public string Artist { get; set; }
            public string CoverUrl { get; set; }
            public bool IsPlaying { get; set; }
            public bool HasTrack { get; set; }
            public bool IsMuted { get; set; }
            public double PositionSeconds { get; set; }
            public double DurationSeconds { get; set; }
            public double VolumePercent { get; set; }
        }
    }
}

using FFMediaToolkit;
using FFMediaToolkit.Audio;
using FFMediaToolkit.Decoding;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using VK_UI3.Models;
using VK_UI3.Services.Player;
using VkNet.Model.Attachments;
using Windows.Foundation.Collections;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using WinRT;
using VK_UI3.Services;
using VK_UI3.Visualization;

namespace MusicX.Services.Player.Sources;

using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

public class AudioEqualizer
{
    public class EqualizerBand
    {
        public string Name { get; }
        public float Frequency { get; }
        public float Width { get; }
        public float DefaultGain { get; }
        public float Gain { get; set; }
        public string WidthType { get; }

        public EqualizerBand(string name, float frequency, float width, float defaultGain, string widthType = "h")
        {
            Name = name;
            Frequency = frequency;
            Width = width;
            DefaultGain = defaultGain;
            Gain = defaultGain;
            WidthType = widthType;
        }

        public override string ToString()
        {
            return $"f={Frequency}:width_type={WidthType}:width={Width}:g={Gain}";
        }
    }

    public List<EqualizerBand> Bands { get; } = new List<EqualizerBand>();
    public bool IsEnabled { get; set; } = true;

    public AudioEqualizer()
    {
        InitializeDefaultBands();
    }

    private void InitializeDefaultBands()
    {
        Bands.Add(new EqualizerBand("30Hz", 30f, 25f, 0f));
        Bands.Add(new EqualizerBand("60Hz", 60f, 40f, 0f));
        Bands.Add(new EqualizerBand("80Hz", 80f, 60f, 0f));
        Bands.Add(new EqualizerBand("120Hz", 120f, 80f, 0f));
        Bands.Add(new EqualizerBand("250Hz", 250f, 100f, 0f));
        Bands.Add(new EqualizerBand("400Hz", 400f, 150f, 0f));
        Bands.Add(new EqualizerBand("600Hz", 600f, 200f, 0f));
        Bands.Add(new EqualizerBand("1kHz", 1000f, 300f, 0f));
        Bands.Add(new EqualizerBand("2.5kHz", 2500f, 600f, 0f));
        Bands.Add(new EqualizerBand("4kHz", 4000f, 1000f, 0f));
        Bands.Add(new EqualizerBand("6kHz", 6000f, 1500f, 0f));
        Bands.Add(new EqualizerBand("8kHz", 8000f, 2000f, 0f));
        Bands.Add(new EqualizerBand("10kHz", 10000f, 3000f, 0f));
        Bands.Add(new EqualizerBand("12kHz", 12000f, 4000f, 0f));
        Bands.Add(new EqualizerBand("16kHz", 16000f, 5000f, 0f));
    }

    public void SetBandGain(string name, float gain)
    {
        var band = Bands.Find(b => b.Name == name);
        if (band != null)
        {
            band.Gain = Math.Clamp(gain, -15f, 15f);
        }
    }

    public void ResetAllBands()
    {
        foreach (var band in Bands)
        {
            band.Gain = band.DefaultGain;
        }
    }

    public string GetFFmpegFilterString()
    {
        if (!IsEnabled)
            return string.Empty;

        List<string> activeFilters = new List<string>();

        foreach (var band in Bands)
        {
            if (Math.Abs(band.Gain) > 0.01f)
            {
                activeFilters.Add($"equalizer={band.ToString()}");
            }
        }

        return activeFilters.Count > 0
            ? string.Join(",", activeFilters)
            : string.Empty;
    }

    public void ApplyPreset(string presetName)
    {
        ResetAllBands();
    }
}

public abstract class MediaSourceBase : ITrackMediaSource
{
    // ВАЖНО: семафор НЕ именованный. Раньше был "MusicX_FFmpegSemaphore" —
    // межпроцессный, и при запуске второго экземпляра приложения (или «зависшем»
    // захвате) открытие/чтение кадров ждало до таймаута (5–10 с), что выглядело
    // как долгое кеширование. Теперь семафор только внутрипроцессный.
    private static readonly Semaphore FFmpegSemaphore = new(1, 1);

    protected static MediaOptions GetMediaOptions()
    {
        var settings = FfmpegSettingsManager.GetSettingsDictionary();
        
        var mediaOptions = new MediaOptions
        {
            StreamsToLoad = MediaMode.Audio,
            AudioSampleFormat = SampleFormat.SignedWord,
            DemuxerOptions =
            {
                FlagDiscardCorrupt = false,
                FlagEnableFastSeek = true,
                SeekToAny = true,
                PrivateOptions = new System.Collections.Generic.Dictionary<string, string>()
            }
        };

        // Применяем настройки из базы данных
        foreach (var setting in settings)
        {
            mediaOptions.DemuxerOptions.PrivateOptions[setting.Key] = setting.Value;
        }

        // Убеждаемся, что все стандартные настройки присутствуют
        EnsureDefaultSettings(mediaOptions.DemuxerOptions.PrivateOptions);

        return mediaOptions;
    }

    private static void EnsureDefaultSettings(System.Collections.Generic.Dictionary<string, string> privateOptions)
    {
        // Добавляем стандартные значения, если они отсутствуют
        var defaultSettings = FfmpegSettingsManager.DefaultSettings;
        foreach (var defaultSetting in defaultSettings)
        {
            if (!privateOptions.ContainsKey(defaultSetting.Key))
            {
                privateOptions[defaultSetting.Key] = defaultSetting.Value;
            }
        }
    }

    [Obsolete("Используйте GetMediaOptions() для получения настроек с учетом пользовательских конфигураций")]
    protected static readonly MediaOptions MediaOptions = CreateDefaultMediaOptions();

    private static MediaOptions CreateDefaultMediaOptions()
    {
        var options = new MediaOptions
        {
            StreamsToLoad = MediaMode.Audio,
            AudioSampleFormat = SampleFormat.SignedWord,
            DemuxerOptions =
            {
                FlagDiscardCorrupt = false,
                FlagEnableFastSeek = true,
                SeekToAny = true,
                PrivateOptions = new System.Collections.Generic.Dictionary<string, string>()
            }
        };

        // Единый источник значений по умолчанию — FfmpegSettingsManager.DefaultSettings.
        foreach (var defaultSetting in FfmpegSettingsManager.DefaultSettings)
        {
            options.DemuxerOptions.PrivateOptions[defaultSetting.Key] = defaultSetting.Value;
        }

        return options;
    }

    public abstract Task<bool> OpenWithMediaPlayerAsync(MediaPlayer player, Audio track, CancellationToken cancellationToken = default, AudioEqualizer equalizer = null);

    protected static MediaPlaybackItem CreateMediaPlaybackItem(MediaFile file)
    {
        System.Diagnostics.Debug.WriteLine("[FFMedia] CreateMediaPlaybackItem started");
        var streamingSource = CreateFFMediaStreamSource(file);
        var mediaPlaybackItem = new MediaPlaybackItem(MediaSource.CreateFromMediaStreamSource(streamingSource));
        System.Diagnostics.Debug.WriteLine("[FFMedia] CreateMediaPlaybackItem completed");
        return mediaPlaybackItem;
    }

    public static MediaStreamSource CreateFFMediaStreamSource(string url)
    {
        return CreateFFMediaStreamSource(MediaFile.Open(url));
    }

    public static MediaStreamSource CreateFFMediaStreamSource(MediaFile file, MediaPlayer? player = null)
    {
        if (file == null)
        {
            Debug.WriteLine("[FFMedia] MediaFile.Open вернул null.");
            throw new ArgumentNullException(nameof(file), "MediaFile.Open вернул null.");
        }

        var properties =
            AudioEncodingProperties.CreatePcm((uint)file.Audio.Info.SampleRate, (uint)file.Audio.Info.NumChannels, 16);

        var streamingSource = new MediaStreamSource(new AudioStreamDescriptor(properties))
        {
            CanSeek = true,
            IsLive = false,
            Duration = file.Audio.Info.Duration
            // BufferTime свойство не поддерживается в этой версии MediaStreamSource
        };

        var position = TimeSpan.Zero;
        var isBuffering = false;
        var lastSampleTime = DateTime.Now;
        var bufferThreshold = TimeSpan.FromSeconds(0.5);
        var consecutiveErrors = 0;
        var maxConsecutiveErrors = 3;

        streamingSource.Starting += (_, args) =>
        {
            try
            {
                position = args.Request.StartPosition == TimeSpan.Zero
                    ? file.Info.StartTime
                    : args.Request.StartPosition.GetValueOrDefault();

                Debug.WriteLine($"[FFMedia] Starting playback at position: {position}");

                // Старт/перемотка — сбрасываем буфер визуализации волны.
                AudioWaveformTracker.Clear();

                args.Request.SetActualStartPosition(position);
                consecutiveErrors = 0;

                // Короткий таймаут: при переключении треков старый и новый источники
                // конкурируют за семафор. Долгое ожидание (10 с) блокировало старт
                // нового трека. Пропуск кадра на старте не критичен — плеер запросит
                // его повторно.
                var swSem = Stopwatch.StartNew();
                bool gotSem = FFmpegSemaphore.WaitOne(TimeSpan.FromSeconds(1));
                Debug.WriteLine($"[FFMediaTiming] Starting: semaphore wait {swSem.ElapsedMilliseconds}ms (got={gotSem})");
                if (gotSem)
                {
                    try
                    {
                        var swFrame = Stopwatch.StartNew();
                        file.Audio.GetFrame(position);
                        Debug.WriteLine($"[FFMediaTiming] Starting: GetFrame took {swFrame.ElapsedMilliseconds}ms");
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[FFMedia] Error in Starting event: {ex.Message}");
                    }
                    finally
                    {
                        FFmpegSemaphore.Release();
                    }
                }
                else
                {
                    Debug.WriteLine("[FFMedia] Starting: semaphore busy, skipping initial frame");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[FFMedia] Starting event error: {ex.Message}");
            }
        };

        streamingSource.Closed += (_, _) =>
        {
            Debug.WriteLine("[FFMedia] MediaStreamSource closed, disposing file");
            // ВАЖНО: раньше здесь было WaitOne(10 с). При окончании трека закрытие
            // источника синхронно ждало семафор до 10 секунд, если его держал новый
            // (или «зависший») источник — отсюда долгая пауза перед следующим треком.
            // Теперь ждём коротко; если семафор занят — освобождаем файл без него
            // (Dispose потокобезопасен относительно проверки IsDisposed ниже).
            var swClosed = Stopwatch.StartNew();
            bool acquired = FFmpegSemaphore.WaitOne(TimeSpan.FromSeconds(1));
            Debug.WriteLine($"[FFMediaTiming] Closed: semaphore wait {swClosed.ElapsedMilliseconds}ms (acquired={acquired})");
            try
            {
                if (!file.IsDisposed)
                {
                    var swDispose = Stopwatch.StartNew();
                    file.Dispose();
                    Debug.WriteLine($"[FFMedia] File disposed successfully ({swDispose.ElapsedMilliseconds}ms)");
                }
                else
                {
                    Debug.WriteLine("[FFMedia] File was already disposed");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[FFMedia] Error disposing file: {ex.Message}");
            }
            finally
            {
                if (acquired)
                {
                    FFmpegSemaphore.Release();
                }
            }
        };

        int sampleCount = 0;
        streamingSource.SampleRequested += (_, args) =>
        {
            var swSample = Stopwatch.StartNew();
            bool gotSem = FFmpegSemaphore.WaitOne(TimeSpan.FromSeconds(1));
            if (sampleCount == 0)
            {
                Debug.WriteLine($"[FFMediaTiming] FIRST SampleRequested: semaphore wait {swSample.ElapsedMilliseconds}ms (got={gotSem})");
            }
            if (!gotSem)
            {
                Debug.WriteLine("[FFMedia] Timeout waiting for FFmpeg semaphore");
                args.Request.Sample = null;
                return;
            }

            try
            {
                if (file.IsDisposed)
                {
                    Debug.WriteLine("[FFMedia] File is disposed, cannot get sample");
                    args.Request.Sample = null;
                    return;
                }

                var swProcess = Stopwatch.StartNew();
                var array = ProcessSample();
                if (sampleCount == 0)
                {
                    Debug.WriteLine($"[FFMediaTiming] FIRST ProcessSample took {swProcess.ElapsedMilliseconds}ms (bytes={array?.Length ?? 0})");
                }
                if (array != null && array.Length > 0)
                {
                    sampleCount++;
                    var sample = MediaStreamSample.CreateFromBuffer(array.AsBuffer(), position);
                    var sampleDuration = CalculateSampleDuration(array.Length, properties);
                    sample.Duration = sampleDuration;

                    args.Request.Sample = sample;

                    lastSampleTime = DateTime.Now;
                    isBuffering = false;
                    consecutiveErrors = 0;

                    // Если был на паузе из-за буферизации — продолжаем воспроизведение
                    if (player?.PlaybackSession?.PlaybackState == MediaPlaybackState.Paused)
                    {
                        Debug.WriteLine("[FFMedia] Resuming playback after buffering");
                        player.Play();
                    }
                }
                else
                {
                    // Нет данных
                    args.Request.Sample = null;
                    consecutiveErrors++;

                    // Проверяем, не зависли ли мы в буферизации
                    if (DateTime.Now - lastSampleTime > bufferThreshold && !isBuffering)
                    {
                        isBuffering = true;
                        Debug.WriteLine($"[FFMedia] Buffering detected at position: {position}, consecutive errors: {consecutiveErrors}");

                        // Если слишком много ошибок подряд, пытаемся восстановиться
                        if (consecutiveErrors >= maxConsecutiveErrors)
                        {
                            Debug.WriteLine($"[FFMedia] Attempting recovery after {consecutiveErrors} consecutive errors");
                            TryRecoverFromBuffering(player, file, ref position);
                            consecutiveErrors = 0;
                        }
                    }

                    // Ставим на паузу, если проигрыватель все еще играет
                    if (player?.PlaybackSession?.PlaybackState == MediaPlaybackState.Playing)
                    {
                        Debug.WriteLine("[FFMedia] Pausing playback due to buffering");
                        player.Pause();
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[FFMedia] Error in SampleRequested: {ex.Message}");
                args.Request.Sample = null;
                consecutiveErrors++;
            }
            finally
            {
                FFmpegSemaphore.Release();
            }
        };

        byte[]? ProcessSample()
        {
            AudioData frame;
            int retryCount = 0;
            // Раньше было 8 ретраев с растущим сном (до ~1.8 с на один сэмпл) — при
            // старте сетевого потока это давало заметную задержку. Сокращено до 5 с
            // короткими паузами: пропущенный сэмпл не «замораживает» воспроизведение.
            const int maxRetries = 5;

            while (retryCount < maxRetries)
            {
                try
                {
                    if (!file.Audio.TryGetNextFrame(out frame))
                    {
                        // Проверяем, не достигли ли мы конца потока
                        if (file.Audio.Position >= file.Audio.Info.Duration - TimeSpan.FromMilliseconds(500))
                        {
                            Debug.WriteLine("[FFMedia] End of stream reached");
                            return null;
                        }

                        // Короткая пауза перед повтором (данные ещё качаются из сети).
                        retryCount++;
                        if (retryCount < maxRetries)
                        {
                            Debug.WriteLine($"[FFMedia] No frame available, retry {retryCount}/{maxRetries}");
                            Thread.Sleep(20);
                            continue;
                        }

                        Debug.WriteLine("[FFMedia] Could not get frame after retries");
                        return null;
                    }

                    position = file.Audio.Position;

                    // Успешно получили кадр
                    var blockSize = frame.NumSamples * Unsafe.SizeOf<short>();
                    var array = new byte[frame.NumChannels * blockSize];

                    var destSpan = MemoryMarshal.Cast<byte, short>(array);
                    frame.GetChannelData<short>(0).CopyTo(destSpan);

                    // Отдаём семплы в визуализатор: пик привязывается к таймкоду
                    // кадра, а UI читает его по текущей позиции плеера (см. AudioVisualizer).
                    AudioWaveformTracker.PushSamples(position, destSpan);

                    frame.Dispose();

                    return array;
                }
                catch (EndOfStreamException)
                {
                    Debug.WriteLine("[FFMedia] End of stream exception");
                    return null;
                }
                catch (FFmpegException ex) when (ex.ErrorCode == -541478725) // AVERROR_EOF
                {
                    Debug.WriteLine("[FFMedia] FFmpeg EOF error");
                    return null;
                }
                catch (FFmpegException ex) when (ex.ErrorCode == -1094995529) // AVERROR(EAGAIN)
                {
                    retryCount++;
                    Debug.WriteLine($"[FFMedia] Resource temporarily unavailable, retry {retryCount}/{maxRetries}");
                    if (retryCount >= maxRetries)
                    {
                        Debug.WriteLine("[FFMedia] Max retries reached for EAGAIN");
                        return null;
                    }
                    // EAGAIN — штатная ситуация при сетевом стриме: короткая пауза.
                    Thread.Sleep(20);
                    continue;
                }
                catch (Exception ex)
                {
                    retryCount++;
                    Debug.WriteLine($"[FFMedia] Error getting frame (retry {retryCount}/{maxRetries}): {ex.Message}");
                    if (retryCount >= maxRetries)
                    {
                        Debug.WriteLine("[FFMedia] Max retries reached");
                        return null;
                    }

                    Thread.Sleep(50);
                }
            }

            return null;
        }

        return streamingSource;
    }

    private static TimeSpan CalculateSampleDuration(int bufferSize, AudioEncodingProperties properties)
    {
        try
        {
            var bytesPerSecond = properties.Bitrate / 8;
            if (bytesPerSecond > 0)
            {
                var durationSeconds = bufferSize / (double)bytesPerSecond;
                return TimeSpan.FromSeconds(durationSeconds);
            }
        }
        catch
        {
        }

        return TimeSpan.FromSeconds(0.1);
    }

    private static void TryRecoverFromBuffering(MediaPlayer? player, MediaFile file, ref TimeSpan position)
    {
        if (player == null || file == null || file.IsDisposed)
            return;

        Debug.WriteLine($"[FFMedia] Attempting recovery at position: {position}");

        try
        {
            // Пытаемся сделать seek для сброса состояния декодера
            FFmpegSemaphore.WaitOne(TimeSpan.FromSeconds(5));

            try
            {
                // Сохраняем текущую позицию
                var currentPosition = position;

                // Пытаемся получить кадр с текущей позиции
                var testFrame = file.Audio.GetFrame(currentPosition);
                testFrame.Dispose();

                Debug.WriteLine($"[FFMedia] Recovery successful with direct frame get");

                Thread.Sleep(100);
            }
            catch (Exception seekEx)
            {
                Debug.WriteLine($"[FFMedia] Direct frame get failed: {seekEx.Message}");

                // Если прямой seek не сработал, попробуем получить следующий кадр
                if (file.Audio.TryGetNextFrame(out var nextFrame))
                {
                    nextFrame.Dispose();
                    Debug.WriteLine("[FFMedia] Recovery with TryGetNextFrame successful");
                }
                else
                {
                    Debug.WriteLine("[FFMedia] Could not get next frame for recovery");
                }
            }
            finally
            {
                FFmpegSemaphore.Release();
            }

            // Даем время на восстановление сети
            Thread.Sleep(200);

            // Возобновляем воспроизведение если возможно
            if (player.PlaybackSession.PlaybackState != MediaPlaybackState.Playing)
            {
                player.Play();
                Debug.WriteLine("[FFMedia] Playback resumed after recovery attempt");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[FFMedia] Recovery error: {ex.Message}");
        }
    }

    public static Task<FFmpegInteropX.FFmpegMediaSource> CreateWinRtMediaSource(Audio data, IReadOnlyDictionary<string, string>? customOptions = null, CancellationToken cancellationToken = default)
    {
        return CreateWinRtMediaSource(ResolveStreamUrl(data), customOptions, cancellationToken);
    }

    /// <summary>
    /// Определяет URL потока трека согласно выбранному режиму воспроизведения.
    /// При отсутствии выбранного формата возвращает первый доступный.
    /// </summary>
    public static string ResolveStreamUrl(Audio data, PlaybackType? requested = null)
    {
        var resolved = Resolve(data, requested);

        return resolved?.Url?.ToString();
    }

    private static bool? _ffmpegAvailableCache;

    /// <summary>
    /// Кэшированная проверка наличия FFmpeg. Раньше <c>CheckFFmpeg().IsExist()</c>
    /// вызывался на каждом Resolve (горячий путь переключения треков) и мог
    /// «дёргаться» — из-за этого поведение было недетерминированным.
    /// Сбросить кэш можно через <see cref="InvalidateFfmpegCache"/>.
    /// </summary>
    public static bool IsFfmpegAvailable()
    {
        if (_ffmpegAvailableCache.HasValue)
            return _ffmpegAvailableCache.Value;

        try
        {
            _ffmpegAvailableCache = new VK_UI3.DownloadTrack.CheckFFmpeg().IsExist();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Playback] FFmpeg availability check failed: {ex.Message}");
            _ffmpegAvailableCache = false;
        }

        return _ffmpegAvailableCache.Value;
    }

    /// <summary>Сбрасывает кэш доступности FFmpeg (например, после установки FFmpeg).</summary>
    public static void InvalidateFfmpegCache() => _ffmpegAvailableCache = null;

    /// <summary>
    /// Выбирает поток трека с учётом настроек и доступности FFmpeg.
    /// </summary>
    public static ResolvedStream Resolve(Audio data, PlaybackType? requested = null)
    {
        var mode = requested ?? PlaybackTypeHelper.GetSelected();

        bool ffmpegAvailable = IsFfmpegAvailable();

        var resolved = AudioPlaybackResolver.Resolve(data, mode, ffmpegAvailable);

        Debug.WriteLine($"[Playback] Requested={mode}, actual={resolved.ActualType}, fallback={resolved.IsFallback}, " +
                        $"url={resolved.Url?.Host}/{resolved.StreamType} {resolved.FallbackReason}");

        return resolved;
    }

    public static Task<FFmpegInteropX.FFmpegMediaSource> CreateWinRtMediaSource(string sourceUrl, IReadOnlyDictionary<string, string>? customOptions = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceUrl))
            throw new ArgumentException("Не удалось определить URL потока для воспроизведения", nameof(sourceUrl));

        var mediaOptions = GetMediaOptions();
        var options = new PropertySet();

        foreach (var option in mediaOptions.DemuxerOptions.PrivateOptions)
        {
            if (option.Key != null && option.Value != null)
                options.Add(option.Key, option.Value);
        }

        if (!mediaOptions.DemuxerOptions.FlagDiscardCorrupt)
            options.Add("err_detect", "ignore_err");


        if (customOptions != null)
            foreach (var (key, value) in customOptions)
                if (key != null && value != null)
                    options[key] = value;


        return FFmpegInteropX.FFmpegMediaSource.CreateFromUriAsync(sourceUrl, new()
        {
            FFmpegOptions = options,
            General =
            {
                ReadAheadBufferEnabled = true,
                SkipErrors = uint.MaxValue,
                KeepMetadataOnMediaSourceClosed = false
                // BufferTime не поддерживается в GeneralConfig
            }
        }).AsTask(cancellationToken);
    }

    /// <summary>
    /// Держит ссылку на источник (FFmpeg) до смены источника плеера.
    /// <para>
    /// ВАЖНО: подписка на <see cref="MediaPlayer.SourceChanged"/> должна быть ровно одна
    /// на источник. Раньше каждый вызов подписывал новый обработчик, а отписывался он
    /// только при следующей смене источника — при быстрой смене треков (микс) обработчики
    /// накапливались и освобождали чужие (ещё используемые) объекты, из-за чего
    /// воспроизведение «отваливалось».
    /// </para>
    /// </summary>
    protected static void RegisterSourceObjectReference(MediaPlayer player, IWinRTObject rtObject)
    {
        Debug.WriteLine("[FFMedia] Registering source object reference");
        GC.SuppressFinalize(rtObject.NativeObject);

        // Флаг нужен, чтобы освободить объект ровно один раз:
        // подписка снимается при первом же SourceChanged либо при Dispose плеера.
        int disposed = 0;

        void PlayerOnSourceChanged(MediaPlayer sender, object args)
        {
            if (Interlocked.Exchange(ref disposed, 1) == 1)
                return;

            player.SourceChanged -= PlayerOnSourceChanged;

            // ВАЖНО: не освобождаем rtObject прямо в обработчике.
            // SourceChanged приходит и при переходе на новый источник, и при
            // Source = null. В этот момент MediaPlayer (и FFMediaToolkit внутри)
            // ещё держит ссылку на объект — немедленный Dispose давал гонку и
            // ошибку 0xC00D36B6 (MF_E_NOT_INITIALIZED) в логе.
            // Откладываем освобождение, чтобы плеер успел отпустить ссылку.
            Debug.WriteLine("[FFMedia] Player source changed, scheduling delayed dispose of rtObject");
            _ = Task.Delay(SourceObjectDisposeDelay).ContinueWith(_ =>
            {
                try
                {
                    if (rtObject is IDisposable disposable)
                    {
                        disposable.Dispose();
                        Debug.WriteLine("[FFMedia] rtObject disposed (delayed)");
                    }
                    else
                    {
                        GC.ReRegisterForFinalize(rtObject);
                        Debug.WriteLine("[FFMedia] rtObject re-registered for finalization");
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[FFMedia] delayed dispose error: {ex.Message}");
                }
            }, TaskScheduler.Default);
        }

        player.SourceChanged += PlayerOnSourceChanged;
    }

    /// <summary>
    /// Задержка перед освобождением rtObject после смены источника:
    /// даёт MediaPlayer время отпустить нативные ссылки (иначе — 0xC00D36B6).
    /// </summary>
    private static readonly TimeSpan SourceObjectDisposeDelay = TimeSpan.FromMilliseconds(750);
}
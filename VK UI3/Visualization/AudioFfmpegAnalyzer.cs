using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FFmpeg.AutoGen;

namespace VK_UI3.Visualization
{
    /// <summary>
    /// Разделяемый спектр громкости между потоком-анализатором и UI-визуализатором.
    /// <see cref="Bands"/> — массив уровней по частотным полосам (0..1),
    /// <see cref="CurrentPeak"/> — общий пик (для совместимости).
    /// </summary>
    public static class RealtimeAudioMeter
    {
        /// <summary>Число частотных полос (фиксированные столбики спектра).</summary>
        public const int BandCount = 16;

        private static readonly float[] _bands = new float[BandCount];
        private static float _currentPeak;

        public static float CurrentPeak => Volatile.Read(ref _currentPeak);

        /// <summary>
        /// Копирует текущие уровни полос в <paramref name="destination"/>
        /// (длина должна быть не меньше <see cref="BandCount"/>).
        /// </summary>
        public static void CopyBands(float[] destination)
        {
            if (destination == null)
                return;

            int n = Math.Min(destination.Length, BandCount);
            for (int i = 0; i < n; i++)
                destination[i] = Volatile.Read(ref _bands[i]);
        }

        public static void UpdateBands(float[] values, int count, float peak)
        {
            int n = Math.Min(count, BandCount);
            for (int i = 0; i < n; i++)
                Volatile.Write(ref _bands[i], values[i]);

            Volatile.Write(ref _currentPeak, peak);
        }

        public static void Clear()
        {
            for (int i = 0; i < BandCount; i++)
                Volatile.Write(ref _bands[i], 0f);
            Volatile.Write(ref _currentPeak, 0f);
        }
    }

    /// <summary>
    /// Анализ спектра потока через <b>FFmpeg.AutoGen</b> (libavformat/libavcodec),
    /// тем же способом, что и скачивание треков (см. FFMediaToolkit.FFmpegTrackDownloader).
    ///
    /// В системе НЕТ <c>ffmpeg.exe</c> — есть только DLL (avcodec-61.dll и т.п.).
    ///
    /// Спектр считается без FFT: кадр прогоняется через набор полосовых
    /// biquad-фильтров (по одному на полосу), для каждой полосы берётся RMS.
    /// Так получаем N независимых столбиков «уровень частоты» вместо бегущей волны.
    ///
    /// Синхронизация со звуком: пакеты обрабатываются на «реальной» скорости —
    /// перед обработкой кадра ждём до его таймкода (pts * time_base).
    /// </summary>
    public static class AudioFfmpegAnalyzer
    {
        // Границы спектра и добротность полос.
        private const double MinFreq = 40.0;
        private const double MaxFreq = 16000.0;
        private const double BandQ = 1.0;

        private static CancellationTokenSource _cts;
        private static readonly object _lock = new();
        private static string _currentUrl;

        // Состояние полосовых фильтров (пересоздаётся на каждый трек).
        private static BiquadBand[] _bands;
        private static readonly float[] _bandScratch = new float[RealtimeAudioMeter.BandCount];

        /// <summary>Запускает анализ указанного URL (перезапускает при смене).</summary>
        public static void SetTrack(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                Stop();
                return;
            }

            lock (_lock)
            {
                if (string.Equals(_currentUrl, url, StringComparison.Ordinal))
                    return;

                _currentUrl = url;
                StopInternal();

                _cts = new CancellationTokenSource();
                var token = _cts.Token;
                _ = Task.Run(() => DecodeLoop(url, token), token);
            }
        }

        public static void Stop()
        {
            lock (_lock)
            {
                _currentUrl = null;
                StopInternal();
            }
            RealtimeAudioMeter.Clear();
        }

        private static void StopInternal()
        {
            try { _cts?.Cancel(); } catch { /* ignore */ }
            _cts = null;
        }

        private static unsafe void DecodeLoop(string url, CancellationToken token)
        {
            AVFormatContext* formatContext = null;
            AVCodecContext* codecContext = null;
            AVPacket* packet = null;
            AVFrame* frame = null;
            AVDictionary* options = null;

            try
            {
                ffmpeg.avformat_network_init();

                string userAgent = GetSetting("user_agent", "MusicM Player");
                ffmpeg.av_dict_set(&options, "user_agent", userAgent, 0);

                if (ffmpeg.avformat_open_input(&formatContext, url, null, &options) != 0)
                {
                    Debug.WriteLine("[AudioFfmpegAnalyzer] avformat_open_input failed");
                    return;
                }

                if (ffmpeg.avformat_find_stream_info(formatContext, null) < 0)
                {
                    Debug.WriteLine("[AudioFfmpegAnalyzer] find_stream_info failed");
                    return;
                }

                int audioStreamIndex = -1;
                for (int i = 0; i < formatContext->nb_streams; i++)
                {
                    if (formatContext->streams[i]->codecpar->codec_type == AVMediaType.AVMEDIA_TYPE_AUDIO)
                    {
                        audioStreamIndex = i;
                        break;
                    }
                }

                if (audioStreamIndex == -1)
                {
                    Debug.WriteLine("[AudioFfmpegAnalyzer] no audio stream");
                    return;
                }

                AVCodecParameters* codecPar = formatContext->streams[audioStreamIndex]->codecpar;
                AVCodec* codec = ffmpeg.avcodec_find_decoder(codecPar->codec_id);
                if (codec == null)
                {
                    Debug.WriteLine("[AudioFfmpegAnalyzer] decoder not found");
                    return;
                }

                codecContext = ffmpeg.avcodec_alloc_context3(codec);
                if (ffmpeg.avcodec_parameters_to_context(codecContext, codecPar) < 0 ||
                    ffmpeg.avcodec_open2(codecContext, codec, null) < 0)
                {
                    Debug.WriteLine("[AudioFfmpegAnalyzer] codec open failed");
                    return;
                }

                int sampleRate = codecContext->sample_rate > 0 ? codecContext->sample_rate : 44100;
                _bands = BiquadBand.CreateBank(RealtimeAudioMeter.BandCount, MinFreq, MaxFreq, sampleRate, BandQ);

                AVRational timeBase = formatContext->streams[audioStreamIndex]->time_base;

                packet = ffmpeg.av_packet_alloc();
                frame = ffmpeg.av_frame_alloc();

                var clock = Stopwatch.StartNew();
                double startPtsSeconds = -1;
                bool firstFrame = true;

                while (!token.IsCancellationRequested && ffmpeg.av_read_frame(formatContext, packet) >= 0)
                {
                    if (packet->stream_index != audioStreamIndex)
                    {
                        ffmpeg.av_packet_unref(packet);
                        continue;
                    }

                    if (ffmpeg.avcodec_send_packet(codecContext, packet) < 0)
                    {
                        ffmpeg.av_packet_unref(packet);
                        continue;
                    }

                    ffmpeg.av_packet_unref(packet);

                    while (ffmpeg.avcodec_receive_frame(codecContext, frame) == 0)
                    {
                        // Троттлинг по таймкоду кадра — синхронизация со звуком.
                        if (frame->best_effort_timestamp != ffmpeg.AV_NOPTS_VALUE)
                        {
                            double ptsSeconds = frame->best_effort_timestamp * ffmpeg.av_q2d(timeBase);
                            if (startPtsSeconds < 0)
                                startPtsSeconds = ptsSeconds;

                            double targetMs = (ptsSeconds - startPtsSeconds) * 1000.0;
                            double waitMs = targetMs - clock.Elapsed.TotalMilliseconds;
                            if (waitMs > 2)
                                Thread.Sleep((int)Math.Min(waitMs, 200));
                        }

                        AnalyzeFrameSpectrum(frame, sampleRate);

                        if (firstFrame)
                        {
                            Debug.WriteLine($"[AudioFfmpegAnalyzer] first frame: fmt={frame->format}, " +
                                            $"ch={frame->ch_layout.nb_channels}, sr={sampleRate}");
                            firstFrame = false;
                        }

                        ffmpeg.av_frame_unref(frame);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioFfmpegAnalyzer] DecodeLoop error: {ex.Message}");
            }
            finally
            {
                if (frame != null) ffmpeg.av_frame_free(&frame);
                if (packet != null) ffmpeg.av_packet_free(&packet);
                if (codecContext != null) ffmpeg.avcodec_free_context(&codecContext);
                if (formatContext != null) ffmpeg.avformat_close_input(&formatContext);
                if (options != null) ffmpeg.av_dict_free(&options);
                ffmpeg.avformat_network_deinit();

                RealtimeAudioMeter.Clear();
            }
        }

        /// <summary>
        /// Считает RMS по каждой частотной полосе для декодированного кадра
        /// и публикует уровни в <see cref="RealtimeAudioMeter"/>.
        /// </summary>
        private static unsafe void AnalyzeFrameSpectrum(AVFrame* frame, int sampleRate)
        {
            int nbSamples = frame->nb_samples;
            int channels = frame->ch_layout.nb_channels;
            if (nbSamples <= 0 || channels <= 0 || _bands == null)
                return;

            var fmt = (AVSampleFormat)frame->format;
            bool planar = ffmpeg.av_sample_fmt_is_planar(fmt) != 0;

            // Сбрасываем накопители RMS для этого кадра.
            for (int b = 0; b < _bands.Length; b++)
                _bands[b].ResetFrameRms();

            float overallPeak = 0f;

            // Обрабатываем каждый семпл: смешиваем каналы в моно и гоним через фильтры.
            for (int s = 0; s < nbSamples; s++)
            {
                float mono = 0f;
                for (int ch = 0; ch < channels; ch++)
                    mono += ReadSample(frame, fmt, planar, ch, s, channels);
                mono /= channels;

                float abs = mono < 0 ? -mono : mono;
                if (abs > overallPeak) overallPeak = abs;

                for (int b = 0; b < _bands.Length; b++)
                {
                    float filtered = _bands[b].Process(mono);
                    _bands[b].AccumulateRms(filtered);
                }
            }

            // Публикуем уровни полос (RMS с лёгким усилением для выразительности).
            int n = _bands.Length;
            for (int b = 0; b < n; b++)
            {
                float rms = _bands[b].GetFrameRms();
                // Нормализация и усиление: RMS обычно мал, поэтому sqrt + гейн.
                float level = (float)Math.Sqrt(Math.Min(1f, rms * 8f));
                _bandScratch[b] = level > 1f ? 1f : level;
            }

            if (overallPeak > 1f) overallPeak = 1f;
            RealtimeAudioMeter.UpdateBands(_bandScratch, n, overallPeak);
        }

        /// <summary>Читает семпл канала как float (-1..1).</summary>
        private static unsafe float ReadSample(AVFrame* frame, AVSampleFormat fmt, bool planar, int channel, int index, int channels)
        {
            // extended_data — byte**, индексируется int (frame->data — fixed-массив,
            // у которого индекс ожидается uint, что даёт ошибку приведения).
            byte** data = frame->extended_data;
            byte* basePtr = data[planar ? channel : 0];
            if (basePtr == null)
                return 0f;

            int idx = planar ? index : index * channels + channel;

            switch (fmt)
            {
                case AVSampleFormat.AV_SAMPLE_FMT_FLT:
                case AVSampleFormat.AV_SAMPLE_FMT_FLTP:
                    return ((float*)basePtr)[idx];

                case AVSampleFormat.AV_SAMPLE_FMT_S16:
                case AVSampleFormat.AV_SAMPLE_FMT_S16P:
                    return ((short*)basePtr)[idx] / 32768f;

                case AVSampleFormat.AV_SAMPLE_FMT_S32:
                case AVSampleFormat.AV_SAMPLE_FMT_S32P:
                    return (float)(((int*)basePtr)[idx] / 2147483648.0);

                default:
                    return 0f;
            }
        }

        private static string GetSetting(string key, string fallback)
        {
            try
            {
                var settings = VK_UI3.Services.FfmpegSettingsManager.GetSettingsDictionary();
                if (settings != null && settings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                    return value;
            }
            catch { /* используем дефолт */ }
            return fallback;
        }

        /// <summary>
        /// Полосовой biquad-фильтр (RBJ bandpass, constant skirt gain).
        /// Хранит состояние для потоковой обработки семпл за семплом.
        /// </summary>
        private sealed class BiquadBand
        {
            private readonly double _b0, _b1, _b2, _a1, _a2;
            private double _x1, _x2, _y1, _y2;

            private double _sumSq;
            private int _count;

            private BiquadBand(double b0, double b1, double b2, double a1, double a2)
            {
                _b0 = b0; _b1 = b1; _b2 = b2; _a1 = a1; _a2 = a2;
            }

            public static BiquadBand[] CreateBank(int count, double minFreq, double maxFreq, int sampleRate, double q)
            {
                var result = new BiquadBand[count];

                // Логарифмическое распределение центров полос.
                double logMin = Math.Log10(minFreq);
                double logMax = Math.Log10(maxFreq);

                for (int i = 0; i < count; i++)
                {
                    double t = count == 1 ? 0.5 : (double)i / (count - 1);
                    double f0 = Math.Pow(10, logMin + (logMax - logMin) * t);

                    // Ограничиваем центр частотой Найквиста.
                    f0 = Math.Min(f0, sampleRate * 0.45);

                    double w0 = 2.0 * Math.PI * f0 / sampleRate;
                    double cosW0 = Math.Cos(w0);
                    double sinW0 = Math.Sin(w0);
                    double alpha = sinW0 / (2.0 * q);

                    // RBJ bandpass (constant skirt gain, peak gain = Q).
                    double b0 = alpha;
                    double b1 = 0.0;
                    double b2 = -alpha;
                    double a0 = 1.0 + alpha;
                    double a1 = -2.0 * cosW0;
                    double a2 = 1.0 - alpha;

                    result[i] = new BiquadBand(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
                }

                return result;
            }

            public float Process(float x)
            {
                double y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
                _x2 = _x1; _x1 = x;
                _y2 = _y1; _y1 = y;
                return (float)y;
            }

            public void ResetFrameRms()
            {
                _sumSq = 0;
                _count = 0;
            }

            public void AccumulateRms(float y)
            {
                _sumSq += (double)y * y;
                _count++;
            }

            public float GetFrameRms()
            {
                if (_count == 0) return 0f;
                return (float)Math.Sqrt(_sumSq / _count);
            }
        }
    }
}

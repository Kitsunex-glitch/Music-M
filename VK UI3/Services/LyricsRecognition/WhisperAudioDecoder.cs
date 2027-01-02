using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFmpeg.AutoGen;

namespace VK_UI3.Services.LyricsRecognition
{
    /// <summary>Результат декодирования трека для распознавания речи.</summary>
    public sealed class DecodedAudio
    {
        /// <summary>Моно-PCM 16 кГц, значения в диапазоне примерно [-1, 1].</summary>
        public float[] Samples { get; init; } = Array.Empty<float>();

        public int SampleRate { get; init; } = WhisperAudioDecoder.TargetSampleRate;

        public double DurationSeconds => SampleRate > 0 ? Samples.Length / (double)SampleRate : 0;
    }

    /// <summary>
    /// Декодирует аудиопоток трека в моно 16 кГц float PCM — именно такой формат
    /// ожидает Whisper. Декодируется ВЕСЬ трек целиком (без пропусков), чтобы
    /// распознавание покрывало композицию от начала до конца.
    /// </summary>
    public static class WhisperAudioDecoder
    {
        public const int TargetSampleRate = 16000;
        public const int TargetChannels = 1;

        // FFmpeg.AutoGen не потокобезопасен при одновременном декодировании.
        private static readonly SemaphoreSlim DecodeGate = new(1, 1);

        public static async Task<DecodedAudio> DecodeAsync(
            string url,
            IProgress<double> progress,
            CancellationToken token)
        {
            // Токен не передаётся в WaitAsync/Task.Run: иначе при отмене они бросают
            // OperationCanceledException. Отмену обрабатывает сам Decode — он просто
            // прекращает чтение и возвращает то, что успел декодировать.
            await DecodeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                return await Task.Run(() => Decode(url, progress, token)).ConfigureAwait(false);
            }
            finally
            {
                DecodeGate.Release();
            }
        }

        private static unsafe DecodedAudio Decode(
            string url,
            IProgress<double> progress,
            CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(url))
                throw new ArgumentException("Не задан URL аудиопотока.", nameof(url));

            // Гарантируем, что нативные библиотеки FFmpeg загружены.
            FFMediaToolkit.FFmpegLoader.LoadFFmpeg();

            AVFormatContext* formatContext = null;
            AVCodecContext* codecContext = null;
            AVPacket* packet = null;
            AVFrame* frame = null;
            AVDictionary* options = null;
            SwrContext* swr = null;

            var samples = new List<float>(TargetSampleRate * 60 * 4);

            try
            {
                ffmpeg.avformat_network_init();

                string userAgent = GetSetting("user_agent", "MusicM Player");
                ffmpeg.av_dict_set(&options, "user_agent", userAgent, 0);

                int openResult = ffmpeg.avformat_open_input(&formatContext, url, null, &options);

                if (openResult != 0)
                {
                    // Некоторые CDN отклоняют запрос с заданным User-Agent.
                    formatContext = null;
                    openResult = ffmpeg.avformat_open_input(&formatContext, url, null, null);
                }

                if (openResult != 0 || formatContext == null)
                    throw new InvalidOperationException("Не удалось открыть аудиопоток.");

                if (ffmpeg.avformat_find_stream_info(formatContext, null) < 0)
                    throw new InvalidOperationException("Не удалось получить информацию о потоке.");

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
                    throw new InvalidOperationException("В потоке нет аудиодорожки.");

                AVCodecParameters* codecPar = formatContext->streams[audioStreamIndex]->codecpar;
                AVCodec* codec = ffmpeg.avcodec_find_decoder(codecPar->codec_id);
                if (codec == null)
                    throw new InvalidOperationException("Не найден декодер аудио.");

                codecContext = ffmpeg.avcodec_alloc_context3(codec);
                if (ffmpeg.avcodec_parameters_to_context(codecContext, codecPar) < 0 ||
                    ffmpeg.avcodec_open2(codecContext, codec, null) < 0)
                    throw new InvalidOperationException("Не удалось открыть декодер аудио.");

                AVRational timeBase = formatContext->streams[audioStreamIndex]->time_base;

                double totalDuration = 0;
                if (formatContext->duration != ffmpeg.AV_NOPTS_VALUE && formatContext->duration > 0)
                    totalDuration = formatContext->duration / (double)ffmpeg.AV_TIME_BASE;

                packet = ffmpeg.av_packet_alloc();
                frame = ffmpeg.av_frame_alloc();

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
                        double frameTime = -1;
                        if (frame->best_effort_timestamp != ffmpeg.AV_NOPTS_VALUE)
                            frameTime = frame->best_effort_timestamp * ffmpeg.av_q2d(timeBase);

                        if (swr == null)
                        {
                            AVChannelLayout outLayout;
                            ffmpeg.av_channel_layout_default(&outLayout, TargetChannels);

                            AVChannelLayout inLayout = frame->ch_layout;
                            if (inLayout.nb_channels == 0)
                                ffmpeg.av_channel_layout_default(&inLayout, 2);

                            int inRate = frame->sample_rate > 0 ? frame->sample_rate : 44100;
                            var inFmt = (AVSampleFormat)frame->format;

                            ffmpeg.swr_alloc_set_opts2(
                                &swr,
                                &outLayout,
                                AVSampleFormat.AV_SAMPLE_FMT_FLT,
                                TargetSampleRate,
                                &inLayout,
                                inFmt,
                                inRate,
                                0,
                                null);
                            ffmpeg.swr_init(swr);
                        }

                        int outCount = ffmpeg.swr_get_out_samples(swr, frame->nb_samples);
                        if (outCount > 0)
                        {
                            byte* outBuf = null;
                            int outLinesize;
                            ffmpeg.av_samples_alloc(&outBuf, &outLinesize, TargetChannels, outCount, AVSampleFormat.AV_SAMPLE_FMT_FLT, 0);

                            int converted = ffmpeg.swr_convert(swr, &outBuf, outCount, frame->extended_data, frame->nb_samples);
                            if (converted > 0)
                            {
                                float* f = (float*)outBuf;
                                for (int i = 0; i < converted; i++)
                                    samples.Add(f[i]);
                            }

                            ffmpeg.av_free(outBuf);
                        }

                        if (totalDuration > 0 && frameTime >= 0)
                        {
                            progress?.Report(Math.Clamp(frameTime / totalDuration, 0.0, 1.0));
                        }

                        ffmpeg.av_frame_unref(frame);
                    }
                }

                // Отмена не бросает исключение: возвращаем то, что успели декодировать.
                // Исключение OperationCanceledException в отладчике выглядит как ошибка,
                // хотя это штатная ситуация (сменился трек / закрыли панель).
            }
            finally
            {
                if (swr != null) ffmpeg.swr_free(&swr);
                if (frame != null) ffmpeg.av_frame_free(&frame);
                if (packet != null) ffmpeg.av_packet_free(&packet);
                if (codecContext != null) ffmpeg.avcodec_free_context(&codecContext);
                if (formatContext != null) ffmpeg.avformat_close_input(&formatContext);
                if (options != null) ffmpeg.av_dict_free(&options);
                ffmpeg.avformat_network_deinit();
            }

            return new DecodedAudio
            {
                Samples = samples.ToArray(),
                SampleRate = TargetSampleRate
            };
        }

        private static string GetSetting(string key, string fallback)
        {
            try
            {
                var settings = VK_UI3.Services.FfmpegSettingsManager.GetSettingsDictionary();
                if (settings != null && settings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                    return value;
            }
            catch
            {
                // используем значение по умолчанию
            }

            return fallback;
        }
    }
}

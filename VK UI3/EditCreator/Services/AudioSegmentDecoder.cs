using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using FFmpeg.AutoGen;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>Декодированный фрагмент аудио (чередующиеся сэмплы L,R,L,R...) и его огибающая.</summary>
    public sealed class AudioSegment
    {
        public float[] InterleavedStereo { get; init; } = Array.Empty<float>();

        public int SampleRate { get; init; } = AudioSegmentDecoder.TargetSampleRate;

        public int Channels { get; init; } = AudioSegmentDecoder.TargetChannels;

        public AudioEnvelope Envelope { get; init; }

        public double DurationSeconds => InterleavedStereo.Length / (double)(Channels * SampleRate);
    }

    /// <summary>
    /// Декодирует выбранный фрагмент трека через <b>FFmpeg.AutoGen</b> в стерео float 44.1 кГц
    /// и строит огибающую амплитуд для авто-планировщика.
    /// </summary>
    public static class AudioSegmentDecoder
    {
        public const int TargetSampleRate = 44100;
        public const int TargetChannels = 2;

        // FFmpeg.AutoGen не потокобезопасен при одновременном декодировании,
        // поэтому сериализуем вызовы (превью и рендер не должны декодировать параллельно).
        private static readonly SemaphoreSlim DecodeGate = new(1, 1);

        public static async Task<AudioSegment> DecodeAsync(
            string url,
            double startSeconds,
            double endSeconds,
            IProgress<double> progress,
            CancellationToken token)
        {
            // Токен не передаётся в WaitAsync/Task.Run: иначе при отмене они бросают
            // OperationCanceledException (в отладчике выглядит как ошибка, хотя это
            // штатная ситуация — пользователь дёрнул слайдер или закрыл страницу).
            // Отмену обрабатывает сам Decode: он прекращает чтение и возвращает
            // то, что успел декодировать. Вызывающий код проверяет token сам.
            await DecodeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                return await Task.Run(() => Decode(url, startSeconds, endSeconds, progress, token)).ConfigureAwait(false);
            }
            finally
            {
                DecodeGate.Release();
            }
        }

        private static unsafe AudioSegment Decode(
            string url,
            double startSeconds,
            double endSeconds,
            IProgress<double> progress,
            CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(url))
                throw new ArgumentException("Не задан URL аудиопотока.", nameof(url));

            if (endSeconds <= startSeconds)
                throw new ArgumentException("Конец фрагмента должен быть больше начала.", nameof(endSeconds));

            // Гарантируем, что нативные библиотеки FFmpeg загружены (иначе
            // декодирование превью до первого рендера падало бы).
            FFMediaToolkit.FFmpegLoader.LoadFFmpeg();

            AVFormatContext* formatContext = null;
            AVCodecContext* codecContext = null;
            AVPacket* packet = null;
            AVFrame* frame = null;
            AVDictionary* options = null;
            SwrContext* swr = null;

            var samples = new List<float>((int)Math.Min(int.MaxValue / 4, (endSeconds - startSeconds) * TargetSampleRate * TargetChannels));
            long maxSamples = (long)((endSeconds - startSeconds) * TargetSampleRate) * TargetChannels;

            try
            {
                ffmpeg.avformat_network_init();

                string userAgent = GetSetting("user_agent", "MusicM Player");
                ffmpeg.av_dict_set(&options, "user_agent", userAgent, 0);

                int openResult = ffmpeg.avformat_open_input(&formatContext, url, null, &options);

                if (openResult != 0)
                {
                    // Некоторые CDN отклоняют запрос с заданным User-Agent —
                    // пробуем открыть поток без дополнительных опций.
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

                if (startSeconds > 0.05)
                {
                    long ts = (long)(startSeconds / ffmpeg.av_q2d(timeBase));
                    ffmpeg.av_seek_frame(formatContext, audioStreamIndex, ts, ffmpeg.AVSEEK_FLAG_BACKWARD);
                    ffmpeg.avcodec_flush_buffers(codecContext);
                }

                packet = ffmpeg.av_packet_alloc();
                frame = ffmpeg.av_frame_alloc();

                bool reachedEnd = false;

                while (!token.IsCancellationRequested && !reachedEnd && ffmpeg.av_read_frame(formatContext, packet) >= 0)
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

                        if (frameTime >= 0 && frameTime >= endSeconds)
                        {
                            reachedEnd = true;
                            ffmpeg.av_frame_unref(frame);
                            break;
                        }

                        if (swr == null)
                        {
                            AVChannelLayout outLayout;
                            ffmpeg.av_channel_layout_default(&outLayout, TargetChannels);

                            AVChannelLayout inLayout = frame->ch_layout;
                            if (inLayout.nb_channels == 0)
                                ffmpeg.av_channel_layout_default(&inLayout, 2);

                            int inRate = frame->sample_rate > 0 ? frame->sample_rate : TargetSampleRate;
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
                                int total = converted * TargetChannels;

                                int skipSamples = 0;
                                if (frameTime >= 0 && frameTime < startSeconds)
                                    skipSamples = (int)((startSeconds - frameTime) * TargetSampleRate);

                                int startIdx = skipSamples * TargetChannels;
                                for (int i = startIdx; i < total && samples.Count < maxSamples; i++)
                                    samples.Add(f[i]);
                            }

                            ffmpeg.av_free(outBuf);
                        }

                        if (frameTime >= 0 && endSeconds > startSeconds)
                        {
                            double p = (frameTime - startSeconds) / (endSeconds - startSeconds);
                            progress?.Report(Math.Clamp(p, 0.0, 1.0));
                        }

                        ffmpeg.av_frame_unref(frame);

                        if (samples.Count >= maxSamples)
                        {
                            reachedEnd = true;
                            break;
                        }
                    }
                }

                // Отмена не бросает исключение: возвращаем то, что успели декодировать.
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

            var interleaved = samples.ToArray();
            var envelope = AudioEnvelope.Build(interleaved, TargetSampleRate, TargetChannels);

            return new AudioSegment
            {
                InterleavedStereo = interleaved,
                SampleRate = TargetSampleRate,
                Channels = TargetChannels,
                Envelope = envelope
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

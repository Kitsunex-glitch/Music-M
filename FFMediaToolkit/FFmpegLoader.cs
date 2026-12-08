namespace FFMediaToolkit
{
    using FFMediaToolkit.Interop;
    using FFmpeg.AutoGen;
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading.Tasks;

    /// <summary>
    /// Contains methods for managing FFmpeg libraries.
    /// </summary>
    public static class FFmpegLoader
    {
        private static LogLevel logLevel = LogLevel.Error;
        private static bool isPathSet;

        /// <summary>
        /// Delegate for log message callback.
        /// </summary>
        /// <param name="message">The message.</param>
        public delegate void LogCallbackDelegate(string message);

        /// <summary>
        /// Log message callback event.
        /// </summary>
        public static event LogCallbackDelegate LogCallback;

        /// <summary>
        /// Gets or sets the verbosity level of FFMpeg logs printed to standard error/output.
        /// Default value is <see cref="LogLevel.Error"/>.
        /// </summary>
        public static LogLevel LogVerbosity
        {
            get => logLevel;
            set
            {
                if (IsFFmpegLoaded)
                {
                    ffmpeg.av_log_set_level((int)value);
                }

                logLevel = value;
            }
        }

        /// <summary>
        /// Gets or sets path to the directory containing FFmpeg binaries.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when FFmpeg was already loaded.</exception>
        /// <exception cref="DirectoryNotFoundException">Thrown when specified directory does not exist.</exception>
        public static string FFmpegPath
        {
            get => ffmpeg.RootPath ?? string.Empty;
            set
            {
                if (IsFFmpegLoaded)
                {
                    throw new InvalidOperationException("FFmpeg libraries were already loaded!");
                }

                if (!Directory.Exists(value))
                {
                    throw new DirectoryNotFoundException("The specified FFmpeg directory does not exist!");
                }

                ffmpeg.RootPath = value;
                isPathSet = true;
            }
        }

        /// <summary>
        /// Gets the FFmpeg version info string.
        /// Empty when FFmpeg libraries were not yet loaded.
        /// </summary>
        public static string FFmpegVersion { get; private set; } = string.Empty;

        /// <summary>
        /// Gets a value indicating whether the loaded FFmpeg binary files are licensed under the GPL.
        /// Null when FFmpeg libraries were not yet loaded.
        /// </summary>
        public static bool? IsFFmpegGplLicensed { get; private set; }

        /// <summary>
        /// Gets the FFmpeg license text
        /// Empty when FFmpeg libraries were not yet loaded.
        /// </summary>
        public static string FFmpegLicense { get; private set; } = string.Empty;

        /// <summary>
        /// Gets a value indicating whether the FFmpeg binary files were successfully loaded.
        /// </summary>
        internal static bool IsFFmpegLoaded { get; private set; }

        /// <summary>
        /// Manually loads FFmpeg libraries from the specified <see cref="FFmpegPath"/> (or the default path for current platform if not set).
        /// If you will not call this method, FFmpeg will be loaded while opening or creating a video file.
        /// </summary>
        /// <exception cref="DirectoryNotFoundException">
        /// Thrown when default FFmpeg directory does not exist.
        /// On Windows you have to specify a path to a directory containing the FFmpeg shared build DLL files.
        /// </exception>
        /// <exception cref="DllNotFoundException">
        /// Thrown when required FFmpeg libraries do not exist or when you try to load 64bit binaries from 32bit application process.
        /// </exception>
        public static void LoadFFmpeg()
        {
            if (IsFFmpegLoaded)
            {
                return;
            }

            if (!isPathSet)
            {
                try
                {
                    FFmpegPath = NativeMethods.GetFFmpegDirectory();
                }
                catch (DirectoryNotFoundException)
                {
                    throw new DirectoryNotFoundException("Cannot found the default FFmpeg directory.\n" +
                        "On Windows you have to set \"FFmpegLoader.FFmpegPath\" with full path to the directory containing FFmpeg 5.x shared build \".dll\" files\n" +
                        "For more informations please see https://github.com/radek-k/FFMediaToolkit#setup");
                }
            }

            try
            {
                FFmpegVersion = ffmpeg.av_version_info();
                FFmpegLicense = ffmpeg.avcodec_license();
                IsFFmpegGplLicensed = FFmpegLicense.StartsWith("GPL");
            }
            catch (DllNotFoundException ex)
            {
                HandleLibraryLoadError(ex);
            }
            catch (NotSupportedException ex)
            {
                HandleLibraryLoadError(ex);
            }

            IsFFmpegLoaded = true;
            LogVerbosity = logLevel;
        }

        /// <summary>
        /// Start logging ffmpeg output.
        /// </summary>
        public static unsafe void SetupLogging()
        {
            ffmpeg.av_log_set_level(ffmpeg.AV_LOG_VERBOSE);

            // do not convert to local function
            av_log_set_callback_callback logCallback = (p0, level, format, vl) =>
            {
                if (level > ffmpeg.av_log_get_level())
                    return;

                var lineSize = 1024;
                var lineBuffer = stackalloc byte[lineSize];
                var printPrefix = 1;
                ffmpeg.av_log_format_line(p0, level, format, vl, lineBuffer, lineSize, &printPrefix);
                var line = Marshal.PtrToStringAnsi((IntPtr)lineBuffer);
                LogCallback?.Invoke(line);
            };

            ffmpeg.av_log_set_callback(logCallback);
        }

        /// <summary>
        /// Throws a FFmpeg library loading exception.
        /// </summary>
        /// <param name="exception">The original exception.</param>
        internal static void HandleLibraryLoadError(Exception exception)
        {
            throw new DllNotFoundException($"Cannot load FFmpeg libraries from {FFmpegPath} directory.\nRequired FFmpeg version: 6.x (shared build)\nMake sure the \"Build\"Prefer 32-bit\" option in the project settings is turned off.\nFor more information please see https://github.com/radek-k/FFMediaToolkit#setup", exception);
        }


        /// <summary>
        /// Настройки кодека для скачивания/перекодирования аудио.
        /// </summary>
        public sealed class AudioEncodeOptions
        {
            /// <summary>
            /// Имя кодека для энкодера FFmpeg (libmp3lame, aac, flac).
            /// Пустая строка или null — копирование исходного кодека без перекодирования.
            /// </summary>
            public string EncoderName { get; set; } = string.Empty;

            /// <summary>Целевой битрейт в кбит/с (0 — не задавать).</summary>
            public int BitrateKbps { get; set; }

            /// <summary>Контейнерный формат FFmpeg (mp3, ipod, flac). Пусто — определить по расширению.</summary>
            public string ContainerFormat { get; set; } = string.Empty;

            /// <summary>Дополнительные сетевые опции демуксера (key=value).</summary>
            public System.Collections.Generic.Dictionary<string, string> NetworkOptions { get; set; }

            /// <summary>Копировать исходный кодек без перекодирования.</summary>
            public bool IsCopy => string.IsNullOrWhiteSpace(EncoderName);
        }

        public static Task DownloadAndConvertWithFFmpegAutogen(string inputUrl, string outputPath)
        {
            return DownloadAndConvertWithFFmpegAutogen(inputUrl, outputPath, null);
        }

        /// <summary>
        /// Скачивает и конвертирует аудиопоток в выходной файл.
        /// <para>
        /// Если <paramref name="encodeOptions"/> не задан или <see cref="AudioEncodeOptions.IsCopy"/> —
        /// исходный кодек копируется без перекодирования. Иначе аудио декодируется в PCM
        /// и перекодируется выбранным кодеком (MP3/AAC/FLAC).
        /// </para>
        /// </summary>
        public static Task DownloadAndConvertWithFFmpegAutogen(string inputUrl, string outputPath, AudioEncodeOptions encodeOptions)
        {
            return DownloadAndConvertWithFFmpegAutogen(inputUrl, outputPath, encodeOptions, null, System.Threading.CancellationToken.None);
        }

        /// <summary>
        /// Скачивает и конвертирует аудиопоток в выходной файл с отчётом о прогрессе.
        /// <paramref name="progress"/> получает значение от 0.0 до 1.0 (доля обработанного аудио).
        /// </summary>
        public static Task DownloadAndConvertWithFFmpegAutogen(string inputUrl, string outputPath, AudioEncodeOptions encodeOptions, IProgress<double> progress)
        {
            return DownloadAndConvertWithFFmpegAutogen(inputUrl, outputPath, encodeOptions, progress, System.Threading.CancellationToken.None);
        }

        /// <summary>
        /// Скачивает и конвертирует аудиопоток в выходной файл с отчётом о прогрессе
        /// и поддержкой отмены. При отмене текущий трек прерывается немедленно.
        /// </summary>
        public static unsafe Task DownloadAndConvertWithFFmpegAutogen(
            string inputUrl,
            string outputPath,
            AudioEncodeOptions encodeOptions,
            IProgress<double> progress,
            System.Threading.CancellationToken cancellationToken)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Регистрируем все кодеки и форматы
                ffmpeg.avformat_network_init();

                AVFormatContext* pFormatContext = null;
                AVFormatContext* pOutputFormatContext = null;
                AVCodecContext* pDecodeContext = null;
                AVCodecContext* pEncodeContext = null;
                SwrContext* pSwrContext = null;
                AVDictionary* options = null;
                AVPacket* pPacket = null;
                AVFrame* pDecodedFrame = null;
                AVFrame* pResampledFrame = null;

                bool doTranscode = encodeOptions != null && !encodeOptions.IsCopy;

                try
                {
                    // Сетевые опции: пользовательские (из настроек) или значения по умолчанию.
                    ApplyNetworkOptions(&options, encodeOptions);

                    // Открываем входной поток
                    if (ffmpeg.avformat_open_input(&pFormatContext, inputUrl, null, &options) != 0)
                    {
                        ffmpeg.av_dict_free(&options);
                        throw new Exception("Could not open input file.");
                    }
                    ffmpeg.av_dict_free(&options);

                    // Получаем информацию о потоке
                    if (ffmpeg.avformat_find_stream_info(pFormatContext, null) < 0)
                    {
                        throw new Exception("Could not find stream information.");
                    }

                    // Находим аудио поток
                    int audioStreamIndex = -1;
                    for (int i = 0; i < pFormatContext->nb_streams; i++)
                    {
                        if (pFormatContext->streams[i]->codecpar->codec_type == AVMediaType.AVMEDIA_TYPE_AUDIO)
                        {
                            audioStreamIndex = i;
                            break;
                        }
                    }

                    if (audioStreamIndex == -1)
                    {
                        throw new Exception("Could not find audio stream.");
                    }

                    AVCodecParameters* pCodecParameters = pFormatContext->streams[audioStreamIndex]->codecpar;
                    AVStream* pInputStream = pFormatContext->streams[audioStreamIndex];

                    // Длительность входного потока (в единицах time_base) для расчёта прогресса.
                    long inputDuration = pInputStream->duration;
                    double progressScale = 1.0 / ffmpeg.av_q2d(pInputStream->time_base);

                    // Определяем контейнер выходного файла.
                    string container = ResolveContainer(encodeOptions, doTranscode, pCodecParameters->codec_id, outputPath);

                    if (ffmpeg.avformat_alloc_output_context2(&pOutputFormatContext, null, container, outputPath) < 0
                        || pOutputFormatContext == null)
                    {
                        throw new Exception("Could not create output context.");
                    }

                    // Создаем выходной поток
                    AVStream* pOutputStream = ffmpeg.avformat_new_stream(pOutputFormatContext, null);
                    if (pOutputStream == null)
                    {
                        throw new Exception("Could not create output stream.");
                    }

                    if (!doTranscode)
                    {
                        // ---- Копирование кодека без перекодирования ----
                        if (ffmpeg.avcodec_parameters_copy(pOutputStream->codecpar, pCodecParameters) < 0)
                        {
                            throw new Exception("Could not copy codec parameters.");
                        }

                        pOutputStream->codecpar->codec_tag = 0;

                        // Открываем выходной файл
                        if (ffmpeg.avio_open(&pOutputFormatContext->pb, outputPath, ffmpeg.AVIO_FLAG_WRITE) < 0)
                        {
                            throw new Exception("Could not open output file.");
                        }

                        // Записываем заголовок файла
                        if (ffmpeg.avformat_write_header(pOutputFormatContext, null) < 0)
                        {
                            throw new Exception("Could not write header.");
                        }

                        pPacket = ffmpeg.av_packet_alloc();

                        while (ffmpeg.av_read_frame(pFormatContext, pPacket) >= 0)
                        {
                            // Немедленное прерывание текущего трека при отмене.
                            cancellationToken.ThrowIfCancellationRequested();

                            if (pPacket->stream_index == audioStreamIndex)
                            {
                                // Отчёт о прогрессе по PTS пакета.
                                ReportProgress(progress, inputDuration, pPacket->pts, progressScale);

                                pPacket->stream_index = pOutputStream->index;
                                ffmpeg.av_packet_rescale_ts(pPacket, pInputStream->time_base, pOutputStream->time_base);

                                if (ffmpeg.av_interleaved_write_frame(pOutputFormatContext, pPacket) < 0)
                                {
                                    throw new Exception("Error while writing packet.");
                                }
                            }

                            ffmpeg.av_packet_unref(pPacket);
                        }

                        ffmpeg.av_write_trailer(pOutputFormatContext);
                        progress?.Report(1.0);
                        return;
                    }

                    // ---- Перекодирование в выбранный кодек ----
                    AVCodec* pDecoder = ffmpeg.avcodec_find_decoder(pCodecParameters->codec_id);
                    if (pDecoder == null)
                    {
                        throw new Exception("Unsupported source codec.");
                    }

                    pDecodeContext = ffmpeg.avcodec_alloc_context3(pDecoder);
                    if (pDecodeContext == null
                        || ffmpeg.avcodec_parameters_to_context(pDecodeContext, pCodecParameters) < 0
                        || ffmpeg.avcodec_open2(pDecodeContext, pDecoder, null) < 0)
                    {
                        throw new Exception("Could not open decoder.");
                    }

                    AVCodec* pEncoder = ffmpeg.avcodec_find_encoder_by_name(encodeOptions.EncoderName);
                    if (pEncoder == null)
                    {
                        throw new Exception($"Encoder '{encodeOptions.EncoderName}' not found.");
                    }

                    pEncodeContext = ffmpeg.avcodec_alloc_context3(pEncoder);
                    if (pEncodeContext == null)
                    {
                        throw new Exception("Could not allocate encoder context.");
                    }

                    // Базовые параметры энкодера берем из декодера.
                    pEncodeContext->sample_rate = pDecodeContext->sample_rate;

                    // Раскладка каналов (FFmpeg 6.x: AVChannelLayout).
                    if (pDecodeContext->ch_layout.nb_channels > 0)
                    {
                        ffmpeg.av_channel_layout_copy(&pEncodeContext->ch_layout, &pDecodeContext->ch_layout);
                    }
                    else
                    {
                        ffmpeg.av_channel_layout_default(&pEncodeContext->ch_layout, 2);
                    }

                    if (encodeOptions.BitrateKbps > 0)
                    {
                        pEncodeContext->bit_rate = encodeOptions.BitrateKbps * 1000;
                    }

                    // Выберем первый поддерживаемый энкодером формат сэмплов.
                    pEncodeContext->sample_fmt = pEncoder->sample_fmts != null
                        ? pEncoder->sample_fmts[0]
                        : AVSampleFormat.AV_SAMPLE_FMT_S16;

                    // Глобальный заголовок контейнера, если требуется.
                    if ((pOutputFormatContext->oformat->flags & ffmpeg.AVFMT_GLOBALHEADER) != 0)
                    {
                        pEncodeContext->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;
                    }

                    if (ffmpeg.avcodec_open2(pEncodeContext, pEncoder, null) < 0)
                    {
                        throw new Exception("Could not open encoder.");
                    }

                    // Параметры кодека в выходной поток.
                    if (ffmpeg.avcodec_parameters_from_context(pOutputStream->codecpar, pEncodeContext) < 0)
                    {
                        throw new Exception("Could not copy encoder parameters to stream.");
                    }

                    pOutputStream->time_base = pEncodeContext->time_base;

                    // Ресемплер: приводим входной формат к формату энкодера (FFmpeg 6.x API).
                    SwrContext* resampler = null;
                    ffmpeg.swr_alloc_set_opts2(
                        &resampler,
                        &pEncodeContext->ch_layout,
                        pEncodeContext->sample_fmt,
                        pEncodeContext->sample_rate,
                        &pDecodeContext->ch_layout,
                        pDecodeContext->sample_fmt,
                        pDecodeContext->sample_rate,
                        0,
                        null);

                    if (resampler == null || ffmpeg.swr_init(resampler) < 0)
                    {
                        throw new Exception("Could not initialize resampler.");
                    }

                    pSwrContext = resampler;

                    // Открываем выходной файл и пишем заголовок.
                    if (ffmpeg.avio_open(&pOutputFormatContext->pb, outputPath, ffmpeg.AVIO_FLAG_WRITE) < 0)
                    {
                        throw new Exception("Could not open output file.");
                    }

                    if (ffmpeg.avformat_write_header(pOutputFormatContext, null) < 0)
                    {
                        throw new Exception("Could not write header.");
                    }

                    pPacket = ffmpeg.av_packet_alloc();
                    pDecodedFrame = ffmpeg.av_frame_alloc();
                    pResampledFrame = ffmpeg.av_frame_alloc();

                    pResampledFrame->format = (int)pEncodeContext->sample_fmt;
                    pResampledFrame->sample_rate = pEncodeContext->sample_rate;
                    ffmpeg.av_channel_layout_copy(&pResampledFrame->ch_layout, &pEncodeContext->ch_layout);

                    // Счётчик PTS для монотонной нумерации кадров на выходе.
                    long nextPts = 0;

                    // Основной цикл: читаем пакеты -> декодируем -> ресемплим -> кодируем -> пишем.
                    while (ffmpeg.av_read_frame(pFormatContext, pPacket) >= 0)
                    {
                        // Немедленное прерывание текущего трека при отмене.
                        cancellationToken.ThrowIfCancellationRequested();

                        if (pPacket->stream_index == audioStreamIndex)
                        {
                            // Отчёт о прогрессе по PTS пакета.
                            ReportProgress(progress, inputDuration, pPacket->pts, progressScale);

                            if (ffmpeg.avcodec_send_packet(pDecodeContext, pPacket) == 0)
                            {
                                while (ffmpeg.avcodec_receive_frame(pDecodeContext, pDecodedFrame) == 0)
                                {
                                    nextPts = EncodeAndWriteFrame(
                                        pEncodeContext, pOutputStream, pOutputFormatContext,
                                        pSwrContext, pDecodedFrame, pResampledFrame, nextPts);
                                }
                            }
                        }

                        ffmpeg.av_packet_unref(pPacket);
                    }

                    // Сбрасываем декодер (flush).
                    ffmpeg.avcodec_send_packet(pDecodeContext, null);
                    while (ffmpeg.avcodec_receive_frame(pDecodeContext, pDecodedFrame) == 0)
                    {
                        nextPts = EncodeAndWriteFrame(
                            pEncodeContext, pOutputStream, pOutputFormatContext,
                            pSwrContext, pDecodedFrame, pResampledFrame, nextPts);
                    }

                    // Дочитываем остаток из ресемплера (flush) — иначе теряются
                    // последние сэмплы и энкодер не получает финальный кадр.
                    // Крутим, пока swr_convert реально отдаёт сэмплы (а не по
                    // «предполагаемому» объёму, иначе возможен долгий холостой цикл).
                    while (true)
                    {
                        long produced = EncodeAndWriteFrame(
                            pEncodeContext, pOutputStream, pOutputFormatContext,
                            pSwrContext, null, pResampledFrame, nextPts, flush: true);

                        if (produced < 0)
                            break; // данных больше нет

                        nextPts = produced;
                    }

                    // Сбрасываем энкодер (flush).
                    ffmpeg.avcodec_send_frame(pEncodeContext, null);
                    DrainEncoder(pEncodeContext, pOutputStream, pOutputFormatContext);

                    ffmpeg.av_write_trailer(pOutputFormatContext);
                    progress?.Report(1.0);
                }
                finally
                {
                    // Освобождаем ресурсы
                    if (pResampledFrame != null)
                    {
                        AVFrame* f = pResampledFrame;
                        ffmpeg.av_frame_free(&f);
                    }
                    if (pDecodedFrame != null)
                    {
                        AVFrame* f = pDecodedFrame;
                        ffmpeg.av_frame_free(&f);
                    }
                    if (pPacket != null)
                    {
                        AVPacket* p = pPacket;
                        ffmpeg.av_packet_free(&p);
                    }
                    if (pSwrContext != null)
                    {
                        SwrContext* s = pSwrContext;
                        ffmpeg.swr_free(&s);
                    }
                    if (pEncodeContext != null)
                    {
                        AVCodecContext* c = pEncodeContext;
                        ffmpeg.avcodec_free_context(&c);
                    }
                    if (pDecodeContext != null)
                    {
                        AVCodecContext* c = pDecodeContext;
                        ffmpeg.avcodec_free_context(&c);
                    }
                    if (pFormatContext != null)
                    {
                        ffmpeg.avformat_close_input(&pFormatContext);
                    }
                    if (pOutputFormatContext != null && pOutputFormatContext->pb != null)
                    {
                        ffmpeg.avio_closep(&pOutputFormatContext->pb);
                    }
                    if (pOutputFormatContext != null)
                    {
                        ffmpeg.avformat_free_context(pOutputFormatContext);
                    }
                    ffmpeg.avformat_network_deinit();
                }
            });
        }

        /// <summary>
        /// Сообщает о прогрессе обработки (0.0–1.0) на основе PTS текущего пакета
        /// и известной длительности входного потока.
        /// </summary>
        private static void ReportProgress(IProgress<double> progress, long inputDuration, long pts, double progressScale)
        {
            if (progress == null || inputDuration <= 0 || pts < 0)
                return;

            // Длительность и PTS в одних и тех же единицах time_base,
            // поэтому scale сокращается — доля = pts / duration.
            double fraction = (double)pts / inputDuration;

            if (fraction < 0.0)
                fraction = 0.0;
            else if (fraction > 0.99)
                fraction = 0.99; // 100% показываем только после завершения записи файла.

            progress.Report(fraction);
        }

        /// <summary>
        /// Определяет контейнер выходного файла.
        /// <para>
        /// Для перекодирования берется явно заданный контейнер. Для копирования кодека
        /// контейнер подбирается по исходному кодеку, чтобы FFmpeg смог записать заголовок
        /// (например, AAC нельзя копировать в контейнер MP3).
        /// </para>
        /// </summary>
        private static string ResolveContainer(AudioEncodeOptions encodeOptions, bool doTranscode, AVCodecID codecId, string outputPath)
        {
            if (doTranscode)
            {
                return string.IsNullOrWhiteSpace(encodeOptions?.ContainerFormat)
                    ? null
                    : encodeOptions.ContainerFormat;
            }

            // Копирование кодека: подбираем контейнер по исходному кодеку.
            switch (codecId)
            {
                case AVCodecID.AV_CODEC_ID_MP3:
                    return "mp3";

                case AVCodecID.AV_CODEC_ID_AAC:
                    return "ipod"; // M4A-контейнер, лучше всего поддерживает теги.

                case AVCodecID.AV_CODEC_ID_FLAC:
                    return "flac";

                case AVCodecID.AV_CODEC_ID_OPUS:
                    return "opus";

                case AVCodecID.AV_CODEC_ID_VORBIS:
                    return "ogg";

                default:
                    // Неизвестный кодек — оставляем определение по расширению файла.
                    return null;
            }
        }

        /// <summary>
        /// Применяет сетевые опции демуксера. Если пользовательские опции не заданы,
        /// используются разумные значения по умолчанию.
        /// </summary>
        private static unsafe void ApplyNetworkOptions(AVDictionary** options, AudioEncodeOptions encodeOptions)
        {
            var networkOptions = encodeOptions?.NetworkOptions;

            if (networkOptions != null && networkOptions.Count > 0)
            {
                foreach (var kvp in networkOptions)
                {
                    if (string.IsNullOrWhiteSpace(kvp.Key))
                        continue;

                    ffmpeg.av_dict_set(options, kvp.Key, kvp.Value ?? string.Empty, 0);
                }

                return;
            }

            // Значения по умолчанию (совместимы с прежним поведением).
            ffmpeg.av_dict_set(options, "http_persistent", "0", 0);
            ffmpeg.av_dict_set(options, "reconnect_streamed", "1", 0);
            ffmpeg.av_dict_set(options, "reconnect_at_eof", "1", 0);
            ffmpeg.av_dict_set(options, "reconnect_delay_max", "5", 0);
            ffmpeg.av_dict_set(options, "rw_timeout", "20000000", 0);
            ffmpeg.av_dict_set(options, "buffer_size", "16777216", 0);
        }

        /// <summary>
        /// Ресемплирует декодированный кадр и отправляет его в энкодер.
        /// </summary>
        private static unsafe long EncodeAndWriteFrame(
            AVCodecContext* pEncodeContext,
            AVStream* pOutputStream,
            AVFormatContext* pOutputFormatContext,
            SwrContext* pSwrContext,
            AVFrame* pDecodedFrame,
            AVFrame* pResampledFrame,
            long pts,
            bool flush = false)
        {
            // Размер кадра энкодера: 0 — энкодер принимает произвольный размер.
            int frameSize = pEncodeContext->frame_size > 0
                ? pEncodeContext->frame_size
                : 0;

            // Задаём целевой формат выходного кадра.
            pResampledFrame->format = (int)pEncodeContext->sample_fmt;
            pResampledFrame->sample_rate = pEncodeContext->sample_rate;
            ffmpeg.av_channel_layout_copy(&pResampledFrame->ch_layout, &pEncodeContext->ch_layout);
            pResampledFrame->nb_samples = frameSize > 0 ? frameSize : (pDecodedFrame != null ? pDecodedFrame->nb_samples : 4096);

            if (ffmpeg.av_frame_get_buffer(pResampledFrame, 0) < 0)
            {
                return pts;
            }

            int outCapacity = pResampledFrame->nb_samples;

            int converted = ffmpeg.swr_convert(
                pSwrContext,
                pResampledFrame->extended_data,
                outCapacity,
                flush ? null : pDecodedFrame->extended_data,
                flush ? 0 : pDecodedFrame->nb_samples);

            if (converted <= 0)
            {
                ffmpeg.av_frame_unref(pResampledFrame);
                // -1 сигнализирует об окончании данных (важно для flush-цикла).
                return -1;
            }

            pResampledFrame->nb_samples = converted;

            // PTS: продолжаем монотонную нумерацию в единицах time_base энкодера.
            pResampledFrame->pts = pts;

            // libmp3lame требует ровно frame_size сэмплов: неполный кадр
            // (кроме финального flush) пропускаем — остаток дозальётся позже.
            if (frameSize > 0 && converted < frameSize && !flush)
            {
                ffmpeg.av_frame_unref(pResampledFrame);
                return pts;
            }

            if (ffmpeg.avcodec_send_frame(pEncodeContext, pResampledFrame) < 0)
            {
                ffmpeg.av_frame_unref(pResampledFrame);
                return pts;
            }

            ffmpeg.av_frame_unref(pResampledFrame);
            DrainEncoder(pEncodeContext, pOutputStream, pOutputFormatContext);

            // Следующий PTS увеличиваем на число отправленных сэмплов.
            return pts + converted;
        }

        /// <summary>
        /// Забирает готовые пакеты из энкодера и пишет их в выходной файл.
        /// </summary>
        private static unsafe void DrainEncoder(
            AVCodecContext* pEncodeContext,
            AVStream* pOutputStream,
            AVFormatContext* pOutputFormatContext)
        {
            AVPacket* pEncodedPacket = ffmpeg.av_packet_alloc();

            try
            {
                while (ffmpeg.avcodec_receive_packet(pEncodeContext, pEncodedPacket) == 0)
                {
                    pEncodedPacket->stream_index = pOutputStream->index;
                    ffmpeg.av_packet_rescale_ts(pEncodedPacket, pEncodeContext->time_base, pOutputStream->time_base);
                    ffmpeg.av_interleaved_write_frame(pOutputFormatContext, pEncodedPacket);
                    ffmpeg.av_packet_unref(pEncodedPacket);
                }
            }
            finally
            {
                ffmpeg.av_packet_free(&pEncodedPacket);
            }
        }
    }
}

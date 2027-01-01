using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FFMediaToolkit;
using FFMediaToolkit.Audio;
using FFMediaToolkit.Decoding;
using FFMediaToolkit.Encoding;
using FFMediaToolkit.Graphics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI;
using VK_UI3.EditCreator.Models;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>Прогресс рендера эдита.</summary>
    public sealed class RenderProgress
    {
        public string Stage { get; init; } = string.Empty;

        /// <summary>Общий прогресс 0..1.</summary>
        public double Fraction { get; init; }
    }

    /// <summary>
    /// Рендерит эдит: декодирует аудио, рисует кадры (обложка/видео/текст) через Win2D
    /// и кодирует результат в MP4 через FFMediaToolkit.
    /// </summary>
    public sealed class EditRenderer
    {
        public async Task<string> RenderAsync(
            EditProject project,
            EditPlan plan,
            string outputPath,
            IProgress<RenderProgress> progress,
            CancellationToken token,
            AudioSegment predecoded = null)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (string.IsNullOrWhiteSpace(outputPath)) throw new ArgumentException("Не задан путь вывода.", nameof(outputPath));

            outputPath = Path.GetFullPath(outputPath);
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            // 1. Декодируем аудиофрагмент и строим огибающую (если не передано готовое).
            AudioSegment segment = predecoded;
            if (segment == null)
            {
                progress?.Report(new RenderProgress { Stage = "Декодирование аудио…", Fraction = 0.02 });
                var audioProgress = new Progress<double>(p =>
                    progress?.Report(new RenderProgress { Stage = "Декодирование аудио…", Fraction = 0.02 + p * 0.13 }));

                segment = await AudioSegmentDecoder.DecodeAsync(
                    project.AudioUrl,
                    project.StartSeconds,
                    project.EndSeconds,
                    audioProgress,
                    token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();

            // 2. Готовим энкодер.
            FFmpegLoader.LoadFFmpeg();

            var format = project.Format ?? StoryFormat.Story9x16;

            // H.264 (avc1) понимают все плееры, включая системный проигрыватель Windows.
            // MPEG-4 Part 2 (mp4v) многие плееры не воспроизводят, поэтому используем H.264,
            // если в сборке FFmpeg есть хоть какой-нибудь H.264-энкодер (libx264, h264_mf и т.п.).
            var videoCodec = IsEncoderAvailable(FFmpeg.AutoGen.AVCodecID.AV_CODEC_ID_H264)
                ? VideoCodec.H264
                : VideoCodec.MPEG4;

            var videoSettings = new VideoEncoderSettings(format.Width, format.Height, format.Fps, videoCodec)
            {
                Bitrate = 8_000_000,
                KeyframeRate = Math.Max(1, format.Fps * 2)
            };

            if (videoCodec == VideoCodec.H264)
            {
                videoSettings.CRF = 20;
                videoSettings.EncoderPreset = EncoderPreset.Fast;
            }

            // ВАЖНО: AAC-энкодер принимает кадры строго по 1024 сэмпла
            // (avcodec_send_frame вернёт EINVAL при несовпадении nb_samples и frame_size).
            var audioSettings = new AudioEncoderSettings(segment.SampleRate, segment.Channels, AudioCodec.AAC)
            {
                Bitrate = 192_000,
                SamplesPerFrame = 1024,
                SampleFormat = SampleFormat.SingleP
            };

            using var output = MediaBuilder
                .CreateContainer(outputPath, ContainerFormat.MP4)
                .WithVideo(videoSettings)
                .WithAudio(audioSettings)
                .Create();

            // 3. Рисуем кадры.
            var device = CanvasDevice.GetSharedDevice();
            using var renderTarget = new CanvasRenderTarget(device, format.Width, format.Height, 96);

            // Без ConfigureAwait(false): после await нужно остаться на UI-потоке,
            // иначе SetCoverColor (DependencyProperty) упадёт с RPC_E_WRONG_THREAD.
            CanvasBitmap coverBitmap = await LoadCoverAsync(device, project);

            // Рендереры для всех слоёв проекта (слоёв одного типа может быть много).
            var layerRenderers = await LayerRenderSet.BuildAsync(
                device,
                project,
                plan.DurationSeconds,
                segment.Envelope);

            // Подбираем цвет текста под обложку, чтобы он не сливался с фоном.
            var coverColor = ComputeAverageColor(coverBitmap);
            foreach (var layer in project.Layers)
                layerRenderers.Get(layer.Id)?.Lyrics?.SetCoverColor(coverColor);

            // Тяжёлая часть (рендер кадров + запись аудио) — в фоне, чтобы UI не зависал.
            await Task.Run(() =>
            {
                var clipStreams = new Dictionary<string, MediaFile>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    int totalFrames = Math.Max(1, (int)Math.Ceiling(plan.DurationSeconds * format.Fps));
                    var envelope = segment.Envelope;

                    int channels = Math.Max(1, segment.Channels);
                    int totalAudioSamples = segment.InterleavedStereo.Length / channels;
                    int maxAudioSamples = (int)Math.Min(
                        totalAudioSamples,
                        (long)Math.Round(totalFrames / (double)format.Fps * segment.SampleRate));

                    var audioWriter = new AudioWriter(output, segment, audioSettings.SamplesPerFrame);
                    var pulseState = new CoverPulseState();

                    for (int f = 0; f < totalFrames; f++)
                    {
                        token.ThrowIfCancellationRequested();

                        RenderFrame(
                            renderTarget,
                            device,
                            output,
                            project,
                            plan,
                            format,
                            coverBitmap,
                            layerRenderers,
                            clipStreams,
                            segment,
                            envelope,
                            pulseState,
                            f);

                        // Пишем аудио синхронно с видео, чтобы пакеты шли вперемешку
                        // (иначе муксер буферизует весь звук до конца видео).
                        int targetSample = (int)Math.Min(
                            maxAudioSamples,
                            (long)((f + 1) * (long)segment.SampleRate / format.Fps));

                        audioWriter.WriteUntil(targetSample);

                        if (f % 5 == 0)
                        {
                            double p = 0.15 + 0.75 * (f / (double)totalFrames);
                            progress?.Report(new RenderProgress { Stage = "Рендер кадров…", Fraction = p });
                        }
                    }

                    // Дописываем остаток аудио (если он есть).
                    audioWriter.WriteUntil(maxAudioSamples);
                    audioWriter.Flush();
                }
                finally
                {
                    foreach (var kv in clipStreams)
                    {
                        try { kv.Value?.Dispose(); } catch { /* ignore */ }
                    }

                    try { layerRenderers?.Dispose(); } catch { /* ignore */ }

                    coverBitmap?.Dispose();
                }
            }, token).ConfigureAwait(false);

            progress?.Report(new RenderProgress { Stage = "Готово", Fraction = 1.0 });
            return outputPath;
        }

        private static void RenderFrame(
            CanvasRenderTarget renderTarget,
            CanvasDevice device,
            MediaOutput output,
            EditProject project,
            EditPlan plan,
            StoryFormat format,
            CanvasBitmap coverBitmap,
            LayerRenderSet layerRenderers,
            Dictionary<string, MediaFile> clipStreams,
            AudioSegment segment,
            AudioEnvelope envelope,
            CoverPulseState pulseState,
            int frameIndex)
        {
            double t = frameIndex / (double)format.Fps;

            using (var ds = renderTarget.CreateDrawingSession())
            {
                DrawFrame(
                    ds,
                    device,
                    project,
                    plan,
                    format,
                    coverBitmap,
                    layerRenderers,
                    clipStreams,
                    segment,
                    envelope,
                    pulseState,
                    t);
            }

            var pixels = renderTarget.GetPixelBytes();
            var imageData = ImageData.FromArray(pixels, ImagePixelFormat.Bgra32, format.Width, format.Height);
            output.Video.AddFrame(imageData, TimeSpan.FromSeconds(t));
        }

        /// <summary>
        /// Рисует один кадр эдита в переданный <see cref="CanvasDrawingSession"/>.
        /// Используется и рендером видео, и превью, чтобы они выглядели одинаково.
        /// </summary>
        public static void DrawFrame(
            CanvasDrawingSession ds,
            CanvasDevice device,
            EditProject project,
            EditPlan plan,
            StoryFormat format,
            CanvasBitmap coverBitmap,
            LayerRenderSet layerRenderers,
            Dictionary<string, MediaFile> clipStreams,
            AudioSegment segment,
            AudioEnvelope envelope,
            CoverPulseState pulseState,
            double t)
        {
            var scene = plan?.SceneAt(t);
            float energy = envelope?.EnergyAt(t) ?? 0f;
            float coverEnergy = pulseState?.Update(energy, project.CoverPulseSmoothness) ?? energy;

            // Спектр для линии-осциллограммы Antigravity (как в превью).
            float[] bands = null;
            if (segment != null)
            {
                bands = new float[PreviewSpectrum.BandCount];
                PreviewSpectrum.Compute(segment.InterleavedStereo, segment.Channels, segment.SampleRate, t, bands);
            }

            ds.Clear(Colors.Black);

            bool drewVideo = false;

            if (scene != null && scene.Type == EditSceneType.Video && !string.IsNullOrEmpty(scene.VideoPath))
            {
                drewVideo = TryDrawVideoFrame(
                    ds, device, clipStreams, scene, t, format.Width, format.Height, energy);
            }

            // Слои рисуются в порядке списка (снизу вверх). Слоёв одного типа
            // может быть сколько угодно — у каждого свой рендерер и свои настройки.
            foreach (var layer in project.Layers)
            {
                if (layer == null || !layer.Enabled)
                    continue;

                float opacity = (float)Math.Clamp(layer.Opacity, 0.0, 1.0);
                if (opacity <= 0.001f)
                    continue;

                var renderers = layerRenderers?.Get(layer.Id);

                // Прозрачность слоя реализуется через активный слой Win2D.
                using var activeLayer = opacity < 0.999f ? ds.CreateLayer(opacity) : null;

                switch (layer.Kind)
                {
                    case EditLayerKind.Cover:
                        if (!drewVideo)
                        {
                            // Размываем фон обложки, чтобы при увеличении не было пикселизации.
                            DrawCoverBackground(ds, coverBitmap, format.Width, format.Height, t, coverEnergy, blur: true, pulseAmount: project.CoverPulseAmount, blurAmount: project.CoverBlurAmount);
                        }
                        break;

                    case EditLayerKind.Antigravity:
                        if (renderers?.Antigravity != null)
                        {
                            if (bands != null)
                                renderers.Antigravity.SetBands(bands);

                            renderers.Antigravity.Draw(ds, format.Width, format.Height, 1f / format.Fps, energy);
                        }
                        break;

                    case EditLayerKind.Lyrics:
                        if (renderers?.Lyrics != null && scene != null &&
                            (scene.Type == EditSceneType.Lyrics || scene.Type == EditSceneType.Cover))
                        {
                            renderers.Lyrics.Draw(ds, (project.StartSeconds + t) * 1000.0, format.Width, format.Height, energy);
                        }
                        break;

                    case EditLayerKind.Snow:
                        renderers?.Snow?.Draw(ds, format.Width, format.Height, 1f / format.Fps);
                        break;

                    case EditLayerKind.Branding:
                        renderers?.Branding?.Draw(ds, format.Width, format.Height);
                        break;

                    case EditLayerKind.Collage:
                        renderers?.Collage?.Draw(ds, format.Width, format.Height, t, energy);
                        break;

                    case EditLayerKind.TrackInfo:
                        renderers?.TrackInfo?.Draw(
                            ds,
                            format.Width,
                            format.Height,
                            coverBitmap,
                            project.TrackTitle,
                            project.TrackArtist);
                        break;
                }
            }
        }

        /// <summary>
        /// Сглаживает энергию для «дёргания» обложки: чем больше smoothness, тем плавнее.
        /// </summary>
        public sealed class CoverPulseState
        {
            private float _smoothed;

            public float Update(float energy, double smoothness)
            {
                float alpha = (float)Math.Clamp(1.0 - smoothness, 0.01, 1.0);
                _smoothed += (energy - _smoothed) * alpha;
                return _smoothed;
            }
        }

        /// <summary>
        /// Средний цвет обложки (BGRA-пиксели). Нужен для подбора контрастного цвета текста.
        /// </summary>
        private static Color ComputeAverageColor(CanvasBitmap bitmap)
        {
            if (bitmap == null)
                return Colors.Black;

            try
            {
                var pixels = bitmap.GetPixelBytes();
                long r = 0, g = 0, b = 0;
                int count = pixels.Length / 4;
                if (count == 0)
                    return Colors.Black;

                for (int i = 0; i < pixels.Length; i += 4)
                {
                    b += pixels[i];
                    g += pixels[i + 1];
                    r += pixels[i + 2];
                }

                return Color.FromArgb(255, (byte)(r / count), (byte)(g / count), (byte)(b / count));
            }
            catch
            {
                return Colors.Black;
            }
        }

        private static async Task<CanvasBitmap> LoadCoverAsync(CanvasDevice device, EditProject project)
        {
            try
            {
                if (project.CoverBytes != null && project.CoverBytes.Length > 0)
                {
                    using var ms = new MemoryStream(project.CoverBytes);
                    using var ras = ms.AsRandomAccessStream();
                    return await CanvasBitmap.LoadAsync(device, ras).AsTask().ConfigureAwait(false);
                }

                if (!string.IsNullOrWhiteSpace(project.CoverPath) && File.Exists(project.CoverPath))
                {
                    return await CanvasBitmap.LoadAsync(device, project.CoverPath).AsTask().ConfigureAwait(false);
                }
            }
            catch
            {
                // обложка недоступна — рисуем градиент
            }

            return null;
        }

        private static void DrawCoverBackground(
            CanvasDrawingSession ds,
            CanvasBitmap cover,
            float width,
            float height,
            double t,
            float energy,
            bool blur,
            double pulseAmount = 0.06,
            double blurAmount = 12.0)
        {
            if (cover == null)
            {
                DrawFallbackGradient(ds, width, height, t);
                return;
            }

            float zoom = 1.06f + (float)pulseAmount * Math.Clamp(energy, 0f, 1f) + 0.02f * (float)Math.Sin(t * 0.7);
            float panX = (float)Math.Sin(t * 0.25) * width * 0.015f;
            float panY = (float)Math.Cos(t * 0.21) * height * 0.015f;

            if (blur && blurAmount > 0.01)
            {
                using var blurEffect = new GaussianBlurEffect
                {
                    Source = cover,
                    BlurAmount = (float)Math.Clamp(blurAmount, 0.0, 60.0),
                    BorderMode = EffectBorderMode.Hard
                };
                DrawBitmapFill(ds, blurEffect, width, height, zoom, panX, panY);
                ds.FillRectangle(new Rect(0, 0, width, height), Color.FromArgb(80, 0, 0, 0));
            }
            else
            {
                DrawBitmapFill(ds, cover, width, height, zoom, panX, panY);
            }
        }

        private static void DrawFallbackGradient(CanvasDrawingSession ds, float width, float height, double t)
        {
            float hue = (float)((t * 12.0) % 360.0);
            var c1 = ColorFromHsv(hue, 0.55f, 0.35f);
            var c2 = ColorFromHsv((hue + 60f) % 360f, 0.65f, 0.15f);

            using var brush = new Microsoft.Graphics.Canvas.Brushes.CanvasLinearGradientBrush(ds, c1, c2);

            ds.FillRectangle(new Rect(0, 0, width, height), brush);
        }

        private static Color ColorFromHsv(float h, float s, float v)
        {
            float c = v * s;
            float x = c * (1 - Math.Abs((h / 60f) % 2 - 1));
            float m = v - c;
            float r, g, b;

            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }

            return Color.FromArgb(255,
                (byte)Math.Clamp((r + m) * 255f, 0, 255),
                (byte)Math.Clamp((g + m) * 255f, 0, 255),
                (byte)Math.Clamp((b + m) * 255f, 0, 255));
        }

        private static void DrawBitmapFill(
            CanvasDrawingSession ds,
            ICanvasImage image,
            float targetW,
            float targetH,
            float zoom,
            float panX,
            float panY)
        {
            var bounds = image.GetBounds(ds);
            float srcW = (float)bounds.Width;
            float srcH = (float)bounds.Height;
            if (srcW <= 0 || srcH <= 0)
                return;

            float scale = Math.Max(targetW / srcW, targetH / srcH) * zoom;
            float drawW = srcW * scale;
            float drawH = srcH * scale;
            float x = (targetW - drawW) / 2f + panX;
            float y = (targetH - drawH) / 2f + panY;

            ds.DrawImage(image, new Rect(x, y, drawW, drawH), new Rect(0, 0, srcW, srcH));
        }

        private static bool TryDrawVideoFrame(
            CanvasDrawingSession ds,
            CanvasDevice device,
            Dictionary<string, MediaFile> clipStreams,
            EditScene scene,
            double t,
            float width,
            float height,
            float energy)
        {
            try
            {
                if (!clipStreams.TryGetValue(scene.VideoPath, out var file))
                {
                    if (!File.Exists(scene.VideoPath))
                        return false;

                    file = MediaFile.Open(scene.VideoPath, new MediaOptions
                    {
                        StreamsToLoad = MediaMode.Video,
                        VideoPixelFormat = ImagePixelFormat.Bgra32
                    });
                    clipStreams[scene.VideoPath] = file;
                }

                var stream = file.Video;
                if (stream == null)
                    return false;

                double local = t - scene.StartSeconds;
                double srcTime = scene.VideoSourceStartSeconds + Math.Max(0, local);

                if (!stream.TryGetFrame(TimeSpan.FromSeconds(srcTime), out var frameData))
                    return false;

                var bytes = frameData.Data.ToArray();
                int frameW = frameData.ImageSize.Width;
                int frameH = frameData.ImageSize.Height;

                // Ориентация из метаданных: телефонные видео часто лежат «боком»
                // с флагом поворота — иначе вертикальный клип станет горизонтальным.
                int rotation = 0;
                try { rotation = (int)Math.Round(stream.Info.Rotation); } catch { /* нет метаданных */ }

                int rot = ((rotation % 360) + 360) % 360;
                if (rot != 0)
                {
                    bytes = RotateFrame(bytes, frameW, frameH, rot);
                    if (rot == 90 || rot == 270)
                        (frameW, frameH) = (frameH, frameW);
                }

                using var bitmap = CanvasBitmap.CreateFromBytes(
                    device,
                    bytes,
                    frameW,
                    frameH,
                    Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized);

                float zoom = 1.04f + 0.04f * Math.Clamp(energy, 0f, 1f);
                DrawBitmapFill(ds, bitmap, width, height, zoom, 0, 0);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Поворачивает BGRA-кадр на 90/180/270 градусов по часовой стрелке.
        /// </summary>
        private static byte[] RotateFrame(byte[] src, int srcW, int srcH, int rotationDegrees)
        {
            int rot = ((rotationDegrees % 360) + 360) % 360;
            if (rot == 0)
                return src;

            if (rot == 180)
            {
                var dst180 = new byte[src.Length];

                for (int y = 0; y < srcH; y++)
                {
                    for (int x = 0; x < srcW; x++)
                    {
                        int si = (y * srcW + x) * 4;
                        int di = ((srcH - 1 - y) * srcW + (srcW - 1 - x)) * 4;

                        dst180[di] = src[si];
                        dst180[di + 1] = src[si + 1];
                        dst180[di + 2] = src[si + 2];
                        dst180[di + 3] = src[si + 3];
                    }
                }

                return dst180;
            }

            int dstW = srcH;
            int dstH = srcW;
            var dst = new byte[dstW * dstH * 4];

            for (int y = 0; y < srcH; y++)
            {
                for (int x = 0; x < srcW; x++)
                {
                    int si = (y * srcW + x) * 4;

                    int dx;
                    int dy;

                    if (rot == 90)
                    {
                        dx = srcH - 1 - y;
                        dy = x;
                    }
                    else
                    {
                        dx = y;
                        dy = srcW - 1 - x;
                    }

                    int di = (dy * dstW + dx) * 4;

                    dst[di] = src[si];
                    dst[di + 1] = src[si + 1];
                    dst[di + 2] = src[si + 2];
                    dst[di + 3] = src[si + 3];
                }
            }

            return dst;
        }

        private static unsafe bool IsEncoderAvailable(FFmpeg.AutoGen.AVCodecID codecId)
        {
            return FFmpeg.AutoGen.ffmpeg.avcodec_find_encoder(codecId) != null;
        }

        /// <summary>
        /// Пишет аудио-кадры фиксированного размера (AAC требует ровно <c>frame_size</c> сэмплов).
        /// Неполные кадры накапливаются в буфере и дополняются нулями только в самом конце,
        /// иначе в середине трека появляются «дырки» из тишины и звук растягивается.
        /// </summary>
        private sealed class AudioWriter
        {
            private readonly MediaOutput output;
            private readonly AudioSegment segment;
            private readonly int channels;
            private readonly int samplesPerFrame;
            private readonly float[] pending;
            private int pendingCount;
            private int audioPos;
            private long audioPts;

            public AudioWriter(MediaOutput output, AudioSegment segment, int samplesPerFrame)
            {
                this.output = output;
                this.segment = segment;
                this.channels = Math.Max(1, segment.Channels);
                this.samplesPerFrame = Math.Max(1, samplesPerFrame);
                pending = new float[this.samplesPerFrame * this.channels];
            }

            public void WriteUntil(int targetSample)
            {
                if (output.Audio == null || segment.InterleavedStereo.Length == 0)
                    return;

                int totalSamples = segment.InterleavedStereo.Length / channels;
                targetSample = Math.Min(targetSample, totalSamples);

                while (audioPos < targetSample)
                {
                    int space = samplesPerFrame - pendingCount;
                    int take = Math.Min(space, targetSample - audioPos);

                    Array.Copy(
                        segment.InterleavedStereo,
                        audioPos * channels,
                        pending,
                        pendingCount * channels,
                        take * channels);

                    pendingCount += take;
                    audioPos += take;

                    if (pendingCount == samplesPerFrame)
                        EmitFrame();
                }
            }

            public void Flush()
            {
                if (output.Audio == null || segment.InterleavedStereo.Length == 0)
                    return;

                if (pendingCount > 0)
                {
                    Array.Clear(pending, pendingCount * channels, (samplesPerFrame - pendingCount) * channels);
                    pendingCount = samplesPerFrame;
                    EmitFrame();
                }
            }

            private void EmitFrame()
            {
                var channelData = new float[channels][];
                for (int c = 0; c < channels; c++)
                {
                    var arr = new float[samplesPerFrame];
                    for (int s = 0; s < samplesPerFrame; s++)
                        arr[s] = pending[s * channels + c];
                    channelData[c] = arr;
                }

                output.Audio.AddFrame(channelData, audioPts++);
                pendingCount = 0;
            }
        }
    }
}

using System;
using System.Diagnostics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Media.Playback;
using Windows.UI;

namespace VK_UI3.Visualization
{
    /// <summary>
    /// Win2D-спектр громкости для нижней панели плеера.
    ///
    /// Рисует <see cref="RealtimeAudioMeter.BandCount"/> ФИКСИРОВАННЫХ столбиков:
    /// каждый столбик — уровень своей частотной полосы (как эквалайзер).
    /// Столбики стоят на месте и лишь меняют высоту — это не «бегущая» волна.
    ///
    /// Данные приходят из <see cref="AudioFfmpegAnalyzer"/> (FFmpeg.AutoGen),
    /// который декодирует поток и считает RMS по полосовым фильтрам.
    ///
    /// Основан на <see cref="CanvasControl"/> (НЕ CanvasAnimatedControl): кадры
    /// двигает <see cref="CompositionTarget.Rendering"/> на UI-потоке.
    /// </summary>
    [TemplatePart(Name = PART_Canvas, Type = typeof(CanvasControl))]
    public sealed partial class AudioVisualizer : Control
    {
        private const string PART_Canvas = "PART_Canvas";

        // Число столбиков = число частотных полос.
        private const int BarCount = RealtimeAudioMeter.BandCount;

        // Сглаживание: подъём быстрый, спад плавный.
        private const float RiseFactor = 0.6f;
        private const float FallFactor = 0.14f;

        private CanvasControl _canvas;

        // Отображаемые (сглаженные) уровни столбиков.
        private readonly float[] _bars = new float[BarCount];

        // Буфер для чтения полос из анализатора.
        private readonly float[] _targets = new float[BarCount];

        private bool _isUnloaded = true;
        private bool _isRenderLoopRunning;

        private long _lastFrameTimestamp;
        private readonly Stopwatch _renderClock = new();
        private const double TargetFrameSeconds = 1.0 / 60.0;
        private double _frameAccumulator;

        private MediaPlayer _player;

        // Диагностическая строка.
        private string _lastDiag = "";

        public AudioVisualizer()
        {
            DefaultStyleKey = typeof(AudioVisualizer);
        }

        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            if (_canvas != null)
            {
                _canvas.Draw -= OnDraw;
                _canvas.CreateResources -= OnCreateResources;
            }

            _canvas = GetTemplateChild(PART_Canvas) as CanvasControl;
            if (_canvas == null)
                return;

            _isUnloaded = false;
            _canvas.ClearColor = Colors.Transparent;
            _canvas.IsHitTestVisible = false;

            _canvas.CreateResources -= OnCreateResources;
            _canvas.CreateResources += OnCreateResources;
            _canvas.Draw -= OnDraw;
            _canvas.Draw += OnDraw;

            Loaded -= OnLoaded;
            Loaded += OnLoaded;
            Unloaded -= OnUnloaded;
            Unloaded += OnUnloaded;
        }

        private void OnCreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args)
        {
            // Геометрии не кэшируем — рисуем прямоугольники напрямую.
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _isUnloaded = false;
            _player = VK_UI3.Services.MediaPlayerService.MediaPlayer;

            VK_UI3.Services.MediaPlayerService.AudioPlayedChangeEvent += OnTrackChanged;
            OnTrackChanged(VK_UI3.Services.MediaPlayerService.PlayingTrack, EventArgs.Empty);

            StartRenderLoop();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _isUnloaded = true;
            StopRenderLoop();

            VK_UI3.Services.MediaPlayerService.AudioPlayedChangeEvent -= OnTrackChanged;
            AudioFfmpegAnalyzer.Stop();
            RealtimeAudioMeter.Clear();
        }

        /// <summary>
        /// При смене трека перезапускает ffmpeg-анализатор на URL нового потока.
        /// </summary>
        private void OnTrackChanged(object sender, EventArgs e)
        {
            try
            {
                var track = sender as VK_UI3.Helpers.ExtendedAudio
                            ?? VK_UI3.Services.MediaPlayerService.PlayingTrack;
                var audio = track?.audio;
                if (audio == null)
                {
                    AudioFfmpegAnalyzer.Stop();
                    return;
                }

                string url = MusicX.Services.Player.Sources.MediaSourceBase.ResolveStreamUrl(audio);
                if (string.IsNullOrWhiteSpace(url))
                {
                    AudioFfmpegAnalyzer.Stop();
                    return;
                }

                AudioFfmpegAnalyzer.SetTrack(url);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioVisualizer] OnTrackChanged error: {ex.Message}");
            }
        }

        private void StartRenderLoop()
        {
            _isRenderLoopRunning = true;
            _renderClock.Restart();
            _lastFrameTimestamp = 0;
            CompositionTarget.Rendering -= OnCompositionRendering;
            CompositionTarget.Rendering += OnCompositionRendering;
        }

        private void StopRenderLoop()
        {
            _isRenderLoopRunning = false;
            CompositionTarget.Rendering -= OnCompositionRendering;
            _renderClock.Stop();
            _lastFrameTimestamp = 0;
        }

        private void OnCompositionRendering(object sender, object e)
        {
            if (!_isRenderLoopRunning || _isUnloaded || _canvas == null)
                return;

            try
            {
                long timestamp = _renderClock.ElapsedTicks;
                double deltaSeconds = _lastFrameTimestamp == 0
                    ? TargetFrameSeconds
                    : (double)(timestamp - _lastFrameTimestamp) / Stopwatch.Frequency;
                _lastFrameTimestamp = timestamp;

                if (deltaSeconds > 0.1) deltaSeconds = 0.1;
                if (double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds) || deltaSeconds <= 0)
                    deltaSeconds = TargetFrameSeconds;

                _frameAccumulator += deltaSeconds;
                if (_frameAccumulator < TargetFrameSeconds)
                    return;
                _frameAccumulator = 0;

                UpdateBars();

                _canvas.Invalidate();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioVisualizer] Render error: {ex.Message}");
            }
        }

        /// <summary>Обновляет высоты столбиков (сглаживание к текущим уровням полос).</summary>
        private void UpdateBars()
        {
            _player ??= VK_UI3.Services.MediaPlayerService.MediaPlayer;
            bool playing = _player?.PlaybackSession?.PlaybackState == MediaPlaybackState.Playing;

            RealtimeAudioMeter.CopyBands(_targets);

            for (int i = 0; i < BarCount; i++)
            {
                float target = playing ? _targets[i] : 0f;

                if (target > _bars[i])
                    _bars[i] += (target - _bars[i]) * RiseFactor;
                else
                    _bars[i] += (target - _bars[i]) * FallFactor;

                if (_bars[i] < 0.001f) _bars[i] = 0f;
            }

            _lastDiag = $"peak={RealtimeAudioMeter.CurrentPeak:F2} playing={(playing ? "yes" : "no")}";
        }

        private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
        {
            if (_isUnloaded)
                return;

            try
            {
                var ds = args.DrawingSession;
                float width = (float)sender.ActualWidth;
                float height = (float)sender.ActualHeight;
                if (width <= 1 || height <= 1)
                    return;

                float gap = 3f;
                float barWidth = Math.Max(1f, (width - gap * (BarCount - 1)) / BarCount);

                Color baseColor = GetAccentColor();

                for (int i = 0; i < BarCount; i++)
                {
                    float level = Math.Clamp(_bars[i], 0f, 1f);
                    // Нелинейное усиление: тихие полосы заметнее.
                    float boosted = (float)Math.Pow(level, 0.6);
                    float barHeight = Math.Max(2f, boosted * height);

                    float x = i * (barWidth + gap);
                    float y = height - barHeight;

                    // Лёгкий градиент по полосам: низ — акцент, верх — светлее.
                    Color color = Blend(baseColor, Colors.White, 0.35f * ((float)i / BarCount));

                    var rect = new Rect(x, y, barWidth, barHeight);
                    ds.FillRoundedRectangle(rect, barWidth / 2f, barWidth / 2f, color);
                }

                // Диагностика.
                ds.DrawText(_lastDiag, 2f, 2f, Colors.Lime, new CanvasTextFormat { FontSize = 10 });
            }
            catch
            {
                // Пропускаем повреждённый кадр.
            }
        }

        private static Color Blend(Color a, Color b, float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return Color.FromArgb(
                (byte)(a.A + (b.A - a.A) * t),
                (byte)(a.R + (b.R - a.R) * t),
                (byte)(a.G + (b.G - a.G) * t),
                (byte)(a.B + (b.B - a.B) * t));
        }

        private Color GetAccentColor()
        {
            try
            {
                if (Application.Current.Resources.TryGetValue("AccentFillColorDefaultBrush", out var res)
                    && res is SolidColorBrush brush)
                {
                    return brush.Color;
                }
            }
            catch { /* используем дефолт */ }

            // Фолбэк — фирменный синий VK.
            return Color.FromArgb(255, 0, 119, 255);
        }
    }
}

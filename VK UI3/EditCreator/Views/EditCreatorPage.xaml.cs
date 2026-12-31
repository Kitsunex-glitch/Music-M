using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using VK_UI3.Controls.BetterLyric;
using VK_UI3.EditCreator.Models;
using VK_UI3.EditCreator.Services;
using VK_UI3.Models;
using VK_UI3.Services.Player;
using VK_UI3.Views.ModalsPages;
using Windows.Storage.Pickers;

namespace VK_UI3.EditCreator.Views
{
    /// <summary>
    /// Создатель эдитов: превью с красивым текстом трека, обложка, добавление видео,
    /// выбор тайминга и формата, авто-создание эдита по амплитудам.
    /// </summary>
    public sealed partial class EditCreatorPage : Page
    {
        private static readonly HttpClient _http = new();

        private EditProject _project;
        private LyricsPage _lyricsPage;
        private CancellationTokenSource _cts;
        private string _lastOutputPath;
        private bool _initialized;

        private Microsoft.UI.Xaml.DispatcherTimer _previewTimer;
        private double _previewPosition;
        private bool _previewPlaying;
        private Windows.Media.Playback.MediaPlayer _previewPlayer;

        private Microsoft.UI.Xaml.DispatcherTimer _snowTimer;
        private double _snowBudget;
        private readonly Random _snowRandom = new();

        public EditCreatorPage()
        {
            InitializeComponent();

            FormatCombo.ItemsSource = StoryFormat.All;
            FormatCombo.SelectedIndex = 0;

            WordByWordCombo.ItemsSource = Enum.GetValues(typeof(LyricsWordByWordEffectMode));
            WordByWordCombo.SelectedItem = LyricsWordByWordEffectMode.Auto;
            AlignmentCombo.ItemsSource = Enum.GetValues(typeof(LyricsTextAlignmentType));
            AlignmentCombo.SelectedItem = LyricsTextAlignmentType.Center;
            DistortionCombo.ItemsSource = Enum.GetValues(typeof(LyricsDistortionMode));
            DistortionCombo.SelectedItem = LyricsDistortionMode.None;
            FontWeightCombo.ItemsSource = Enum.GetValues(typeof(LyricFontWeight));
            FontWeightCombo.SelectedItem = LyricFontWeight.SemiBold;
            OrientationCombo.ItemsSource = Enum.GetValues(typeof(LyricsContentOrientation));
            OrientationCombo.SelectedItem = LyricsContentOrientation.Vertical;
            GlowScopeCombo.ItemsSource = Enum.GetValues(typeof(LyricEffectScope));
            GlowScopeCombo.SelectedItem = LyricEffectScope.LongDurationSyllable;
            ScrollEasingTypeCombo.ItemsSource = Enum.GetValues(typeof(AnimationEasingType));
            ScrollEasingTypeCombo.SelectedItem = AnimationEasingType.Quad;
            ScrollEasingModeCombo.ItemsSource = Enum.GetValues(typeof(AnimationEaseMode));
            ScrollEasingModeCombo.SelectedItem = AnimationEaseMode.Out;

            SnowPresetCombo.ItemsSource = new[] { "—" }.Concat(VK_UI3.Services.ConfettiService.ColorPresets.Keys);
            SnowPresetCombo.SelectedIndex = 0;
            SnowShapeCombo.ItemsSource = new[] { "circle", "square", "star", "snowflake", "heart", "hexagon", "triangle", "leaf" };
            SnowShapeCombo.SelectedIndex = 0;

            AntigravityColorModeCombo.ItemsSource = Enum.GetValues(typeof(VK_UI3.Visualization.Antigravity.AntigravityColorMode));
            AntigravityColorModeCombo.SelectedItem = VK_UI3.Visualization.Antigravity.AntigravityColorMode.Conic;
            AntigravityShapeCombo.ItemsSource = Enum.GetValues(typeof(VK_UI3.Visualization.Antigravity.AntigravityParticleShape));
            AntigravityShapeCombo.SelectedItem = VK_UI3.Visualization.Antigravity.AntigravityParticleShape.Capsule;

            Loaded += EditCreatorPage_Loaded;
            Unloaded += EditCreatorPage_Unloaded;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (e.Parameter is VkNet.Model.Attachments.Audio track)
            {
                InitializeProject(track);
            }
        }

        private void InitializeProject(VkNet.Model.Attachments.Audio track)
        {
            if (track == null)
                return;

            double duration = track.Duration > 0 ? track.Duration : 180;

            string audioUrl = null;
            try
            {
                var resolved = AudioPlaybackResolver.Resolve(track, PlaybackType.Auto, true);
                audioUrl = resolved?.Url?.ToString();
            }
            catch
            {
                // fallback ниже
            }

            if (string.IsNullOrWhiteSpace(audioUrl))
                audioUrl = track.Url?.ToString();

            _project = new EditProject
            {
                Track = track,
                AudioUrl = audioUrl,
                TrackDurationSeconds = duration,
                StartSeconds = 0,
                EndSeconds = Math.Min(duration, 30),
                Format = StoryFormat.All[0]
            };

            TitleText.Text = string.IsNullOrWhiteSpace(track.Title) ? "Трек" : track.Title;
            ArtistText.Text = track.Artist ?? string.Empty;

            StartSlider.Maximum = duration;
            EndSlider.Maximum = duration;
            StartSlider.Value = _project.StartSeconds;
            EndSlider.Value = _project.EndSeconds;

            UpdateTimingLabels();

            ClipsList.ItemsSource = _project.Clips;

            ApplyFormatToPreview();

            _initialized = true;
        }

        private async void EditCreatorPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (!_initialized || _project == null)
                return;

            await LoadCoverAsync();
            await LoadLyricsAsync();
        }

        private void EditCreatorPage_Unloaded(object sender, RoutedEventArgs e)
        {
            try { _cts?.Cancel(); } catch { /* ignore */ }
            _cts?.Dispose();
            _cts = null;

            try { _lyricsPage?.Disable(); } catch { /* ignore */ }

            StopPreview();
            StopPreviewSnow();
        }

        private async Task LoadCoverAsync()
        {
            var coverUrl = _project.Track?.Album?.Thumb?.GetBestAvailablePhoto();
            if (string.IsNullOrWhiteSpace(coverUrl))
                return;

            try
            {
                var uri = new Uri(coverUrl);
                var bitmap = new BitmapImage(uri);
                CoverImage.Source = bitmap;
                PreviewCover.Source = bitmap;

                // Скачиваем байты для рендера.
                _project.CoverBytes = await _http.GetByteArrayAsync(uri);
                ApplyCoverColorToPreview();
            }
            catch
            {
                // обложка недоступна — рендер нарисует градиент
            }
        }

        private async Task LoadLyricsAsync()
        {
            try
            {
                _lyricsPage = new LyricsPage
                {
                    TrackOverride = _project.Track
                };

                var loadedTcs = new TaskCompletionSource<bool>();
                RoutedEventHandler loadedHandler = null;
                loadedHandler = (s, e) =>
                {
                    _lyricsPage.Loaded -= loadedHandler;
                    loadedTcs.TrySetResult(true);
                };
                _lyricsPage.Loaded += loadedHandler;

                LyricsHost.Content = _lyricsPage;

                await Task.WhenAny(loadedTcs.Task, Task.Delay(3000));

                // Загружаем текст напрямую (без запуска таймера/рендер-цикла скрытой страницы).
                _ = _lyricsPage.LoadLyricsAsync();

                // Ждём, пока текст загрузится (или истечёт таймаут).
                for (int i = 0; i < 80 && _lyricsPage.CurrentLyricsData == null; i++)
                    await Task.Delay(100);

                var data = _lyricsPage.CurrentLyricsData;
                if (data != null && data.LyricsLines != null && data.LyricsLines.Count > 0)
                {
                    _project.Lyrics = data;
                    PreviewLyrics.CurrentLyricsData = data;
                    PreviewLyrics.CurrentPosition = TimeSpan.FromSeconds(_project.StartSeconds);
                    PreviewPlaceholder.Visibility = Visibility.Collapsed;
                    ApplySettingsToPreview();
                }
                else
                {
                    PreviewPlaceholderText.Text = "Текст песни не найден";
                }

                _lyricsPage.Disable();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EditCreator] Ошибка загрузки текста: {ex.Message}");
                PreviewPlaceholderText.Text = "Не удалось загрузить текст";
            }
        }

        private void StartSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null)
                return;

            if (StartSlider.Value >= EndSlider.Value)
                EndSlider.Value = Math.Min(EndSlider.Maximum, StartSlider.Value + 1);

            _project.StartSeconds = StartSlider.Value;
            _project.EndSeconds = EndSlider.Value;

            UpdateTimingLabels();
            UpdatePreviewPosition();
        }

        private void EndSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null)
                return;

            if (EndSlider.Value <= StartSlider.Value)
                StartSlider.Value = Math.Max(StartSlider.Minimum, EndSlider.Value - 1);

            _project.StartSeconds = StartSlider.Value;
            _project.EndSeconds = EndSlider.Value;

            UpdateTimingLabels();
        }

        private void UpdateTimingLabels()
        {
            if (_project == null)
                return;

            StartLabel.Text = $"Начало: {FormatTime(_project.StartSeconds)}";
            EndLabel.Text = $"Конец: {FormatTime(_project.EndSeconds)}";
            DurationLabel.Text = $"Длительность: {FormatTime(_project.DurationSeconds)}";
        }

        private void UpdatePreviewPosition()
        {
            if (_project == null)
                return;

            try
            {
                PreviewLyrics.CurrentPosition = TimeSpan.FromSeconds(_project.StartSeconds);
            }
            catch
            {
                // превью может быть ещё не готово
            }
        }

        /// <summary>
        /// Применяет все настройки текста к превью-контролу BetterLyric.
        /// </summary>
        private void ApplySettingsToPreview()
        {
            if (_project == null)
                return;

            var s = _project.LyricsSettings;
            try
            {
                PreviewLyrics.IsDynamicLyricsFontSize = s.IsDynamicLyricsFontSize;
                PreviewLyrics.OriginalLyricsFontSize = s.OriginalLyricsFontSize;
                PreviewLyrics.TranslatedLyricsFontSize = s.TranslatedLyricsFontSize;
                PreviewLyrics.PhoneticLyricsFontSize = s.PhoneticLyricsFontSize;
                PreviewLyrics.LyricsWesternFontFamily = s.LyricsWesternFontFamily;
                PreviewLyrics.LyricsCJKFontFamily = s.LyricsCJKFontFamily;
                PreviewLyrics.LyricsFontWeight = s.LyricsFontWeight;
                PreviewLyrics.LyricsAlignmentType = s.LyricsAlignmentType;
                PreviewLyrics.LyricsLineContentOrientation = s.LyricsLineContentOrientation;
                PreviewLyrics.AutoWrap = s.AutoWrap;
                PreviewLyrics.LyricsLineOverallSpacingFactor = s.LyricsLineOverallSpacingFactor;
                PreviewLyrics.LyricsLineInnerSpacingFactor = s.LyricsLineInnerSpacingFactor;
                PreviewLyrics.IsRightToLeftLyric = s.IsRightToLeftLyric;
                PreviewLyrics.PlayingLineTopOffset = s.PlayingLineTopOffset;

                PreviewLyrics.PlayedOriginalLyricsOpacity = s.PlayedOriginalLyricsOpacity;
                PreviewLyrics.UnplayedOriginalLyricsOpacity = s.UnplayedOriginalLyricsOpacity;
                PreviewLyrics.TranslatedLyricsOpacity = s.TranslatedLyricsOpacity;
                PreviewLyrics.PhoneticLyricsOpacity = s.PhoneticLyricsOpacity;
                PreviewLyrics.NonCurrentLineFillColor = s.NonCurrentLineFillColor;
                PreviewLyrics.PlayedCurrentLineFillColor = s.PlayedCurrentLineFillColor;
                PreviewLyrics.UnplayedCurrentLineFillColor = s.UnplayedCurrentLineFillColor;
                PreviewLyrics.PlayedTextStrokeColor = s.PlayedTextStrokeColor;
                PreviewLyrics.UnplayedTextStrokeColor = s.UnplayedTextStrokeColor;
                PreviewLyrics.LyricsTextColor = s.LyricsTextColor;
                PreviewLyrics.LyricsStrokeColor = s.LyricsStrokeColor;
                PreviewLyrics.LyricsGlowColor = s.LyricsGlowColor;
                PreviewLyrics.LyricsFontStrokeWidth = s.LyricsFontStrokeWidth;

                PreviewLyrics.WordByWordEffectMode = s.WordByWordEffectMode;
                PreviewLyrics.IsLyricsBlurEffectEnabled = s.IsLyricsBlurEffectEnabled;
                PreviewLyrics.IsLyricsFadeOutEffectEnabled = s.IsLyricsFadeOutEffectEnabled;
                PreviewLyrics.IsLyricsOutOfSightEffectEnabled = s.IsLyricsOutOfSightEffectEnabled;
                PreviewLyrics.IsLyricsGlowEffectEnabled = s.IsLyricsGlowEffectEnabled;
                PreviewLyrics.LyricsGlowEffectScope = s.LyricsGlowEffectScope;
                PreviewLyrics.LyricsGlowEffectLongSyllableDuration = s.LyricsGlowEffectLongSyllableDuration;
                PreviewLyrics.IsLyricsGlowEffectAmountAutoAdjust = s.IsLyricsGlowEffectAmountAutoAdjust;
                PreviewLyrics.LyricsGlowEffectAmount = s.LyricsGlowEffectAmount;
                PreviewLyrics.IsLyricsShadowEffectEnabled = s.IsLyricsShadowEffectEnabled;
                PreviewLyrics.IsLyricsScaleEffectEnabled = s.IsLyricsScaleEffectEnabled;
                PreviewLyrics.LyricsScaleEffectLongSyllableDuration = s.LyricsScaleEffectLongSyllableDuration;
                PreviewLyrics.IsLyricsScaleEffectAmountAutoAdjust = s.IsLyricsScaleEffectAmountAutoAdjust;
                PreviewLyrics.LyricsScaleEffectAmount = s.LyricsScaleEffectAmount;
                PreviewLyrics.IsLyricsFloatAnimationEnabled = s.IsLyricsFloatAnimationEnabled;
                PreviewLyrics.IsLyricsFloatAnimationAmountAutoAdjust = s.IsLyricsFloatAnimationAmountAutoAdjust;
                PreviewLyrics.LyricsFloatAnimationAmount = s.LyricsFloatAnimationAmount;
                PreviewLyrics.LyricsFloatAnimationDuration = s.LyricsFloatAnimationDuration;

                PreviewLyrics.LyricsScrollEasingType = s.LyricsScrollEasingType;
                PreviewLyrics.LyricsScrollEasingMode = s.LyricsScrollEasingMode;
                PreviewLyrics.LyricsScrollDuration = s.LyricsScrollDuration;
                PreviewLyrics.LyricsScrollTopDuration = s.LyricsScrollTopDuration;
                PreviewLyrics.LyricsScrollBottomDuration = s.LyricsScrollBottomDuration;
                PreviewLyrics.LyricsScrollTopDelay = s.LyricsScrollTopDelay;
                PreviewLyrics.LyricsScrollBottomDelay = s.LyricsScrollBottomDelay;

                PreviewLyrics.IsFanLyricsEnabled = s.IsFanLyricsEnabled;
                PreviewLyrics.FanLyricsAngle = s.FanLyricsAngle;
                PreviewLyrics.Is3DLyricsEnabled = s.Is3DLyricsEnabled;
                PreviewLyrics.Lyrics3DXAngle = s.Lyrics3DXAngle;
                PreviewLyrics.Lyrics3DYAngle = s.Lyrics3DYAngle;
                PreviewLyrics.Lyrics3DZAngle = s.Lyrics3DZAngle;
                PreviewLyrics.Lyrics3DAutoFitLayout = s.Lyrics3DAutoFitLayout;
                PreviewLyrics.Lyrics3DDepth = s.Lyrics3DDepth;
                PreviewLyrics.Is3DSupersamplingEnabled = s.Is3DSupersamplingEnabled;
                PreviewLyrics.Lyrics3DSupersamplingScale = s.Lyrics3DSupersamplingScale;

                PreviewLyrics.IsLyricsBrethingEffectEnabled = s.IsLyricsBrethingEffectEnabled;
                PreviewLyrics.LyricsBreathingIntensity = s.LyricsBreathingIntensity;

                PreviewLyrics.LyricsDistortionMode = s.LyricsDistortionMode;
                PreviewLyrics.LyricsWaveAmplitude = s.LyricsWaveAmplitude;
                PreviewLyrics.LyricsWaveLength = s.LyricsWaveLength;
                PreviewLyrics.LyricsWaveSpeed = s.LyricsWaveSpeed;
                PreviewLyrics.LyricsCurveAmount = s.LyricsCurveAmount;
                PreviewLyrics.LyricsCurveRadius = s.LyricsCurveRadius;

                PreviewLyrics.IsLyricsMirrorEnabled = s.IsLyricsMirrorEnabled;
                PreviewLyrics.IsLyricsTrailEffectEnabled = s.IsLyricsTrailEffectEnabled;
                PreviewLyrics.LyricsTrailLength = s.LyricsTrailLength;
                PreviewLyrics.LyricsTrailOffset = s.LyricsTrailOffset;
                PreviewLyrics.LyricsTrailOpacity = s.LyricsTrailOpacity;
                PreviewLyrics.IsLyricsKaraokeWaveEnabled = s.IsLyricsKaraokeWaveEnabled;
                PreviewLyrics.LyricsKaraokeWaveWidth = s.LyricsKaraokeWaveWidth;
                PreviewLyrics.LyricsKaraokeWaveBoost = s.LyricsKaraokeWaveBoost;
                PreviewLyrics.LyricsShadowBlur = s.LyricsShadowBlur;
                PreviewLyrics.LyricsShadowOffsetX = s.LyricsShadowOffsetX;
                PreviewLyrics.LyricsShadowOffsetY = s.LyricsShadowOffsetY;
                PreviewLyrics.LyricsShadowColor = s.LyricsShadowColor;
                PreviewLyrics.IsMotionBlurEnabled = s.IsMotionBlurEnabled;
                PreviewLyrics.MotionBlurAmount = s.MotionBlurAmount;
                PreviewLyrics.IsMouseHitCacheEnabled = s.IsMouseHitCacheEnabled;

                PreviewLyrics.IsTranslationEnabled = s.IsTranslationEnabled;
                PreviewLyrics.IsPhoneticEnabled = s.IsPhoneticEnabled;
            }
            catch
            {
                // превью может быть ещё не готово
            }
        }

        /// <summary>
        /// Подгоняет размеры превью под выбранный формат (9:16, 16:9 и т.д.).
        /// </summary>
        private void ApplyFormatToPreview()
        {
            if (_project?.Format == null)
                return;

            try
            {
                PreviewCanvas.Width = _project.Format.Width;
                PreviewCanvas.Height = _project.Format.Height;
            }
            catch
            {
                // превью может быть ещё не готово
            }
        }

        /// <summary>
        /// Запускает/останавливает снежинки в превью и применяет их настройки.
        /// </summary>
        private void ApplySnowSettingsToPreview()
        {
            if (_project == null)
                return;

            try
            {
                if (!_project.SnowSettings.Enabled)
                {
                    StopPreviewSnow();
                    return;
                }

                if (_snowTimer == null)
                {
                    _snowTimer = new Microsoft.UI.Xaml.DispatcherTimer
                    {
                        Interval = TimeSpan.FromMilliseconds(33)
                    };
                    _snowTimer.Tick += SnowTimer_Tick;
                    _snowTimer.Start();
                }
            }
            catch
            {
                // превью может быть ещё не готово
            }
        }

        private void StopPreviewSnow()
        {
            if (_snowTimer != null)
            {
                _snowTimer.Stop();
                _snowTimer.Tick -= SnowTimer_Tick;
                _snowTimer = null;
            }

            try
            {
                PreviewSnow?.ClearParticles();
            }
            catch
            {
                // ignore
            }
        }

        private void SnowTimer_Tick(object sender, object e)
        {
            if (_project == null || !_project.SnowSettings.Enabled)
                return;

            try
            {
                var s = _project.SnowSettings;
                double emissionsPerSecond = Math.Clamp(s.Count * 1.2, 10, 1200);
                _snowBudget += emissionsPerSecond * 0.033;
                int count = (int)_snowBudget;
                if (count <= 0)
                    return;

                _snowBudget -= count;

                var shapes = s.Shapes is { Length: > 0 } ? s.Shapes : new[] { "circle" };
                string shape = shapes[_snowRandom.Next(shapes.Length)];

                var options = new VK_UI3.Confetti.ConfettiCannonOptions
                {
                    ParticleCount = count,
                    Angle = 90 + (_snowRandom.NextDouble() * 2 - 1) * 4,
                    Spread = 22,
                    StartVelocity = 4,
                    Gravity = 0.35,
                    Drift = (_snowRandom.NextDouble() * 2 - 1) * 0.8,
                    Ticks = Math.Max(20, s.Lifetime),
                    Scalar = 0.6 * (0.75 + _snowRandom.NextDouble() * 0.6),
                    Shapes = new List<string> { shape },
                    OvalScalar = shape == "circle" ? 0.5 : null,
                    Origin = new Windows.Foundation.Point(_snowRandom.NextDouble(), -0.05),
                    Colors = BuildPreviewSnowColors(s),
                };

                PreviewSnow?.Fire(options);
            }
            catch
            {
                // ignore
            }
        }

        private List<Windows.UI.Color> BuildPreviewSnowColors(VK_UI3.EditCreator.Models.SnowSettings s)
        {
            IReadOnlyList<Windows.UI.Color> palette;

            if (!string.IsNullOrEmpty(s.ColorPreset) &&
                VK_UI3.Services.ConfettiService.ColorPresets.TryGetValue(s.ColorPreset, out var preset))
            {
                palette = preset;
            }
            else if (s.UseRainbowColors)
            {
                palette = new[]
                {
                    Windows.UI.Color.FromArgb(255, 255, 0, 0),
                    Windows.UI.Color.FromArgb(255, 255, 165, 0),
                    Windows.UI.Color.FromArgb(255, 255, 255, 0),
                    Windows.UI.Color.FromArgb(255, 0, 128, 0),
                    Windows.UI.Color.FromArgb(255, 0, 191, 255),
                    Windows.UI.Color.FromArgb(255, 0, 0, 255),
                    Windows.UI.Color.FromArgb(255, 128, 0, 128),
                    Windows.UI.Color.FromArgb(255, 255, 192, 203),
                    Windows.UI.Color.FromArgb(255, 0, 255, 255),
                    Windows.UI.Color.FromArgb(255, 255, 215, 0),
                    Windows.UI.Color.FromArgb(255, 138, 43, 226),
                    Windows.UI.Color.FromArgb(255, 50, 205, 50),
                };
            }
            else
            {
                palette = new[] { s.Color };
            }

            double opacity = Math.Clamp(s.Opacity, 0, 100) / 100.0;
            var colors = new List<Windows.UI.Color>(palette.Count);
            int offset = palette.Count > 0 ? _snowRandom.Next(palette.Count) : 0;

            for (int i = 0; i < palette.Count; i++)
            {
                var c = palette[(i + offset) % palette.Count];
                colors.Add(Windows.UI.Color.FromArgb((byte)(c.A * opacity), c.R, c.G, c.B));
            }

            return colors;
        }

        /// <summary>
        /// Подбирает цвет текста в превью под цвет обложки, чтобы текст не сливался.
        /// </summary>
        private void ApplyCoverColorToPreview()
        {
            if (_project == null)
                return;

            try
            {
                var coverColor = ComputeCoverAverageColor();
                double luminance = (0.299 * coverColor.R + 0.587 * coverColor.G + 0.114 * coverColor.B) / 255.0;
                var textColor = luminance > 0.55
                    ? Windows.UI.Color.FromArgb(255, 20, 20, 20)
                    : Windows.UI.Color.FromArgb(255, 255, 255, 255);

                PreviewLyrics.NonCurrentLineFillColor = textColor;
                PreviewLyrics.PlayedCurrentLineFillColor = textColor;
                PreviewLyrics.UnplayedCurrentLineFillColor = textColor;
                PreviewLyrics.LyricsGlowColor = textColor;
            }
            catch
            {
                // ignore
            }
        }

        private Windows.UI.Color ComputeCoverAverageColor()
        {
            if (_project?.CoverBytes == null || _project.CoverBytes.Length == 0)
                return Windows.UI.Color.FromArgb(255, 0, 0, 0);

            try
            {
                // Простейшая оценка: берём каждый N-й пиксель (BGRA) из JPEG/PNG-байтов
                // нельзя без декодирования, поэтому используем средний цвет по байтам
                // как приближение (для тёмных/светлых обложек этого достаточно).
                long r = 0, g = 0, b = 0;
                int count = 0;
                for (int i = 0; i + 3 < _project.CoverBytes.Length; i += 4 * 64)
                {
                    b += _project.CoverBytes[i];
                    g += _project.CoverBytes[i + 1];
                    r += _project.CoverBytes[i + 2];
                    count++;
                }

                if (count == 0)
                    return Windows.UI.Color.FromArgb(255, 0, 0, 0);

                return Windows.UI.Color.FromArgb(255, (byte)(r / count), (byte)(g / count), (byte)(b / count));
            }
            catch
            {
                return Windows.UI.Color.FromArgb(255, 0, 0, 0);
            }
        }

        private void PreviewPlayButton_Click(object sender, RoutedEventArgs e)
        {
            if (_project == null)
                return;

            if (_previewPlaying)
            {
                StopPreview();
                return;
            }

            StartPreview();
        }

        private void StartPreview()
        {
            if (_project == null)
                return;

            _previewPlaying = true;
            _previewPosition = _project.StartSeconds;
            PreviewPlayButton.Content = "⏸ Пауза";
            PreviewLyrics.CurrentIsPlaying = true;

            StartPreviewAudio();

            _previewTimer?.Stop();
            _previewTimer = new Microsoft.UI.Xaml.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _previewTimer.Tick += PreviewTimer_Tick;
            _previewTimer.Start();
        }

        private void StartPreviewAudio()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(_project.AudioUrl))
                    return;

                _previewPlayer?.Dispose();
                _previewPlayer = new Windows.Media.Playback.MediaPlayer
                {
                    AutoPlay = false,
                    Volume = 1.0
                };
                _previewPlayer.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(_project.AudioUrl));
                _previewPlayer.PlaybackSession.Position = TimeSpan.FromSeconds(_project.StartSeconds);
                _previewPlayer.Play();
            }
            catch
            {
                // ignore
            }
        }

        private void StopPreview()
        {
            _previewPlaying = false;
            PreviewPlayButton.Content = "▶ Воспроизвести";
            PreviewLyrics.CurrentIsPlaying = false;

            try
            {
                _previewPlayer?.Pause();
                _previewPlayer?.Dispose();
                _previewPlayer = null;
            }
            catch
            {
                // ignore
            }

            if (_previewTimer != null)
            {
                _previewTimer.Stop();
                _previewTimer.Tick -= PreviewTimer_Tick;
                _previewTimer = null;
            }
        }

        private void PreviewTimer_Tick(object sender, object e)
        {
            if (_project == null || !_previewPlaying)
                return;

            _previewPosition += 0.033;
            if (_previewPosition >= _project.EndSeconds)
            {
                _previewPosition = _project.StartSeconds;
                try
                {
                    if (_previewPlayer != null)
                        _previewPlayer.PlaybackSession.Position = TimeSpan.FromSeconds(_project.StartSeconds);
                }
                catch
                {
                    // ignore
                }
            }

            try
            {
                PreviewLyrics.CurrentPosition = TimeSpan.FromSeconds(_previewPosition);
                UpdatePreviewSeekSlider();
                UpdatePreviewCoverTransform();
            }
            catch
            {
                // ignore
            }
        }

        /// <summary>
        /// Повторяет зум/пан обложки из рендера, чтобы превью совпадало с видео.
        /// </summary>
        private void UpdatePreviewCoverTransform()
        {
            if (_project == null || PreviewCoverTransform == null)
                return;

            try
            {
                double t = _previewPosition - _project.StartSeconds;
                float zoom = 1.06f + 0.02f * (float)Math.Sin(t * 0.7);
                float panX = (float)Math.Sin(t * 0.25) * (float)_project.Format.Width * 0.015f;
                float panY = (float)Math.Cos(t * 0.21) * (float)_project.Format.Height * 0.015f;

                PreviewCoverTransform.CenterX = _project.Format.Width / 2.0;
                PreviewCoverTransform.CenterY = _project.Format.Height / 2.0;
                PreviewCoverTransform.ScaleX = zoom;
                PreviewCoverTransform.ScaleY = zoom;
                PreviewCoverTransform.TranslateX = panX;
                PreviewCoverTransform.TranslateY = panY;
            }
            catch
            {
                // ignore
            }
        }

        private void PreviewSeekSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null)
                return;

            try
            {
                _previewPosition = _project.StartSeconds + PreviewSeekSlider.Value * Math.Max(0.01, _project.DurationSeconds);
                PreviewLyrics.CurrentPosition = TimeSpan.FromSeconds(_previewPosition);

                if (_previewPlayer != null)
                    _previewPlayer.PlaybackSession.Position = TimeSpan.FromSeconds(_previewPosition);
            }
            catch
            {
                // ignore
            }
        }

        private void UpdatePreviewSeekSlider()
        {
            if (_project == null || PreviewSeekSlider == null)
                return;

            try
            {
                double duration = Math.Max(0.01, _project.DurationSeconds);
                double value = Math.Clamp((_previewPosition - _project.StartSeconds) / duration, 0.0, 1.0);
                PreviewSeekSlider.Value = value;
            }
            catch
            {
                // ignore
            }
        }

        private static string FormatTime(double seconds)
        {
            if (seconds < 0) seconds = 0;
            var ts = TimeSpan.FromSeconds(seconds);
            return ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
                : $"{ts.Minutes}:{ts.Seconds:00}";
        }

        private void FormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project != null && FormatCombo.SelectedItem is StoryFormat format)
            {
                _project.Format = format;
                ApplyFormatToPreview();
            }
        }

        private async void AddVideosButton_Click(object sender, RoutedEventArgs e)
        {
            if (_project == null)
                return;

            try
            {
                var picker = new FileOpenPicker
                {
                    ViewMode = PickerViewMode.Thumbnail,
                    SuggestedStartLocation = PickerLocationId.VideosLibrary
                };

                picker.FileTypeFilter.Add(".mp4");
                picker.FileTypeFilter.Add(".mov");
                picker.FileTypeFilter.Add(".mkv");
                picker.FileTypeFilter.Add(".webm");
                picker.FileTypeFilter.Add(".avi");
                picker.FileTypeFilter.Add(".m4v");

                var window = App.m_window;
                var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hWnd);

                var files = await picker.PickMultipleFilesAsync();
                if (files == null)
                    return;

                foreach (var file in files)
                {
                    _project.Clips.Add(new EditClip
                    {
                        Path = file.Path,
                        DurationSeconds = 0
                    });
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EditCreator] Ошибка выбора видео: {ex.Message}");
            }
        }

        private void RemoveClip_Click(object sender, RoutedEventArgs e)
        {
            if (_project == null)
                return;

            if (sender is Button button && button.Tag is EditClip clip)
                _project.Clips.Remove(clip);
        }

        // ---- Настройки обложки ----

        private void CoverPulseSmoothnessSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.CoverPulseSmoothness = CoverPulseSmoothnessSlider.Value;
            CoverPulseSmoothnessLabel.Text = $"Плавность дёргания: {CoverPulseSmoothnessSlider.Value:0.00}";
        }

        private void CoverPulseAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.CoverPulseAmount = CoverPulseAmountSlider.Value;
            CoverPulseAmountLabel.Text = $"Сила дёргания: {CoverPulseAmountSlider.Value:0.00}";
        }

        // ---- Настройки текста (BetterLyric) ----

        private void FontSizeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.OriginalLyricsFontSize = (int)FontSizeSlider.Value;
            FontSizeLabel.Text = $"Размер шрифта: {(int)FontSizeSlider.Value}";
            ApplySettingsToPreview();
        }

        private void PlayedOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.PlayedOriginalLyricsOpacity = (int)PlayedOpacitySlider.Value;
            PlayedOpacityLabel.Text = $"Проигранная часть: {(int)PlayedOpacitySlider.Value}%";
            ApplySettingsToPreview();
        }

        private void UnplayedOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.UnplayedOriginalLyricsOpacity = (int)UnplayedOpacitySlider.Value;
            UnplayedOpacityLabel.Text = $"Непроигранная часть: {(int)UnplayedOpacitySlider.Value}%";
            ApplySettingsToPreview();
        }

        private void StrokeWidthSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsFontStrokeWidth = (int)StrokeWidthSlider.Value;
            StrokeWidthLabel.Text = $"Обводка: {(int)StrokeWidthSlider.Value}";
            ApplySettingsToPreview();
        }

        private void PlayingLineTopOffsetSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.PlayingLineTopOffset = (int)PlayingLineTopOffsetSlider.Value;
            PlayingLineTopOffsetLabel.Text = $"Смещение текущей строки: {(int)PlayingLineTopOffsetSlider.Value}%";
            ApplySettingsToPreview();
        }

        private void LineSpacingSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsLineOverallSpacingFactor = LineSpacingSlider.Value;
            LineSpacingLabel.Text = $"Межстрочный интервал: {LineSpacingSlider.Value:0.0}";
            ApplySettingsToPreview();
        }

        private void GlowToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsGlowEffectEnabled = GlowToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void BlurToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsBlurEffectEnabled = BlurToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void ScaleToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsScaleEffectEnabled = ScaleToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void FloatToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsFloatAnimationEnabled = FloatToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void FadeOutToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsFadeOutEffectEnabled = FadeOutToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void OutOfSightToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsOutOfSightEffectEnabled = OutOfSightToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void ShadowToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsShadowEffectEnabled = ShadowToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void MirrorToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsMirrorEnabled = MirrorToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void TrailToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsTrailEffectEnabled = TrailToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void KaraokeWaveToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsKaraokeWaveEnabled = KaraokeWaveToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void Toggle3D_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Is3DLyricsEnabled = Toggle3D.IsOn;
            ApplySettingsToPreview();
        }

        private void FanToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsFanLyricsEnabled = FanToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void BreathingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsBrethingEffectEnabled = BreathingToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void WordByWordCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (WordByWordCombo.SelectedItem is LyricsWordByWordEffectMode mode)
                _project.LyricsSettings.WordByWordEffectMode = mode;
            ApplySettingsToPreview();
        }

        private void AlignmentCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (AlignmentCombo.SelectedItem is LyricsTextAlignmentType alignment)
                _project.LyricsSettings.LyricsAlignmentType = alignment;
            ApplySettingsToPreview();
        }

        private void DistortionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (DistortionCombo.SelectedItem is LyricsDistortionMode mode)
                _project.LyricsSettings.LyricsDistortionMode = mode;
            ApplySettingsToPreview();
        }

        // ---- Дополнительные настройки текста ----

        private void DynamicFontSizeToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsDynamicLyricsFontSize = DynamicFontSizeToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void TranslatedFontSizeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.TranslatedLyricsFontSize = (int)TranslatedFontSizeSlider.Value;
            TranslatedFontSizeLabel.Text = $"Размер перевода: {(int)TranslatedFontSizeSlider.Value}";
            ApplySettingsToPreview();
        }

        private void PhoneticFontSizeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.PhoneticLyricsFontSize = (int)PhoneticFontSizeSlider.Value;
            PhoneticFontSizeLabel.Text = $"Размер фонетики: {(int)PhoneticFontSizeSlider.Value}";
            ApplySettingsToPreview();
        }

        private void WesternFontBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsWesternFontFamily = WesternFontBox.Text;
            ApplySettingsToPreview();
        }

        private void CjkFontBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsCJKFontFamily = CjkFontBox.Text;
            ApplySettingsToPreview();
        }

        private void FontWeightCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (FontWeightCombo.SelectedItem is LyricFontWeight weight)
                _project.LyricsSettings.LyricsFontWeight = weight;
            ApplySettingsToPreview();
        }

        private void OrientationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (OrientationCombo.SelectedItem is LyricsContentOrientation orientation)
                _project.LyricsSettings.LyricsLineContentOrientation = orientation;
            ApplySettingsToPreview();
        }

        private void AutoWrapToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.AutoWrap = AutoWrapToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void RightToLeftToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsRightToLeftLyric = RightToLeftToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void InnerSpacingSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsLineInnerSpacingFactor = InnerSpacingSlider.Value;
            InnerSpacingLabel.Text = $"Внутренний интервал: {InnerSpacingSlider.Value:0.00}";
            ApplySettingsToPreview();
        }

        private void TranslatedOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.TranslatedLyricsOpacity = (int)TranslatedOpacitySlider.Value;
            TranslatedOpacityLabel.Text = $"Прозрачность перевода: {(int)TranslatedOpacitySlider.Value}%";
            ApplySettingsToPreview();
        }

        private void PhoneticOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.PhoneticLyricsOpacity = (int)PhoneticOpacitySlider.Value;
            PhoneticOpacityLabel.Text = $"Прозрачность фонетики: {(int)PhoneticOpacitySlider.Value}%";
            ApplySettingsToPreview();
        }

        private void TextColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsTextColor = args.NewColor;
            _project.LyricsSettings.NonCurrentLineFillColor = args.NewColor;
            _project.LyricsSettings.PlayedCurrentLineFillColor = args.NewColor;
            _project.LyricsSettings.UnplayedCurrentLineFillColor = args.NewColor;
            ApplySettingsToPreview();
        }

        private void GlowColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsGlowColor = args.NewColor;
            ApplySettingsToPreview();
        }

        private void StrokeColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsStrokeColor = args.NewColor;
            _project.LyricsSettings.PlayedTextStrokeColor = args.NewColor;
            _project.LyricsSettings.UnplayedTextStrokeColor = args.NewColor;
            ApplySettingsToPreview();
        }

        private void ShadowColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsShadowColor = args.NewColor;
            ApplySettingsToPreview();
        }

        private void GlowScopeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (GlowScopeCombo.SelectedItem is LyricEffectScope scope)
                _project.LyricsSettings.LyricsGlowEffectScope = scope;
            ApplySettingsToPreview();
        }

        private void GlowAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsGlowEffectAmount = (int)GlowAmountSlider.Value;
            GlowAmountLabel.Text = $"Сила свечения: {(int)GlowAmountSlider.Value}";
            ApplySettingsToPreview();
        }

        private void GlowAutoAdjustToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsGlowEffectAmountAutoAdjust = GlowAutoAdjustToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void ScaleAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScaleEffectAmount = (int)ScaleAmountSlider.Value;
            ScaleAmountLabel.Text = $"Сила масштаба: {(int)ScaleAmountSlider.Value}";
            ApplySettingsToPreview();
        }

        private void ScaleAutoAdjustToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsScaleEffectAmountAutoAdjust = ScaleAutoAdjustToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void FloatAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsFloatAnimationAmount = (int)FloatAmountSlider.Value;
            FloatAmountLabel.Text = $"Сила плавания: {(int)FloatAmountSlider.Value}";
            ApplySettingsToPreview();
        }

        private void FloatAutoAdjustToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsFloatAnimationAmountAutoAdjust = FloatAutoAdjustToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void FloatDurationSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsFloatAnimationDuration = (int)FloatDurationSlider.Value;
            FloatDurationLabel.Text = $"Длительность плавания: {(int)FloatDurationSlider.Value} мс";
            ApplySettingsToPreview();
        }

        private void ShadowBlurSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsShadowBlur = ShadowBlurSlider.Value;
            ShadowBlurLabel.Text = $"Размытие тени: {ShadowBlurSlider.Value:0}";
            ApplySettingsToPreview();
        }

        private void ShadowOffsetXSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsShadowOffsetX = ShadowOffsetXSlider.Value;
            ShadowOffsetXLabel.Text = $"Смещение тени X: {ShadowOffsetXSlider.Value:0}";
            ApplySettingsToPreview();
        }

        private void ShadowOffsetYSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsShadowOffsetY = ShadowOffsetYSlider.Value;
            ShadowOffsetYLabel.Text = $"Смещение тени Y: {ShadowOffsetYSlider.Value:0}";
            ApplySettingsToPreview();
        }

        private void TrailLengthSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsTrailLength = (int)TrailLengthSlider.Value;
            TrailLengthLabel.Text = $"Длина шлейфа: {(int)TrailLengthSlider.Value}";
            ApplySettingsToPreview();
        }

        private void TrailOffsetSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsTrailOffset = TrailOffsetSlider.Value;
            TrailOffsetLabel.Text = $"Смещение шлейфа: {TrailOffsetSlider.Value:0}";
            ApplySettingsToPreview();
        }

        private void TrailOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsTrailOpacity = TrailOpacitySlider.Value;
            TrailOpacityLabel.Text = $"Прозрачность шлейфа: {TrailOpacitySlider.Value:0}%";
        }

        private void KaraokeWaveWidthSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsKaraokeWaveWidth = KaraokeWaveWidthSlider.Value;
            KaraokeWaveWidthLabel.Text = $"Ширина караоке-волны: {KaraokeWaveWidthSlider.Value:0.00}";
            ApplySettingsToPreview();
        }

        private void KaraokeWaveBoostSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsKaraokeWaveBoost = KaraokeWaveBoostSlider.Value;
            KaraokeWaveBoostLabel.Text = $"Усиление караоке-волны: {KaraokeWaveBoostSlider.Value:0.00}";
            ApplySettingsToPreview();
        }

        private void MotionBlurToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsMotionBlurEnabled = MotionBlurToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void MotionBlurAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.MotionBlurAmount = MotionBlurAmountSlider.Value;
            MotionBlurAmountLabel.Text = $"Сила motion blur: {MotionBlurAmountSlider.Value:0}";
            ApplySettingsToPreview();
        }

        private void FanAngleSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.FanLyricsAngle = (int)FanAngleSlider.Value;
            FanAngleLabel.Text = $"Угол веера: {(int)FanAngleSlider.Value}";
            ApplySettingsToPreview();
        }

        private void Angle3DXSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DXAngle = (int)Angle3DXSlider.Value;
            Angle3DXLabel.Text = $"3D X: {(int)Angle3DXSlider.Value}";
            ApplySettingsToPreview();
        }

        private void Angle3DYSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DYAngle = (int)Angle3DYSlider.Value;
            Angle3DYLabel.Text = $"3D Y: {(int)Angle3DYSlider.Value}";
            ApplySettingsToPreview();
        }

        private void Angle3DZSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DZAngle = (int)Angle3DZSlider.Value;
            Angle3DZLabel.Text = $"3D Z: {(int)Angle3DZSlider.Value}";
            ApplySettingsToPreview();
        }

        private void Depth3DSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DDepth = (int)Depth3DSlider.Value;
            Depth3DLabel.Text = $"Глубина 3D: {(int)Depth3DSlider.Value}";
            ApplySettingsToPreview();
        }

        private void AutoFit3DToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DAutoFitLayout = AutoFit3DToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void SupersamplingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Is3DSupersamplingEnabled = SupersamplingToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void SupersamplingScaleSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DSupersamplingScale = (int)SupersamplingScaleSlider.Value;
            SupersamplingScaleLabel.Text = $"Кратность supersampling: {(int)SupersamplingScaleSlider.Value}";
            ApplySettingsToPreview();
        }

        private void WaveAmplitudeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsWaveAmplitude = WaveAmplitudeSlider.Value;
            WaveAmplitudeLabel.Text = $"Амплитуда волны: {WaveAmplitudeSlider.Value:0}";
            ApplySettingsToPreview();
        }

        private void WaveLengthSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsWaveLength = WaveLengthSlider.Value;
            WaveLengthLabel.Text = $"Длина волны: {WaveLengthSlider.Value:0}";
            ApplySettingsToPreview();
        }

        private void WaveSpeedSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsWaveSpeed = WaveSpeedSlider.Value;
            WaveSpeedLabel.Text = $"Скорость волны: {WaveSpeedSlider.Value:0}";
            ApplySettingsToPreview();
        }

        private void CurveAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsCurveAmount = CurveAmountSlider.Value;
            CurveAmountLabel.Text = $"Изгиб дуги: {CurveAmountSlider.Value:0}";
            ApplySettingsToPreview();
        }

        private void CurveRadiusSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsCurveRadius = CurveRadiusSlider.Value;
            CurveRadiusLabel.Text = $"Радиус дуги: {CurveRadiusSlider.Value:0}";
            ApplySettingsToPreview();
        }

        private void ScrollEasingTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (ScrollEasingTypeCombo.SelectedItem is AnimationEasingType type)
                _project.LyricsSettings.LyricsScrollEasingType = type;
            ApplySettingsToPreview();
        }

        private void ScrollEasingModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (ScrollEasingModeCombo.SelectedItem is AnimationEaseMode mode)
                _project.LyricsSettings.LyricsScrollEasingMode = mode;
            ApplySettingsToPreview();
        }

        private void ScrollDurationSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScrollDuration = (int)ScrollDurationSlider.Value;
            ScrollDurationLabel.Text = $"Длительность скролла: {(int)ScrollDurationSlider.Value} мс";
            ApplySettingsToPreview();
        }

        private void ScrollTopDurationSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScrollTopDuration = (int)ScrollTopDurationSlider.Value;
            ScrollTopDurationLabel.Text = $"Скролл вверх: {(int)ScrollTopDurationSlider.Value} мс";
            ApplySettingsToPreview();
        }

        private void ScrollBottomDurationSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScrollBottomDuration = (int)ScrollBottomDurationSlider.Value;
            ScrollBottomDurationLabel.Text = $"Скролл вниз: {(int)ScrollBottomDurationSlider.Value} мс";
            ApplySettingsToPreview();
        }

        private void ScrollTopDelaySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScrollTopDelay = (int)ScrollTopDelaySlider.Value;
            ScrollTopDelayLabel.Text = $"Задержка вверх: {(int)ScrollTopDelaySlider.Value} мс";
            ApplySettingsToPreview();
        }

        private void ScrollBottomDelaySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScrollBottomDelay = (int)ScrollBottomDelaySlider.Value;
            ScrollBottomDelayLabel.Text = $"Задержка вниз: {(int)ScrollBottomDelaySlider.Value} мс";
            ApplySettingsToPreview();
        }

        private void BreathingIntensitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsBreathingIntensity = (int)BreathingIntensitySlider.Value;
            BreathingIntensityLabel.Text = $"Интенсивность дыхания: {(int)BreathingIntensitySlider.Value}";
            ApplySettingsToPreview();
        }

        private void TranslationToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsTranslationEnabled = TranslationToggle.IsOn;
            ApplySettingsToPreview();
        }

        private void PhoneticToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsPhoneticEnabled = PhoneticToggle.IsOn;
            ApplySettingsToPreview();
        }

        // ---- Снежинки ----

        private void SnowEnabledToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.SnowSettings.Enabled = SnowEnabledToggle.IsOn;
            ApplySnowSettingsToPreview();
        }

        private void SnowCountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.SnowSettings.Count = (int)SnowCountSlider.Value;
            SnowCountLabel.Text = $"Количество снежинок: {(int)SnowCountSlider.Value}";
            ApplySnowSettingsToPreview();
        }

        private void SnowLifetimeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.SnowSettings.Lifetime = (int)SnowLifetimeSlider.Value;
            SnowLifetimeLabel.Text = $"Время жизни: {(int)SnowLifetimeSlider.Value}";
            ApplySnowSettingsToPreview();
        }

        private void SnowOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.SnowSettings.Opacity = (int)SnowOpacitySlider.Value;
            SnowOpacityLabel.Text = $"Прозрачность: {(int)SnowOpacitySlider.Value}%";
            ApplySnowSettingsToPreview();
        }

        private void SnowWindToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.SnowSettings.WindVariable = SnowWindToggle.IsOn;
            ApplySnowSettingsToPreview();
        }

        private void SnowRainbowToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.SnowSettings.UseRainbowColors = SnowRainbowToggle.IsOn;
            ApplySnowSettingsToPreview();
        }

        private void SnowColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
        {
            if (_project == null) return;
            _project.SnowSettings.Color = args.NewColor;
            ApplySnowSettingsToPreview();
        }

        private void SnowPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            var preset = SnowPresetCombo.SelectedItem as string;
            _project.SnowSettings.ColorPreset = preset == "—" ? string.Empty : (preset ?? string.Empty);
            ApplySnowSettingsToPreview();
        }

        private void SnowShapeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            var shape = SnowShapeCombo.SelectedItem as string;
            if (!string.IsNullOrEmpty(shape))
                _project.SnowSettings.Shapes = new[] { shape };
            ApplySnowSettingsToPreview();
        }

        // ---- Antigravity ----

        private void AntigravityEnabledToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.Enabled = AntigravityEnabledToggle.IsOn;
        }

        private void AntigravityCountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.ParticleCount = (int)AntigravityCountSlider.Value;
            AntigravityCountLabel.Text = $"Количество частиц: {(int)AntigravityCountSlider.Value}";
        }

        private void AntigravityOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.Opacity = AntigravityOpacitySlider.Value / 100.0;
            AntigravityOpacityLabel.Text = $"Прозрачность: {(int)AntigravityOpacitySlider.Value}%";
        }

        private void AntigravityColorModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (AntigravityColorModeCombo.SelectedItem is VK_UI3.Visualization.Antigravity.AntigravityColorMode mode)
                _project.AntigravitySettings.ColorMode = mode;
        }

        private void AntigravityShapeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (AntigravityShapeCombo.SelectedItem is VK_UI3.Visualization.Antigravity.AntigravityParticleShape shape)
                _project.AntigravitySettings.Shape = shape;
        }

        private void AntigravityMagnetSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.MagnetRadius = AntigravityMagnetSlider.Value;
            AntigravityMagnetLabel.Text = $"Радиус притяжения: {(int)AntigravityMagnetSlider.Value}";
        }

        private void AntigravityRingSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.RingRadius = AntigravityRingSlider.Value;
            AntigravityRingLabel.Text = $"Радиус кольца: {(int)AntigravityRingSlider.Value}";
        }

        private void AntigravityWaveSpeedSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.WaveSpeed = AntigravityWaveSpeedSlider.Value;
            AntigravityWaveSpeedLabel.Text = $"Скорость волны: {AntigravityWaveSpeedSlider.Value:0.00}";
        }

        private void AntigravityWaveAmpSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.WaveAmplitude = AntigravityWaveAmpSlider.Value;
            AntigravityWaveAmpLabel.Text = $"Амплитуда волны: {AntigravityWaveAmpSlider.Value:0.00}";
        }

        private void AntigravityWaveCountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.WaveCount = (int)AntigravityWaveCountSlider.Value;
            AntigravityWaveCountLabel.Text = $"Число волн: {(int)AntigravityWaveCountSlider.Value}";
        }

        private void AntigravitySizeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.ParticleSize = AntigravitySizeSlider.Value;
            AntigravitySizeLabel.Text = $"Размер частиц: {AntigravitySizeSlider.Value:0.00}";
        }

        private void AntigravityColorSpeedSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.ColorSpeed = AntigravityColorSpeedSlider.Value;
            AntigravityColorSpeedLabel.Text = $"Скорость цвета: {AntigravityColorSpeedSlider.Value:0.00}";
        }

        private void AntigravityRotationSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.RotationSpeed = AntigravityRotationSlider.Value;
            AntigravityRotationLabel.Text = $"Скорость вращения: {AntigravityRotationSlider.Value:0.00}";
        }

        private void AntigravityDepthSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.DepthFactor = AntigravityDepthSlider.Value;
            AntigravityDepthLabel.Text = $"Глубина сцены: {AntigravityDepthSlider.Value:0.00}";
        }

        private void AntigravityPulseSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.PulseSpeed = AntigravityPulseSlider.Value;
            AntigravityPulseLabel.Text = $"Скорость пульсации: {AntigravityPulseSlider.Value:0.00}";
        }

        private void AntigravityFieldSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.FieldStrength = AntigravityFieldSlider.Value;
            AntigravityFieldLabel.Text = $"Сила поля: {(int)AntigravityFieldSlider.Value}";
        }

        private void AntigravityAmbientSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.Ambient = AntigravityAmbientSlider.Value / 100.0;
            AntigravityAmbientLabel.Text = $"Базовая яркость: {(int)AntigravityAmbientSlider.Value}%";
        }

        private void AntigravityVarianceSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.Variance = AntigravityVarianceSlider.Value / 100.0;
            AntigravityVarianceLabel.Text = $"Разброс пульсации: {(int)AntigravityVarianceSlider.Value}%";
        }

        private void AntigravityLerpSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.LerpSpeed = AntigravityLerpSlider.Value;
            AntigravityLerpLabel.Text = $"Скорость отклика: {AntigravityLerpSlider.Value:0.00}";
        }

        private void AntigravityAutoToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.AutoAnimate = AntigravityAutoToggle.IsOn;
        }

        private void AntigravityAudioToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.AudioReactive = AntigravityAudioToggle.IsOn;
        }

        private void AntigravityLineToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.LineMode = AntigravityLineToggle.IsOn;
        }

        private void AntigravityInteractiveToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.Interactive = AntigravityInteractiveToggle.IsOn;
        }

        private void AntigravityClickBurstToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.AntigravitySettings.ClickBurst = AntigravityClickBurstToggle.IsOn;
        }

        private async void AutoCreateButton_Click(object sender, RoutedEventArgs e)
        {
            if (_project == null)
                return;

            if (string.IsNullOrWhiteSpace(_project.AudioUrl))
            {
                StatusText.Text = "Не удалось получить ссылку на аудио трека.";
                return;
            }

            if (_project.DurationSeconds < 1)
            {
                StatusText.Text = "Выберите фрагмент длительностью хотя бы 1 секунду.";
                return;
            }

            AutoCreateButton.IsEnabled = false;
            AddVideosButton.IsEnabled = false;
            OpenFolderButton.IsEnabled = false;
            RenderProgressBar.Value = 0;
            StatusText.Text = "Подготовка…";

            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            try
            {
                var progress = new Progress<RenderProgress>(p =>
                {
                    RenderProgressBar.Value = p.Fraction;
                    StatusText.Text = p.Stage;
                });

                // 1. Декодируем аудио и строим огибающую.
                var decodeProgress = new Progress<double>(p =>
                {
                    RenderProgressBar.Value = p * 0.15;
                    StatusText.Text = "Анализ амплитуд…";
                });

                var segment = await AudioSegmentDecoder.DecodeAsync(
                    _project.AudioUrl,
                    _project.StartSeconds,
                    _project.EndSeconds,
                    decodeProgress,
                    token);

                token.ThrowIfCancellationRequested();

                // 2. Авто-планировщик сцен по амплитудам.
                StatusText.Text = "Построение сцен…";
                var plan = AutoEditPlanner.Plan(_project, segment.Envelope);

                // 3. Рендер и кодирование.
                var outputDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                    "MusicM Edits");
                Directory.CreateDirectory(outputDir);

                var outputPath = Path.Combine(outputDir, _project.OutputFileName);

                var renderer = new EditRenderer();
                _lastOutputPath = await renderer.RenderAsync(
                    _project,
                    plan,
                    outputPath,
                    progress,
                    token,
                    segment);

                RenderProgressBar.Value = 1;
                StatusText.Text = $"Готово: {_lastOutputPath}";
                OpenFolderButton.IsEnabled = true;
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = "Создание отменено.";
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EditCreator] Ошибка рендера: {ex}");
                StatusText.Text = $"Ошибка: {ex.Message}";
            }
            finally
            {
                AutoCreateButton.IsEnabled = true;
                AddVideosButton.IsEnabled = true;
            }
        }

        private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var folder = !string.IsNullOrEmpty(_lastOutputPath)
                    ? Path.GetDirectoryName(_lastOutputPath)
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "MusicM Edits");

                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                    Process.Start(new ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EditCreator] Не удалось открыть папку: {ex.Message}");
            }
        }
    }
}

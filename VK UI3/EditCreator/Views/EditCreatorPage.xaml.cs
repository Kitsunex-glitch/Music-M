using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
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

        private Microsoft.UI.Xaml.DispatcherTimer _previewAnimTimer;
        private double _previewAnimTime;
        private float _previewPulseEnergy;

        private AudioEnvelope _previewEnvelope;
        private CancellationTokenSource _previewEnvelopeCts;
        private bool _previewEnvelopeLoading;

        private List<SettingsPreset> _presets = new();
        private SettingsBinder _coverBinder;
        private SettingsBinder _lyricsBinder;
        private SettingsBinder _snowBinder;
        private SettingsBinder _antigravityBinder;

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

            // Контрол Antigravity при загрузке применяет глобальные настройки приложения,
            // поэтому переприменяем настройки превью после его Loaded.
            PreviewAntigravity.Loaded += (s, e) => ApplyAntigravitySettingsToPreview();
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
            BindSettings();
            LoadPresets();
            ApplyAntigravitySettingsToPreview();
            StartPreviewAnimation();
            EnsurePreviewEnvelopeAsync();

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
            StopPreviewAnimation();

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
            InvalidatePreviewEnvelope();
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
            InvalidatePreviewEnvelope();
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
        /// Применяет настройки Antigravity к превью-контролу.
        /// </summary>
        private void ApplyAntigravitySettingsToPreview()
        {
            if (_project == null)
                return;

            try
            {
                var s = _project.AntigravitySettings;
                PreviewAntigravity.Visibility = s.Enabled ? Visibility.Visible : Visibility.Collapsed;
                if (!s.Enabled)
                    return;

                PreviewAntigravity.ApplySettings(new VK_UI3.Visualization.Antigravity.AntigravitySettingsSnapshot
                {
                    Enabled = s.Enabled,
                    AudioReactive = s.AudioReactive,
                    LineMode = s.LineMode,
                    Interactive = s.Interactive,
                    ClickBurst = s.ClickBurst,
                    AutoAnimate = s.AutoAnimate,
                    ParticleCount = s.ParticleCount,
                    Opacity = s.Opacity,
                    ColorMode = s.ColorMode,
                    Shape = s.Shape,
                    MagnetRadius = s.MagnetRadius,
                    RingRadius = s.RingRadius,
                    WaveSpeed = s.WaveSpeed,
                    WaveAmplitude = s.WaveAmplitude,
                    WaveCount = s.WaveCount,
                    ParticleSize = s.ParticleSize,
                    ColorSpeed = s.ColorSpeed,
                    RotationSpeed = s.RotationSpeed,
                    DepthFactor = s.DepthFactor,
                    PulseSpeed = s.PulseSpeed,
                    FieldStrength = s.FieldStrength,
                    Ambient = s.Ambient,
                    Variance = s.Variance,
                    LerpSpeed = s.LerpSpeed,
                });
            }
            catch
            {
                // превью может быть ещё не готово
            }
        }

        private void StartPreviewAnimation()
        {
            if (_previewAnimTimer != null)
                return;

            _previewAnimTimer = new Microsoft.UI.Xaml.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _previewAnimTimer.Tick += PreviewAnimTimer_Tick;
            _previewAnimTimer.Start();
        }

        private void StopPreviewAnimation()
        {
            if (_previewAnimTimer != null)
            {
                _previewAnimTimer.Stop();
                _previewAnimTimer.Tick -= PreviewAnimTimer_Tick;
                _previewAnimTimer = null;
            }
        }

        private void PreviewAnimTimer_Tick(object sender, object e)
        {
            if (_project == null)
                return;

            _previewAnimTime += 0.033;
            UpdatePreviewCoverTransform();
        }

        /// <summary>
        /// Строит огибающую амплитуд для превью тем же способом, что и рендер,
        /// чтобы дрожание обложки совпадало с итоговым видео.
        /// </summary>
        private async void EnsurePreviewEnvelopeAsync()
        {
            if (_project == null || string.IsNullOrWhiteSpace(_project.AudioUrl))
                return;

            if (_previewEnvelopeLoading)
                return;

            _previewEnvelopeLoading = true;
            try
            {
                _previewEnvelopeCts?.Cancel();
                _previewEnvelopeCts?.Dispose();
                _previewEnvelopeCts = new CancellationTokenSource();
                var token = _previewEnvelopeCts.Token;

                var segment = await AudioSegmentDecoder.DecodeAsync(
                    _project.AudioUrl,
                    _project.StartSeconds,
                    _project.EndSeconds,
                    null,
                    token);

                if (!token.IsCancellationRequested)
                    _previewEnvelope = segment?.Envelope;
            }
            catch (OperationCanceledException)
            {
                // ignore
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EditCreator] Не удалось построить огибающую для превью: {ex.Message}");
            }
            finally
            {
                _previewEnvelopeLoading = false;
            }
        }

        private void InvalidatePreviewEnvelope()
        {
            try { _previewEnvelopeCts?.Cancel(); } catch { /* ignore */ }
            _previewEnvelope = null;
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

            EnsurePreviewEnvelopeAsync();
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

                // Энергия берётся из той же огибающей, что и в рендере;
                // пока она не готова — синтетическая пульсация для наглядности.
                float rawEnergy = _previewEnvelope != null
                    ? _previewEnvelope.EnergyAt(t)
                    : (float)(0.5 + 0.5 * Math.Sin(_previewAnimTime * 6.0));
                float alpha = (float)Math.Clamp(1.0 - _project.CoverPulseSmoothness, 0.01, 1.0);
                _previewPulseEnergy += (rawEnergy - _previewPulseEnergy) * alpha;

                float zoom = 1.06f
                    + (float)_project.CoverPulseAmount * Math.Clamp(_previewPulseEnergy, 0f, 1f)
                    + 0.02f * (float)Math.Sin(t * 0.7);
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
                UpdatePreviewCoverTransform();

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

        // ---- Привязка настроек к UI ----

        private void BindSettings()
        {
            if (_project == null)
                return;

            // Обложка
            var coverBinder = new SettingsBinder(this, _project);
            _coverBinder = coverBinder;
            coverBinder.BindSlider("CoverPulseSmoothnessSlider", "CoverPulseSmoothness", "CoverPulseSmoothnessLabel", "Плавность дёргания: {0:0.00}");
            coverBinder.BindSlider("CoverPulseAmountSlider", "CoverPulseAmount", "CoverPulseAmountLabel", "Сила дёргания: {0:0.00}");

            // Текст (BetterLyric)
            var lyricsBinder = new SettingsBinder(this, _project.LyricsSettings, ApplySettingsToPreview);
            _lyricsBinder = lyricsBinder;
            lyricsBinder.BindSlider("FontSizeSlider", "OriginalLyricsFontSize", "FontSizeLabel", "Размер шрифта: {0:0}");
            lyricsBinder.BindSlider("PlayedOpacitySlider", "PlayedOriginalLyricsOpacity", "PlayedOpacityLabel", "Проигранная часть: {0:0}%");
            lyricsBinder.BindSlider("UnplayedOpacitySlider", "UnplayedOriginalLyricsOpacity", "UnplayedOpacityLabel", "Непроигранная часть: {0:0}%");
            lyricsBinder.BindSlider("StrokeWidthSlider", "LyricsFontStrokeWidth", "StrokeWidthLabel", "Обводка: {0:0}");
            lyricsBinder.BindSlider("PlayingLineTopOffsetSlider", "PlayingLineTopOffset", "PlayingLineTopOffsetLabel", "Смещение текущей строки: {0:0}%");
            lyricsBinder.BindSlider("LineSpacingSlider", "LyricsLineOverallSpacingFactor", "LineSpacingLabel", "Межстрочный интервал: {0:0.0}");
            lyricsBinder.BindSlider("TranslatedFontSizeSlider", "TranslatedLyricsFontSize", "TranslatedFontSizeLabel", "Размер перевода: {0:0}");
            lyricsBinder.BindSlider("PhoneticFontSizeSlider", "PhoneticLyricsFontSize", "PhoneticFontSizeLabel", "Размер фонетики: {0:0}");
            lyricsBinder.BindSlider("InnerSpacingSlider", "LyricsLineInnerSpacingFactor", "InnerSpacingLabel", "Внутренний интервал: {0:0.00}");
            lyricsBinder.BindSlider("TranslatedOpacitySlider", "TranslatedLyricsOpacity", "TranslatedOpacityLabel", "Прозрачность перевода: {0:0}%");
            lyricsBinder.BindSlider("PhoneticOpacitySlider", "PhoneticLyricsOpacity", "PhoneticOpacityLabel", "Прозрачность фонетики: {0:0}%");
            lyricsBinder.BindSlider("GlowAmountSlider", "LyricsGlowEffectAmount", "GlowAmountLabel", "Сила свечения: {0:0}");
            lyricsBinder.BindSlider("ScaleAmountSlider", "LyricsScaleEffectAmount", "ScaleAmountLabel", "Сила масштаба: {0:0}");
            lyricsBinder.BindSlider("FloatAmountSlider", "LyricsFloatAnimationAmount", "FloatAmountLabel", "Сила плавания: {0:0}");
            lyricsBinder.BindSlider("FloatDurationSlider", "LyricsFloatAnimationDuration", "FloatDurationLabel", "Длительность плавания: {0:0} мс");
            lyricsBinder.BindSlider("ShadowBlurSlider", "LyricsShadowBlur", "ShadowBlurLabel", "Размытие тени: {0:0}");
            lyricsBinder.BindSlider("ShadowOffsetXSlider", "LyricsShadowOffsetX", "ShadowOffsetXLabel", "Смещение тени X: {0:0}");
            lyricsBinder.BindSlider("ShadowOffsetYSlider", "LyricsShadowOffsetY", "ShadowOffsetYLabel", "Смещение тени Y: {0:0}");
            lyricsBinder.BindSlider("TrailLengthSlider", "LyricsTrailLength", "TrailLengthLabel", "Длина шлейфа: {0:0}");
            lyricsBinder.BindSlider("TrailOffsetSlider", "LyricsTrailOffset", "TrailOffsetLabel", "Смещение шлейфа: {0:0}");
            lyricsBinder.BindSlider("TrailOpacitySlider", "LyricsTrailOpacity", "TrailOpacityLabel", "Прозрачность шлейфа: {0:0}%");
            lyricsBinder.BindSlider("KaraokeWaveWidthSlider", "LyricsKaraokeWaveWidth", "KaraokeWaveWidthLabel", "Ширина караоке-волны: {0:0.00}");
            lyricsBinder.BindSlider("KaraokeWaveBoostSlider", "LyricsKaraokeWaveBoost", "KaraokeWaveBoostLabel", "Усиление караоке-волны: {0:0.00}");
            lyricsBinder.BindSlider("MotionBlurAmountSlider", "MotionBlurAmount", "MotionBlurAmountLabel", "Сила motion blur: {0:0}");
            lyricsBinder.BindSlider("FanAngleSlider", "FanLyricsAngle", "FanAngleLabel", "Угол веера: {0:0}");
            lyricsBinder.BindSlider("Angle3DXSlider", "Lyrics3DXAngle", "Angle3DXLabel", "3D X: {0:0}");
            lyricsBinder.BindSlider("Angle3DYSlider", "Lyrics3DYAngle", "Angle3DYLabel", "3D Y: {0:0}");
            lyricsBinder.BindSlider("Angle3DZSlider", "Lyrics3DZAngle", "Angle3DZLabel", "3D Z: {0:0}");
            lyricsBinder.BindSlider("Depth3DSlider", "Lyrics3DDepth", "Depth3DLabel", "Глубина 3D: {0:0}");
            lyricsBinder.BindSlider("SupersamplingScaleSlider", "Lyrics3DSupersamplingScale", "SupersamplingScaleLabel", "Кратность supersampling: {0:0}");
            lyricsBinder.BindSlider("WaveAmplitudeSlider", "LyricsWaveAmplitude", "WaveAmplitudeLabel", "Амплитуда волны: {0:0}");
            lyricsBinder.BindSlider("WaveLengthSlider", "LyricsWaveLength", "WaveLengthLabel", "Длина волны: {0:0}");
            lyricsBinder.BindSlider("WaveSpeedSlider", "LyricsWaveSpeed", "WaveSpeedLabel", "Скорость волны: {0:0}");
            lyricsBinder.BindSlider("CurveAmountSlider", "LyricsCurveAmount", "CurveAmountLabel", "Изгиб дуги: {0:0}");
            lyricsBinder.BindSlider("CurveRadiusSlider", "LyricsCurveRadius", "CurveRadiusLabel", "Радиус дуги: {0:0}");
            lyricsBinder.BindSlider("ScrollDurationSlider", "LyricsScrollDuration", "ScrollDurationLabel", "Длительность скролла: {0:0} мс");
            lyricsBinder.BindSlider("ScrollTopDurationSlider", "LyricsScrollTopDuration", "ScrollTopDurationLabel", "Скролл вверх: {0:0} мс");
            lyricsBinder.BindSlider("ScrollBottomDurationSlider", "LyricsScrollBottomDuration", "ScrollBottomDurationLabel", "Скролл вниз: {0:0} мс");
            lyricsBinder.BindSlider("ScrollTopDelaySlider", "LyricsScrollTopDelay", "ScrollTopDelayLabel", "Задержка вверх: {0:0} мс");
            lyricsBinder.BindSlider("ScrollBottomDelaySlider", "LyricsScrollBottomDelay", "ScrollBottomDelayLabel", "Задержка вниз: {0:0} мс");
            lyricsBinder.BindSlider("BreathingIntensitySlider", "LyricsBreathingIntensity", "BreathingIntensityLabel", "Интенсивность дыхания: {0:0}");

            lyricsBinder.BindToggle("GlowToggle", "IsLyricsGlowEffectEnabled");
            lyricsBinder.BindToggle("BlurToggle", "IsLyricsBlurEffectEnabled");
            lyricsBinder.BindToggle("ScaleToggle", "IsLyricsScaleEffectEnabled");
            lyricsBinder.BindToggle("FloatToggle", "IsLyricsFloatAnimationEnabled");
            lyricsBinder.BindToggle("FadeOutToggle", "IsLyricsFadeOutEffectEnabled");
            lyricsBinder.BindToggle("OutOfSightToggle", "IsLyricsOutOfSightEffectEnabled");
            lyricsBinder.BindToggle("ShadowToggle", "IsLyricsShadowEffectEnabled");
            lyricsBinder.BindToggle("MirrorToggle", "IsLyricsMirrorEnabled");
            lyricsBinder.BindToggle("TrailToggle", "IsLyricsTrailEffectEnabled");
            lyricsBinder.BindToggle("KaraokeWaveToggle", "IsLyricsKaraokeWaveEnabled");
            lyricsBinder.BindToggle("Toggle3D", "Is3DLyricsEnabled");
            lyricsBinder.BindToggle("FanToggle", "IsFanLyricsEnabled");
            lyricsBinder.BindToggle("BreathingToggle", "IsLyricsBrethingEffectEnabled");
            lyricsBinder.BindToggle("DynamicFontSizeToggle", "IsDynamicLyricsFontSize");
            lyricsBinder.BindToggle("AutoWrapToggle", "AutoWrap");
            lyricsBinder.BindToggle("RightToLeftToggle", "IsRightToLeftLyric");
            lyricsBinder.BindToggle("GlowAutoAdjustToggle", "IsLyricsGlowEffectAmountAutoAdjust");
            lyricsBinder.BindToggle("ScaleAutoAdjustToggle", "IsLyricsScaleEffectAmountAutoAdjust");
            lyricsBinder.BindToggle("FloatAutoAdjustToggle", "IsLyricsFloatAnimationAmountAutoAdjust");
            lyricsBinder.BindToggle("MotionBlurToggle", "IsMotionBlurEnabled");
            lyricsBinder.BindToggle("AutoFit3DToggle", "Lyrics3DAutoFitLayout");
            lyricsBinder.BindToggle("SupersamplingToggle", "Is3DSupersamplingEnabled");
            lyricsBinder.BindToggle("TranslationToggle", "IsTranslationEnabled");
            lyricsBinder.BindToggle("PhoneticToggle", "IsPhoneticEnabled");

            lyricsBinder.BindCombo<LyricsWordByWordEffectMode>("WordByWordCombo", "WordByWordEffectMode");
            lyricsBinder.BindCombo<LyricsTextAlignmentType>("AlignmentCombo", "LyricsAlignmentType");
            lyricsBinder.BindCombo<LyricsDistortionMode>("DistortionCombo", "LyricsDistortionMode");
            lyricsBinder.BindCombo<LyricFontWeight>("FontWeightCombo", "LyricsFontWeight");
            lyricsBinder.BindCombo<LyricsContentOrientation>("OrientationCombo", "LyricsLineContentOrientation");
            lyricsBinder.BindCombo<LyricEffectScope>("GlowScopeCombo", "LyricsGlowEffectScope");
            lyricsBinder.BindCombo<AnimationEasingType>("ScrollEasingTypeCombo", "LyricsScrollEasingType");
            lyricsBinder.BindCombo<AnimationEaseMode>("ScrollEasingModeCombo", "LyricsScrollEasingMode");

            lyricsBinder.BindColor("TextColorPicker", "LyricsTextColor");
            lyricsBinder.BindColor("GlowColorPicker", "LyricsGlowColor");
            lyricsBinder.BindColor("StrokeColorPicker", "LyricsStrokeColor");
            lyricsBinder.BindColor("ShadowColorPicker", "LyricsShadowColor");

            lyricsBinder.BindText("WesternFontBox", "LyricsWesternFontFamily");
            lyricsBinder.BindText("CjkFontBox", "LyricsCJKFontFamily");

            // Снежинки
            var snowBinder = new SettingsBinder(this, _project.SnowSettings, ApplySnowSettingsToPreview);
            _snowBinder = snowBinder;
            snowBinder.BindToggle("SnowEnabledToggle", "Enabled");
            snowBinder.BindSlider("SnowCountSlider", "Count", "SnowCountLabel", "Количество снежинок: {0:0}");
            snowBinder.BindSlider("SnowLifetimeSlider", "Lifetime", "SnowLifetimeLabel", "Время жизни: {0:0}");
            snowBinder.BindSlider("SnowOpacitySlider", "Opacity", "SnowOpacityLabel", "Прозрачность: {0:0}%");
            snowBinder.BindToggle("SnowWindToggle", "WindVariable");
            snowBinder.BindToggle("SnowRainbowToggle", "UseRainbowColors");
            snowBinder.BindColor("SnowColorPicker", "Color");

            // Antigravity
            var antigravityBinder = new SettingsBinder(this, _project.AntigravitySettings, ApplyAntigravitySettingsToPreview);
            _antigravityBinder = antigravityBinder;
            antigravityBinder.BindToggle("AntigravityEnabledToggle", "Enabled");
            antigravityBinder.BindSlider("AntigravityCountSlider", "ParticleCount", "AntigravityCountLabel", "Количество частиц: {0:0}");
            antigravityBinder.BindSlider("AntigravityOpacitySlider", "Opacity", "AntigravityOpacityLabel", "Прозрачность: {0:0}%", 100.0);
            antigravityBinder.BindCombo<VK_UI3.Visualization.Antigravity.AntigravityColorMode>("AntigravityColorModeCombo", "ColorMode");
            antigravityBinder.BindCombo<VK_UI3.Visualization.Antigravity.AntigravityParticleShape>("AntigravityShapeCombo", "Shape");
            antigravityBinder.BindSlider("AntigravityMagnetSlider", "MagnetRadius", "AntigravityMagnetLabel", "Радиус притяжения: {0:0}");
            antigravityBinder.BindSlider("AntigravityRingSlider", "RingRadius", "AntigravityRingLabel", "Радиус кольца: {0:0}");
            antigravityBinder.BindSlider("AntigravityWaveSpeedSlider", "WaveSpeed", "AntigravityWaveSpeedLabel", "Скорость волны: {0:0.00}");
            antigravityBinder.BindSlider("AntigravityWaveAmpSlider", "WaveAmplitude", "AntigravityWaveAmpLabel", "Амплитуда волны: {0:0.00}");
            antigravityBinder.BindSlider("AntigravityWaveCountSlider", "WaveCount", "AntigravityWaveCountLabel", "Число волн: {0:0}");
            antigravityBinder.BindSlider("AntigravitySizeSlider", "ParticleSize", "AntigravitySizeLabel", "Размер частиц: {0:0.00}");
            antigravityBinder.BindSlider("AntigravityColorSpeedSlider", "ColorSpeed", "AntigravityColorSpeedLabel", "Скорость цвета: {0:0.00}");
            antigravityBinder.BindSlider("AntigravityRotationSlider", "RotationSpeed", "AntigravityRotationLabel", "Скорость вращения: {0:0.00}");
            antigravityBinder.BindSlider("AntigravityDepthSlider", "DepthFactor", "AntigravityDepthLabel", "Глубина сцены: {0:0.00}");
            antigravityBinder.BindSlider("AntigravityPulseSlider", "PulseSpeed", "AntigravityPulseLabel", "Скорость пульсации: {0:0.00}");
            antigravityBinder.BindSlider("AntigravityFieldSlider", "FieldStrength", "AntigravityFieldLabel", "Сила поля: {0:0}");
            antigravityBinder.BindSlider("AntigravityAmbientSlider", "Ambient", "AntigravityAmbientLabel", "Базовая яркость: {0:0}%", 100.0);
            antigravityBinder.BindSlider("AntigravityVarianceSlider", "Variance", "AntigravityVarianceLabel", "Разброс пульсации: {0:0}%", 100.0);
            antigravityBinder.BindSlider("AntigravityLerpSlider", "LerpSpeed", "AntigravityLerpLabel", "Скорость отклика: {0:0.00}");
            antigravityBinder.BindToggle("AntigravityAutoToggle", "AutoAnimate");
            antigravityBinder.BindToggle("AntigravityAudioToggle", "AudioReactive");
            antigravityBinder.BindToggle("AntigravityLineToggle", "LineMode");
            antigravityBinder.BindToggle("AntigravityInteractiveToggle", "Interactive");
            antigravityBinder.BindToggle("AntigravityClickBurstToggle", "ClickBurst");
        }

        // ---- Пресеты настроек ----

        private void LoadPresets()
        {
            _presets = SettingsPresetStore.Load();
            RefreshPresetCombo();
        }

        private void RefreshPresetCombo(string selectName = null)
        {
            PresetCombo.ItemsSource = null;
            PresetCombo.ItemsSource = _presets;

            if (!string.IsNullOrEmpty(selectName))
            {
                var match = _presets.FirstOrDefault(p => string.Equals(p.Name, selectName, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                    PresetCombo.SelectedItem = match;
            }
        }

        private void RefreshSettingsUi()
        {
            _coverBinder?.Refresh();
            _lyricsBinder?.Refresh();
            _snowBinder?.Refresh();
            _antigravityBinder?.Refresh();

            ApplySettingsToPreview();
            ApplySnowSettingsToPreview();
            ApplyAntigravitySettingsToPreview();
            UpdatePreviewCoverTransform();
        }

        private static void CopyProperties(object source, object target)
        {
            if (source == null || target == null)
                return;

            foreach (var prop in source.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead || !prop.CanWrite)
                    continue;

                prop.SetValue(target, prop.GetValue(source));
            }
        }

        private SettingsPreset CaptureCurrentPreset(string name)
        {
            var preset = new SettingsPreset { Name = name };
            CopyProperties(_project.LyricsSettings, preset.LyricsSettings);
            CopyProperties(_project.SnowSettings, preset.SnowSettings);
            CopyProperties(_project.AntigravitySettings, preset.AntigravitySettings);
            preset.CoverPulseSmoothness = _project.CoverPulseSmoothness;
            preset.CoverPulseAmount = _project.CoverPulseAmount;
            return preset;
        }

        private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null)
                return;

            if (PresetCombo.SelectedItem is not SettingsPreset preset)
                return;

            CopyProperties(preset.LyricsSettings, _project.LyricsSettings);
            CopyProperties(preset.SnowSettings, _project.SnowSettings);
            CopyProperties(preset.AntigravitySettings, _project.AntigravitySettings);
            _project.CoverPulseSmoothness = preset.CoverPulseSmoothness;
            _project.CoverPulseAmount = preset.CoverPulseAmount;

            PresetNameBox.Text = preset.Name;
            RefreshSettingsUi();
            StatusText.Text = $"Применён пресет «{preset.Name}».";
        }

        private void PresetSaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_project == null)
                return;

            string name = PresetNameBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                name = $"Пресет {_presets.Count + 1}";

            var existing = _presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                CopyProperties(_project.LyricsSettings, existing.LyricsSettings);
                CopyProperties(_project.SnowSettings, existing.SnowSettings);
                CopyProperties(_project.AntigravitySettings, existing.AntigravitySettings);
                existing.CoverPulseSmoothness = _project.CoverPulseSmoothness;
                existing.CoverPulseAmount = _project.CoverPulseAmount;
            }
            else
            {
                _presets.Add(CaptureCurrentPreset(name));
            }

            SettingsPresetStore.Save(_presets);
            RefreshPresetCombo(name);
            StatusText.Text = $"Пресет «{name}» сохранён.";
        }

        private void PresetRenameButton_Click(object sender, RoutedEventArgs e)
        {
            if (PresetCombo.SelectedItem is not SettingsPreset preset)
                return;

            string name = PresetNameBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                return;

            preset.Name = name;
            SettingsPresetStore.Save(_presets);
            RefreshPresetCombo(name);
            StatusText.Text = $"Пресет переименован в «{name}».";
        }

        private void PresetDeleteButton_Click(object sender, RoutedEventArgs e)
        {
            if (PresetCombo.SelectedItem is not SettingsPreset preset)
                return;

            _presets.Remove(preset);
            SettingsPresetStore.Save(_presets);
            RefreshPresetCombo();
            PresetNameBox.Text = string.Empty;
            StatusText.Text = $"Пресет «{preset.Name}» удалён.";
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

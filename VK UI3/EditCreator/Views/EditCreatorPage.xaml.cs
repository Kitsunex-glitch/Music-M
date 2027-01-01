using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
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
        private double _snowWindCurrent;
        private double _snowWindTarget;
        private double _snowWindAngleCurrent;
        private double _snowWindAngleTarget;
        private int _snowWindTicksLeft;
        private int _snowGustTicksLeft;
        private double _snowGustStrength;

        private Microsoft.UI.Xaml.DispatcherTimer _previewAnimTimer;
        private double _previewAnimTime;
        private float _previewPulseEnergy;
        private readonly float[] _previewAudioBands = new float[VK_UI3.Visualization.RealtimeAudioMeter.BandCount];

        private AudioEnvelope _previewEnvelope;
        private AudioSegment _previewSegment;
        private CancellationTokenSource _previewEnvelopeCts;
        private bool _previewEnvelopeLoading;
        private bool _previewEnvelopePending;

        private List<SettingsPreset> _presets = new();
        private SettingsBinder _coverBinder;
        private SettingsBinder _lyricsBinder;
        private SettingsBinder _snowBinder;
        private SettingsBinder _antigravityBinder;
        private SettingsBinder _brandingBinder;
        private SettingsBinder _collageBinder;

        private readonly List<LayerItem> _layerItems = new();
        private bool _layerListUpdating;
        private DevWinUI.BlurEffectManager _previewBlurManager;

        private CanvasBitmap _previewCoverBitmap;
        private LyricsFrameRenderer _previewLyricsRenderer;
        private SnowFrameRenderer _previewSnowRenderer;
        private AntigravityFrameRenderer _previewAntigravityRenderer;
        private BrandingFrameRenderer _previewBrandingRenderer;
        private CollageFrameRenderer _previewCollageRenderer;
        private EditPlan _previewPlan;
        private EditRenderer.CoverPulseState _previewPulseState;
        private bool _previewRenderersDirty = true;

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

            CollagePresetCombo.ItemsSource = CollagePresets.All;
            CollageAllowedStylesList.ItemsSource = Enum.GetValues(typeof(CollageStyle));
            CollageAllowedEnterList.ItemsSource = Enum.GetValues(typeof(CollageEnterStyle));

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
            CollageList.ItemsSource = _project.CollageItems;

            ApplyFormatToPreview();
            BindSettings();
            LoadPresets();
            ApplyAntigravitySettingsToPreview();
            ApplyBrandingToPreview();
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

                // Скачиваем байты для рендера.
                _project.CoverBytes = await _http.GetByteArrayAsync(uri);
                ApplyCoverColorToPreview();
                await ReloadPreviewCoverAsync();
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
                    PreviewPlaceholder.Visibility = Visibility.Collapsed;
                    InvalidatePreviewRenderers();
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

            // Тайминг изменился — огибающую нужно построить заново,
            // иначе амплитуда в превью перестаёт работать.
            EnsurePreviewEnvelopeAsync();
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

            // Тайминг изменился — огибающую нужно построить заново,
            // иначе амплитуда в превью перестаёт работать.
            EnsurePreviewEnvelopeAsync();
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

            InvalidatePreviewRenderers();
        }

        /// <summary>
        /// Настройки текста применяются в конструкторе LyricsFrameRenderer,
        /// поэтому пересоздаём рендереры превью.
        /// </summary>
        private void ApplySettingsToPreview()
        {
            InvalidatePreviewRenderers();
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
        /// Настройки Antigravity читаются рендерером на каждом кадре,
        /// поэтому достаточно перерисовать превью.
        /// </summary>
        private void ApplyAntigravitySettingsToPreview()
        {
            InvalidatePreviewRenderers();
            RefreshLayerList();
        }

        /// <summary>
        /// Настройки брендинга читаются рендерером на каждом кадре,
        /// поэтому достаточно перерисовать превью.
        /// </summary>
        private void ApplyBrandingToPreview()
        {
            InvalidatePreviewRenderers();
            RefreshLayerList();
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

            // Перерисовываем превью теми же рендерерами, что и итоговое видео.
            try { PreviewCanvasControl?.Invalidate(); } catch { /* ignore */ }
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
            {
                // Декодирование уже идёт — попросим пересчитать огибающую,
                // когда оно закончится (например, при перетаскивании слайдера).
                _previewEnvelopePending = true;
                return;
            }

            _previewEnvelopeLoading = true;
            _previewEnvelopePending = false;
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
                {
                    _previewSegment = segment;
                    _previewEnvelope = segment?.Envelope;

                    // Огибающая пришла — пересобираем таймлайн коллажа под неё.
                    InvalidatePreviewRenderers();
                }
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

                if (_previewEnvelopePending)
                {
                    _previewEnvelopePending = false;
                    EnsurePreviewEnvelopeAsync();
                }
            }
        }

        private void InvalidatePreviewEnvelope()
        {
            try { _previewEnvelopeCts?.Cancel(); } catch { /* ignore */ }
            _previewEnvelope = null;
            _previewSegment = null;
        }

        /// <summary>
        /// Настройки снега читаются рендерером на каждом кадре,
        /// поэтому достаточно перерисовать превью.
        /// </summary>
        private void ApplySnowSettingsToPreview()
        {
            InvalidatePreviewRenderers();
            RefreshLayerList();
        }

        private void SnowPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null)
                return;

            if (SnowPresetCombo.SelectedItem is string preset)
                _project.SnowSettings.ColorPreset = preset == "—" ? string.Empty : preset;

            ApplySnowSettingsToPreview();
        }

        private void SnowShapeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null)
                return;

            if (SnowShapeCombo.SelectedItem is string shape)
                _project.SnowSettings.Shapes = new[] { shape };

            ApplySnowSettingsToPreview();
        }

        private void SyncSnowCombosFromModel()
        {
            if (_project == null)
                return;

            try
            {
                var s = _project.SnowSettings;
                string preset = string.IsNullOrEmpty(s.ColorPreset) ? "—" : s.ColorPreset;
                SnowPresetCombo.SelectedItem = preset;

                string shape = s.Shapes is { Length: > 0 } ? s.Shapes[0] : "circle";
                SnowShapeCombo.SelectedItem = shape;
            }
            catch
            {
                // превью может быть ещё не готово
            }
        }

        /// <summary>
        /// Подбирает цвет текста в превью под цвет обложки, чтобы текст не сливался.
        /// </summary>
        private void ApplyCoverColorToPreview()
        {
            InvalidatePreviewRenderers();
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

            // Синхронизируемся с реальным положением аудиоплеера, чтобы превью
            // не отставало от звука при просадках таймера (нагрузка UI).
            double playerPos = -1;
            if (_previewPlayer != null)
            {
                try
                {
                    var session = _previewPlayer.PlaybackSession;
                    if (session != null &&
                        session.PlaybackState == Windows.Media.Playback.MediaPlaybackState.Playing)
                    {
                        playerPos = session.Position.TotalSeconds;
                    }
                }
                catch
                {
                    // ignore
                }
            }

            if (playerPos >= 0)
                _previewPosition = playerPos;
            else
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
                UpdatePreviewSeekSlider();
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

        private void Splitter_DragDelta(object sender, Microsoft.UI.Xaml.Controls.Primitives.DragDeltaEventArgs e)
        {
            if (SettingsColumn == null)
                return;

            double newWidth = SettingsColumn.Width.Value - e.HorizontalChange;
            newWidth = Math.Clamp(newWidth, 250, 800);
            SettingsColumn.Width = new GridLength(newWidth);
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

        // ---- Коллаж ----

        private async void AddPhotosButton_Click(object sender, RoutedEventArgs e)
        {
            if (_project == null)
                return;

            try
            {
                var picker = new FileOpenPicker
                {
                    ViewMode = PickerViewMode.Thumbnail,
                    SuggestedStartLocation = PickerLocationId.PicturesLibrary
                };

                picker.FileTypeFilter.Add(".jpg");
                picker.FileTypeFilter.Add(".jpeg");
                picker.FileTypeFilter.Add(".png");
                picker.FileTypeFilter.Add(".bmp");
                picker.FileTypeFilter.Add(".gif");
                picker.FileTypeFilter.Add(".webp");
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
                    _project.CollageItems.Add(new CollageItem
                    {
                        Path = file.Path,
                        IsVideo = IsVideoExtension(file.Path)
                    });
                }

                // Добавили файлы — сразу включаем коллаж, чтобы было видно результат.
                if (_project.CollageItems.Count > 0 && !_project.CollageSettings.Enabled)
                {
                    _project.CollageSettings.Enabled = true;
                    _collageBinder?.Refresh();
                }

                ApplyCollageSettingsToPreview();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EditCreator] Ошибка выбора файлов для коллажа: {ex.Message}");
            }
        }

        private static bool IsVideoExtension(string path)
        {
            var ext = System.IO.Path.GetExtension(path)?.ToLowerInvariant();
            return ext is ".mp4" or ".mov" or ".mkv" or ".webm" or ".avi" or ".m4v";
        }

        private void RemoveCollageItem_Click(object sender, RoutedEventArgs e)
        {
            if (_project == null)
                return;

            if (sender is Button button && button.Tag is CollageItem item)
            {
                _project.CollageItems.Remove(item);
                ApplyCollageSettingsToPreview();
            }
        }

        /// <summary>
        /// Настройки коллажа влияют на таймлайн и раскладку, поэтому
        /// пересобираем рендерер превью целиком.
        /// </summary>
        private void ApplyCollageSettingsToPreview()
        {
            InvalidatePreviewRenderers();
            RefreshLayerList();
        }

        private void CollagePresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null)
                return;

            if (CollagePresetCombo.SelectedItem is not CollagePreset preset)
                return;

            CollagePresets.Apply(preset, _project.CollageSettings);

            if (CollagePresetDescription != null)
                CollagePresetDescription.Text = preset.Description;

            _collageBinder?.Refresh();
            SyncCollageFiltersFromModel();
            ApplyCollageSettingsToPreview();
        }

        // ---- Фильтры коллажа: какие стили и анимации работают ----

        private bool _collageFilterUpdating;

        private void CollageAllowedStylesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null || _collageFilterUpdating)
                return;

            var list = new List<CollageStyle>();
            foreach (var item in CollageAllowedStylesList.SelectedItems)
            {
                if (item is CollageStyle style)
                    list.Add(style);
            }

            _project.CollageSettings.AllowedStyles = list;
            ApplyCollageSettingsToPreview();
        }

        private void CollageAllowedEnterList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null || _collageFilterUpdating)
                return;

            var list = new List<CollageEnterStyle>();
            foreach (var item in CollageAllowedEnterList.SelectedItems)
            {
                if (item is CollageEnterStyle style)
                    list.Add(style);
            }

            _project.CollageSettings.AllowedEnterStyles = list;
            ApplyCollageSettingsToPreview();
        }

        private void SyncCollageFiltersFromModel()
        {
            if (_project == null)
                return;

            _collageFilterUpdating = true;
            try
            {
                CollageAllowedStylesList.SelectedItems.Clear();
                foreach (var style in _project.CollageSettings.AllowedStyles)
                    CollageAllowedStylesList.SelectedItems.Add(style);

                CollageAllowedEnterList.SelectedItems.Clear();
                foreach (var style in _project.CollageSettings.AllowedEnterStyles)
                    CollageAllowedEnterList.SelectedItems.Add(style);
            }
            catch
            {
                // список ещё не готов
            }
            finally
            {
                _collageFilterUpdating = false;
            }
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
            coverBinder.BindSlider("CoverBlurSlider", "CoverBlurAmount", "CoverBlurLabel", "Сила размытия обложки: {0:0}");

            // Текст (BetterLyric)
            var lyricsBinder = new SettingsBinder(this, _project.LyricsSettings, ApplySettingsToPreview);
            _lyricsBinder = lyricsBinder;
            lyricsBinder.BindSlider("FontSizeSlider", "OriginalLyricsFontSize", "FontSizeLabel", "Размер шрифта: {0:0}");
            lyricsBinder.BindSlider("LyricsScaleSlider", "LyricsScale", "LyricsScaleLabel", "Масштаб текста: {0:0.00}");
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
            snowBinder.BindSlider("SnowScaleSlider", "SnowScale", "SnowScaleLabel", "Масштаб снежинок: {0:0.00}");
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
            antigravityBinder.BindSlider("AntigravityScaleSlider", "AntigravityScale", "AntigravityScaleLabel", "Масштаб частиц: {0:0.00}");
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
            antigravityBinder.BindSlider("AntigravityAudioSmoothnessSlider", "AudioSmoothness", "AntigravityAudioSmoothnessLabel", "Плавность реакции: {0:0.00}");
            antigravityBinder.BindSlider("AntigravityAudioAmountSlider", "AudioAmount", "AntigravityAudioAmountLabel", "Сила реакции: {0:0.00}");
            antigravityBinder.BindToggle("AntigravityLineToggle", "LineMode");
            antigravityBinder.BindToggle("AntigravityInteractiveToggle", "Interactive");
            antigravityBinder.BindToggle("AntigravityClickBurstToggle", "ClickBurst");

            // Брендинг
            var brandingBinder = new SettingsBinder(this, _project.BrandingSettings, ApplyBrandingToPreview);
            _brandingBinder = brandingBinder;
            brandingBinder.BindToggle("BrandingEnabledToggle", "Enabled");
            brandingBinder.BindSlider("BrandingOpacitySlider", "Opacity", "BrandingOpacityLabel", "Прозрачность подложки: {0:0}%", 100.0);
            brandingBinder.BindSlider("BrandingScaleSlider", "Scale", "BrandingScaleLabel", "Масштаб: {0:0.00}");
            brandingBinder.BindCombo<BrandingPosition>("BrandingPositionCombo", "Position");
            brandingBinder.BindText("BrandingNameBox", "AppName");

            // Коллаж
            var collageBinder = new SettingsBinder(this, _project.CollageSettings, ApplyCollageSettingsToPreview);
            _collageBinder = collageBinder;
            collageBinder.BindToggle("CollageEnabledToggle", "Enabled");
            collageBinder.BindCombo<CollageStyle>("CollageStyleCombo", "Style");
            collageBinder.BindCombo<CollageEnterStyle>("CollageEnterStyleCombo", "EnterStyle");
            collageBinder.BindCombo<CollageStyleMode>("CollageStyleModeCombo", "StyleMode");
            collageBinder.BindToggle("CollageBeatFlashToggle", "BeatFlash");
            collageBinder.BindSlider("CollageBeatFlashAmountSlider", "BeatFlashAmount", "CollageBeatFlashAmountLabel", "Сила вспышки: {0:0.00}");
            collageBinder.BindSlider("CollageTilt3DSlider", "Tilt3D", "CollageTilt3DLabel", "Объёмный наклон 3D: {0:0.00}");
            collageBinder.BindSlider("CollageTilt3DSpeedSlider", "Tilt3DSpeed", "CollageTilt3DSpeedLabel", "Скорость наклона: {0:0.00}");
            collageBinder.BindSlider("CollageGravitySlider", "Gravity", "CollageGravityLabel", "Гравитация: {0:0.00}");
            collageBinder.BindSlider("CollageBouncinessSlider", "Bounciness", "CollageBouncinessLabel", "Упругость отскока: {0:0.00}");
            collageBinder.BindSlider("CollageRotationSlider", "RotationAmount", "CollageRotationLabel", "Сила вращения: {0:0.00}");
            collageBinder.BindSlider("CollageScaleSlider", "CardScale", "CollageScaleLabel", "Размер карточки: {0:0.00}");
            collageBinder.BindSlider("CollageMinSecondsSlider", "MinCardSeconds", "CollageMinSecondsLabel", "Минимальная длительность: {0:0.0} с");
            collageBinder.BindSlider("CollageMaxSecondsSlider", "MaxCardSeconds", "CollageMaxSecondsLabel", "Максимальная длительность: {0:0.0} с");
            collageBinder.BindSlider("CollageEnterSecondsSlider", "EnterSeconds", "CollageEnterSecondsLabel", "Длительность появления: {0:0.00} с");
            collageBinder.BindSlider("CollagePulseSlider", "PulseAmount", "CollagePulseLabel", "Реакция на амплитуду: {0:0.00}");
            collageBinder.BindSlider("CollageCornerRadiusSlider", "CornerRadius", "CollageCornerRadiusLabel", "Скругление углов: {0:0}");
            collageBinder.BindSlider("CollageBorderWidthSlider", "BorderWidth", "CollageBorderWidthLabel", "Толщина рамки: {0:0}");
            collageBinder.BindSlider("CollageMaxConcurrentSlider", "MaxConcurrent", "CollageMaxConcurrentLabel", "Карточек на экране: {0:0}");
            collageBinder.BindToggle("CollageBeatSyncToggle", "BeatSync");
            collageBinder.BindToggle("CollageBorderToggle", "ShowBorder");

            SyncCollageFiltersFromModel();
            SyncSnowCombosFromModel();
            RefreshLayerList();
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
            _brandingBinder?.Refresh();
            _collageBinder?.Refresh();
            SyncSnowCombosFromModel();
            ApplyBrandingToPreview();
            RefreshLayerList();

            ApplySettingsToPreview();
            ApplySnowSettingsToPreview();
            ApplyAntigravitySettingsToPreview();
            ApplyCollageSettingsToPreview();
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
            CopyProperties(_project.BrandingSettings, preset.BrandingSettings);
            CopyProperties(_project.CollageSettings, preset.CollageSettings);
            preset.CoverPulseSmoothness = _project.CoverPulseSmoothness;
            preset.CoverPulseAmount = _project.CoverPulseAmount;
            preset.CoverBlurAmount = _project.CoverBlurAmount;
            preset.LayerOrder = new List<string>(_project.LayerOrder);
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
            CopyProperties(preset.BrandingSettings, _project.BrandingSettings);
            CopyProperties(preset.CollageSettings, _project.CollageSettings);
            _project.CoverPulseSmoothness = preset.CoverPulseSmoothness;
            _project.CoverPulseAmount = preset.CoverPulseAmount;
            _project.CoverBlurAmount = preset.CoverBlurAmount;
            _project.LayerOrder = new List<string>(preset.LayerOrder);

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
                CopyProperties(_project.BrandingSettings, existing.BrandingSettings);
                CopyProperties(_project.CollageSettings, existing.CollageSettings);
                existing.CoverPulseSmoothness = _project.CoverPulseSmoothness;
                existing.CoverPulseAmount = _project.CoverPulseAmount;
                existing.CoverBlurAmount = _project.CoverBlurAmount;
                existing.LayerOrder = new List<string>(_project.LayerOrder);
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

            // Освобождаем FFmpeg: отменяем фоновое декодирование для превью,
            // чтобы оно не шло параллельно с декодированием рендера.
            InvalidatePreviewEnvelope();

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

                string message = ex.Message;
                if (string.IsNullOrWhiteSpace(message))
                    message = ex.GetType().Name;
                if (ex.InnerException != null && !string.IsNullOrWhiteSpace(ex.InnerException.Message))
                    message += $" ({ex.InnerException.Message})";

                StatusText.Text = $"Ошибка: {message}";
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

        // ---- Превью через те же рендереры, что и итоговое видео ----

        private async Task ReloadPreviewCoverAsync()
        {
            if (_project == null || PreviewCanvasControl == null)
                return;

            try
            {
                _previewCoverBitmap?.Dispose();
                _previewCoverBitmap = null;

                if (_project.CoverBytes != null && _project.CoverBytes.Length > 0)
                {
                    using var ms = new MemoryStream(_project.CoverBytes);
                    using var ras = ms.AsRandomAccessStream();
                    _previewCoverBitmap = await CanvasBitmap.LoadAsync(PreviewCanvasControl, ras);
                }
                else if (!string.IsNullOrWhiteSpace(_project.CoverPath) && File.Exists(_project.CoverPath))
                {
                    _previewCoverBitmap = await CanvasBitmap.LoadAsync(PreviewCanvasControl, _project.CoverPath);
                }

                PreviewCanvasControl.Invalidate();
            }
            catch
            {
                // ignore
            }
        }

        private async void PreviewCanvasControl_CreateResources(Microsoft.Graphics.Canvas.UI.Xaml.CanvasControl sender, Microsoft.Graphics.Canvas.UI.CanvasCreateResourcesEventArgs args)
        {
            if (_project == null)
                return;

            try
            {
                _previewCoverBitmap?.Dispose();
                _previewCoverBitmap = null;

                if (_project.CoverBytes != null && _project.CoverBytes.Length > 0)
                {
                    using var ms = new MemoryStream(_project.CoverBytes);
                    using var ras = ms.AsRandomAccessStream();
                    _previewCoverBitmap = await CanvasBitmap.LoadAsync(sender, ras);
                }
                else if (!string.IsNullOrWhiteSpace(_project.CoverPath) && File.Exists(_project.CoverPath))
                {
                    _previewCoverBitmap = await CanvasBitmap.LoadAsync(sender, _project.CoverPath);
                }
            }
            catch
            {
                // обложка недоступна — рендерер нарисует градиент
            }

            try { sender?.Invalidate(); } catch { /* ignore */ }
        }

        private void PreviewCanvasControl_Draw(Microsoft.Graphics.Canvas.UI.Xaml.CanvasControl sender, Microsoft.Graphics.Canvas.UI.Xaml.CanvasDrawEventArgs args)
        {
            if (_project == null)
                return;

            try
            {
                EnsurePreviewRenderers(sender.Device);

                var format = _project.Format ?? StoryFormat.Story9x16;
                double t = _previewPosition - _project.StartSeconds;

                EditRenderer.DrawFrame(
                    args.DrawingSession,
                    sender.Device,
                    _project,
                    _previewPlan,
                    format,
                    _previewCoverBitmap,
                    _previewLyricsRenderer,
                    _previewSnowRenderer,
                    _previewAntigravityRenderer,
                    _previewBrandingRenderer,
                    _previewCollageRenderer,
                    null,
                    _previewSegment,
                    _previewEnvelope,
                    _previewPulseState,
                    t);
            }
            catch
            {
                // ignore
            }
        }

        private void EnsurePreviewRenderers(CanvasDevice device)
        {
            if (_project == null)
                return;

            if (!_previewRenderersDirty && _previewPlan != null)
                return;

            _previewRenderersDirty = false;

            var format = _project.Format ?? StoryFormat.Story9x16;

            _previewLyricsRenderer = _project.Lyrics?.LyricsLines != null && _project.Lyrics.LyricsLines.Count > 0
                ? new LyricsFrameRenderer(_project.Lyrics, format.Width, format.Height, _project.LyricsSettings)
                : null;

            _previewSnowRenderer = new SnowFrameRenderer(_project.SnowSettings);
            _previewAntigravityRenderer = new AntigravityFrameRenderer(_project.AntigravitySettings);
            _previewBrandingRenderer = new BrandingFrameRenderer(_project.BrandingSettings);
            _ = _previewBrandingRenderer.LoadAsync(device);
            _previewPulseState = new EditRenderer.CoverPulseState();

            // Коллаж: таймлайн строится по огибающей музыки, картинки грузим заранее.
            try { _previewCollageRenderer?.Dispose(); } catch { /* ignore */ }

            var collageTimeline = CollagePlanner.Plan(
                _project.CollageItems,
                Math.Max(0.01, _project.DurationSeconds),
                _previewEnvelope,
                _project.CollageSettings);

            _previewCollageRenderer = new CollageFrameRenderer(
                _project.CollageSettings,
                collageTimeline,
                _project.CollageItems);

            _ = _previewCollageRenderer.LoadAsync(device);

            _previewPlan = new EditPlan { DurationSeconds = Math.Max(0.01, _project.DurationSeconds) };
            _previewPlan.Scenes.Add(new EditScene
            {
                Type = _previewLyricsRenderer != null ? EditSceneType.Lyrics : EditSceneType.Cover,
                StartSeconds = 0,
                DurationSeconds = Math.Max(0.01, _project.DurationSeconds),
            });
        }

        private void InvalidatePreviewRenderers()
        {
            _previewRenderersDirty = true;
            try { PreviewCanvasControl?.Invalidate(); } catch { /* ignore */ }
        }

        // ---- Порядок слоёв ----

        private sealed class LayerItem
        {
            public string Key { get; set; }
            public string Title { get; set; }
            public override string ToString() => Title;
        }

        private static readonly (string Key, string Title)[] AllLayers =
        {
            ("Cover", "Обложка"),
            ("Antigravity", "Antigravity"),
            ("Lyrics", "Текст"),
            ("Snow", "Снежинки"),
            ("Branding", "Брендинг"),
            ("Collage", "Коллаж"),
        };

        private bool IsLayerEnabled(string key)
        {
            if (_project == null)
                return false;

            return key switch
            {
                "Cover" => true,
                "Antigravity" => _project.AntigravitySettings.Enabled,
                "Lyrics" => true,
                "Snow" => _project.SnowSettings.Enabled,
                "Branding" => _project.BrandingSettings.Enabled,
                "Collage" => _project.CollageSettings.Enabled && _project.CollageItems.Count > 0,
                _ => false,
            };
        }

        private void RefreshLayerList()
        {
            if (_project == null)
                return;

            try
            {
                _layerListUpdating = true;

                var order = _project.LayerOrder ?? new List<string>();
                var items = new List<LayerItem>();

                foreach (var key in order)
                {
                    if (!IsLayerEnabled(key))
                        continue;

                    var title = AllLayers.FirstOrDefault(l => l.Key == key).Title ?? key;
                    items.Add(new LayerItem { Key = key, Title = title });
                }

                _layerItems.Clear();
                _layerItems.AddRange(items);
                LayerOrderList.ItemsSource = _layerItems;
            }
            catch
            {
                // ignore
            }
            finally
            {
                _layerListUpdating = false;
            }
        }

        private void LayerOrderList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
        {
            if (_project == null || _layerListUpdating)
                return;

            try
            {
                // Сохраняем новый порядок видимых слоёв, а выключенные оставляем на месте.
                var newOrder = _layerItems.Select(i => i.Key).ToList();
                var result = new List<string>();

                foreach (var key in _project.LayerOrder)
                {
                    if (IsLayerEnabled(key))
                        continue;
                    result.Add(key);
                }

                // Видимые слои в новом порядке добавляем в конец (они рисуются поверх).
                result.AddRange(newOrder);
                _project.LayerOrder = result;

                InvalidatePreviewRenderers();
            }
            catch
            {
                // ignore
            }
        }

    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
                _project.Format = format;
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
        }

        private void PlayedOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.PlayedOriginalLyricsOpacity = (int)PlayedOpacitySlider.Value;
            PlayedOpacityLabel.Text = $"Проигранная часть: {(int)PlayedOpacitySlider.Value}%";
        }

        private void UnplayedOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.UnplayedOriginalLyricsOpacity = (int)UnplayedOpacitySlider.Value;
            UnplayedOpacityLabel.Text = $"Непроигранная часть: {(int)UnplayedOpacitySlider.Value}%";
        }

        private void StrokeWidthSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsFontStrokeWidth = (int)StrokeWidthSlider.Value;
            StrokeWidthLabel.Text = $"Обводка: {(int)StrokeWidthSlider.Value}";
        }

        private void PlayingLineTopOffsetSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.PlayingLineTopOffset = (int)PlayingLineTopOffsetSlider.Value;
            PlayingLineTopOffsetLabel.Text = $"Смещение текущей строки: {(int)PlayingLineTopOffsetSlider.Value}%";
        }

        private void LineSpacingSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsLineOverallSpacingFactor = LineSpacingSlider.Value;
            LineSpacingLabel.Text = $"Межстрочный интервал: {LineSpacingSlider.Value:0.0}";
        }

        private void GlowToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsGlowEffectEnabled = GlowToggle.IsOn;
        }

        private void BlurToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsBlurEffectEnabled = BlurToggle.IsOn;
        }

        private void ScaleToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsScaleEffectEnabled = ScaleToggle.IsOn;
        }

        private void FloatToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsFloatAnimationEnabled = FloatToggle.IsOn;
        }

        private void FadeOutToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsFadeOutEffectEnabled = FadeOutToggle.IsOn;
        }

        private void OutOfSightToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsOutOfSightEffectEnabled = OutOfSightToggle.IsOn;
        }

        private void ShadowToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsShadowEffectEnabled = ShadowToggle.IsOn;
        }

        private void MirrorToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsMirrorEnabled = MirrorToggle.IsOn;
        }

        private void TrailToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsTrailEffectEnabled = TrailToggle.IsOn;
        }

        private void KaraokeWaveToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsKaraokeWaveEnabled = KaraokeWaveToggle.IsOn;
        }

        private void Toggle3D_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Is3DLyricsEnabled = Toggle3D.IsOn;
        }

        private void FanToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsFanLyricsEnabled = FanToggle.IsOn;
        }

        private void BreathingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsBrethingEffectEnabled = BreathingToggle.IsOn;
        }

        private void WordByWordCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (WordByWordCombo.SelectedItem is LyricsWordByWordEffectMode mode)
                _project.LyricsSettings.WordByWordEffectMode = mode;
        }

        private void AlignmentCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (AlignmentCombo.SelectedItem is LyricsTextAlignmentType alignment)
                _project.LyricsSettings.LyricsAlignmentType = alignment;
        }

        private void DistortionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (DistortionCombo.SelectedItem is LyricsDistortionMode mode)
                _project.LyricsSettings.LyricsDistortionMode = mode;
        }

        // ---- Дополнительные настройки текста ----

        private void DynamicFontSizeToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsDynamicLyricsFontSize = DynamicFontSizeToggle.IsOn;
        }

        private void TranslatedFontSizeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.TranslatedLyricsFontSize = (int)TranslatedFontSizeSlider.Value;
            TranslatedFontSizeLabel.Text = $"Размер перевода: {(int)TranslatedFontSizeSlider.Value}";
        }

        private void PhoneticFontSizeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.PhoneticLyricsFontSize = (int)PhoneticFontSizeSlider.Value;
            PhoneticFontSizeLabel.Text = $"Размер фонетики: {(int)PhoneticFontSizeSlider.Value}";
        }

        private void WesternFontBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsWesternFontFamily = WesternFontBox.Text;
        }

        private void CjkFontBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsCJKFontFamily = CjkFontBox.Text;
        }

        private void FontWeightCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (FontWeightCombo.SelectedItem is LyricFontWeight weight)
                _project.LyricsSettings.LyricsFontWeight = weight;
        }

        private void OrientationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (OrientationCombo.SelectedItem is LyricsContentOrientation orientation)
                _project.LyricsSettings.LyricsLineContentOrientation = orientation;
        }

        private void AutoWrapToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.AutoWrap = AutoWrapToggle.IsOn;
        }

        private void RightToLeftToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsRightToLeftLyric = RightToLeftToggle.IsOn;
        }

        private void InnerSpacingSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsLineInnerSpacingFactor = InnerSpacingSlider.Value;
            InnerSpacingLabel.Text = $"Внутренний интервал: {InnerSpacingSlider.Value:0.00}";
        }

        private void TranslatedOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.TranslatedLyricsOpacity = (int)TranslatedOpacitySlider.Value;
            TranslatedOpacityLabel.Text = $"Прозрачность перевода: {(int)TranslatedOpacitySlider.Value}%";
        }

        private void PhoneticOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.PhoneticLyricsOpacity = (int)PhoneticOpacitySlider.Value;
            PhoneticOpacityLabel.Text = $"Прозрачность фонетики: {(int)PhoneticOpacitySlider.Value}%";
        }

        private void TextColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsTextColor = args.NewColor;
            _project.LyricsSettings.NonCurrentLineFillColor = args.NewColor;
            _project.LyricsSettings.PlayedCurrentLineFillColor = args.NewColor;
            _project.LyricsSettings.UnplayedCurrentLineFillColor = args.NewColor;
        }

        private void GlowColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsGlowColor = args.NewColor;
        }

        private void StrokeColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsStrokeColor = args.NewColor;
            _project.LyricsSettings.PlayedTextStrokeColor = args.NewColor;
            _project.LyricsSettings.UnplayedTextStrokeColor = args.NewColor;
        }

        private void ShadowColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsShadowColor = args.NewColor;
        }

        private void GlowScopeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (GlowScopeCombo.SelectedItem is LyricEffectScope scope)
                _project.LyricsSettings.LyricsGlowEffectScope = scope;
        }

        private void GlowAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsGlowEffectAmount = (int)GlowAmountSlider.Value;
            GlowAmountLabel.Text = $"Сила свечения: {(int)GlowAmountSlider.Value}";
        }

        private void GlowAutoAdjustToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsGlowEffectAmountAutoAdjust = GlowAutoAdjustToggle.IsOn;
        }

        private void ScaleAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScaleEffectAmount = (int)ScaleAmountSlider.Value;
            ScaleAmountLabel.Text = $"Сила масштаба: {(int)ScaleAmountSlider.Value}";
        }

        private void ScaleAutoAdjustToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsScaleEffectAmountAutoAdjust = ScaleAutoAdjustToggle.IsOn;
        }

        private void FloatAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsFloatAnimationAmount = (int)FloatAmountSlider.Value;
            FloatAmountLabel.Text = $"Сила плавания: {(int)FloatAmountSlider.Value}";
        }

        private void FloatAutoAdjustToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsLyricsFloatAnimationAmountAutoAdjust = FloatAutoAdjustToggle.IsOn;
        }

        private void FloatDurationSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsFloatAnimationDuration = (int)FloatDurationSlider.Value;
            FloatDurationLabel.Text = $"Длительность плавания: {(int)FloatDurationSlider.Value} мс";
        }

        private void ShadowBlurSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsShadowBlur = ShadowBlurSlider.Value;
            ShadowBlurLabel.Text = $"Размытие тени: {ShadowBlurSlider.Value:0}";
        }

        private void ShadowOffsetXSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsShadowOffsetX = ShadowOffsetXSlider.Value;
            ShadowOffsetXLabel.Text = $"Смещение тени X: {ShadowOffsetXSlider.Value:0}";
        }

        private void ShadowOffsetYSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsShadowOffsetY = ShadowOffsetYSlider.Value;
            ShadowOffsetYLabel.Text = $"Смещение тени Y: {ShadowOffsetYSlider.Value:0}";
        }

        private void TrailLengthSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsTrailLength = (int)TrailLengthSlider.Value;
            TrailLengthLabel.Text = $"Длина шлейфа: {(int)TrailLengthSlider.Value}";
        }

        private void TrailOffsetSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsTrailOffset = TrailOffsetSlider.Value;
            TrailOffsetLabel.Text = $"Смещение шлейфа: {TrailOffsetSlider.Value:0}";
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
        }

        private void KaraokeWaveBoostSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsKaraokeWaveBoost = KaraokeWaveBoostSlider.Value;
            KaraokeWaveBoostLabel.Text = $"Усиление караоке-волны: {KaraokeWaveBoostSlider.Value:0.00}";
        }

        private void MotionBlurToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsMotionBlurEnabled = MotionBlurToggle.IsOn;
        }

        private void MotionBlurAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.MotionBlurAmount = MotionBlurAmountSlider.Value;
            MotionBlurAmountLabel.Text = $"Сила motion blur: {MotionBlurAmountSlider.Value:0}";
        }

        private void FanAngleSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.FanLyricsAngle = (int)FanAngleSlider.Value;
            FanAngleLabel.Text = $"Угол веера: {(int)FanAngleSlider.Value}";
        }

        private void Angle3DXSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DXAngle = (int)Angle3DXSlider.Value;
            Angle3DXLabel.Text = $"3D X: {(int)Angle3DXSlider.Value}";
        }

        private void Angle3DYSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DYAngle = (int)Angle3DYSlider.Value;
            Angle3DYLabel.Text = $"3D Y: {(int)Angle3DYSlider.Value}";
        }

        private void Angle3DZSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DZAngle = (int)Angle3DZSlider.Value;
            Angle3DZLabel.Text = $"3D Z: {(int)Angle3DZSlider.Value}";
        }

        private void Depth3DSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DDepth = (int)Depth3DSlider.Value;
            Depth3DLabel.Text = $"Глубина 3D: {(int)Depth3DSlider.Value}";
        }

        private void AutoFit3DToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DAutoFitLayout = AutoFit3DToggle.IsOn;
        }

        private void SupersamplingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Is3DSupersamplingEnabled = SupersamplingToggle.IsOn;
        }

        private void SupersamplingScaleSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.Lyrics3DSupersamplingScale = (int)SupersamplingScaleSlider.Value;
            SupersamplingScaleLabel.Text = $"Кратность supersampling: {(int)SupersamplingScaleSlider.Value}";
        }

        private void WaveAmplitudeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsWaveAmplitude = WaveAmplitudeSlider.Value;
            WaveAmplitudeLabel.Text = $"Амплитуда волны: {WaveAmplitudeSlider.Value:0}";
        }

        private void WaveLengthSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsWaveLength = WaveLengthSlider.Value;
            WaveLengthLabel.Text = $"Длина волны: {WaveLengthSlider.Value:0}";
        }

        private void WaveSpeedSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsWaveSpeed = WaveSpeedSlider.Value;
            WaveSpeedLabel.Text = $"Скорость волны: {WaveSpeedSlider.Value:0}";
        }

        private void CurveAmountSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsCurveAmount = CurveAmountSlider.Value;
            CurveAmountLabel.Text = $"Изгиб дуги: {CurveAmountSlider.Value:0}";
        }

        private void CurveRadiusSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsCurveRadius = CurveRadiusSlider.Value;
            CurveRadiusLabel.Text = $"Радиус дуги: {CurveRadiusSlider.Value:0}";
        }

        private void ScrollEasingTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (ScrollEasingTypeCombo.SelectedItem is AnimationEasingType type)
                _project.LyricsSettings.LyricsScrollEasingType = type;
        }

        private void ScrollEasingModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null) return;
            if (ScrollEasingModeCombo.SelectedItem is AnimationEaseMode mode)
                _project.LyricsSettings.LyricsScrollEasingMode = mode;
        }

        private void ScrollDurationSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScrollDuration = (int)ScrollDurationSlider.Value;
            ScrollDurationLabel.Text = $"Длительность скролла: {(int)ScrollDurationSlider.Value} мс";
        }

        private void ScrollTopDurationSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScrollTopDuration = (int)ScrollTopDurationSlider.Value;
            ScrollTopDurationLabel.Text = $"Скролл вверх: {(int)ScrollTopDurationSlider.Value} мс";
        }

        private void ScrollBottomDurationSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScrollBottomDuration = (int)ScrollBottomDurationSlider.Value;
            ScrollBottomDurationLabel.Text = $"Скролл вниз: {(int)ScrollBottomDurationSlider.Value} мс";
        }

        private void ScrollTopDelaySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScrollTopDelay = (int)ScrollTopDelaySlider.Value;
            ScrollTopDelayLabel.Text = $"Задержка вверх: {(int)ScrollTopDelaySlider.Value} мс";
        }

        private void ScrollBottomDelaySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsScrollBottomDelay = (int)ScrollBottomDelaySlider.Value;
            ScrollBottomDelayLabel.Text = $"Задержка вниз: {(int)ScrollBottomDelaySlider.Value} мс";
        }

        private void BreathingIntensitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.LyricsBreathingIntensity = (int)BreathingIntensitySlider.Value;
            BreathingIntensityLabel.Text = $"Интенсивность дыхания: {(int)BreathingIntensitySlider.Value}";
        }

        private void TranslationToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsTranslationEnabled = TranslationToggle.IsOn;
        }

        private void PhoneticToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_project == null) return;
            _project.LyricsSettings.IsPhoneticEnabled = PhoneticToggle.IsOn;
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

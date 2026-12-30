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

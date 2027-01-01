using DevWinUI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VK_UI3.DB;
using VK_UI3.EditCreator.Models;
using VK_UI3.EditCreator.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;

namespace VK_UI3.EditCreator.Views
{
    /// <summary>
    /// Окно-буфер списка файлов коллажа: всё, что сюда попадает, сразу идёт
    /// в коллаж и на обработку; всё, что удаляется — сразу уходит из коллажа.
    /// </summary>
    public sealed partial class CollageMediaWindow : Window
    {
        private static readonly string[] ImageExtensions =
        {
            ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp",
            ".heic", ".heif", ".tif", ".tiff", ".jfif"
        };

        private static readonly string[] VideoExtensions =
        {
            ".mp4", ".mov", ".mkv", ".webm", ".avi", ".m4v"
        };

        private readonly EditProject _project;

        /// <summary>Все файлы коллажа.</summary>
        private readonly ObservableCollection<MediaLibraryItem> _items = new();

        /// <summary>Отфильтрованный и отсортированный список для отображения.</summary>
        private readonly ObservableCollection<MediaLibraryItem> _view = new();

        private readonly DispatcherTimer _statusTimer;

        /// <summary>Ограничивает число одновременно загружаемых превью.</summary>
        private static readonly SemaphoreSlim ThumbnailGate = new(4, 4);

        /// <summary>
        /// Кэш готовых превью (путь → картинка). Благодаря ему при прокрутке
        /// и пересоздании контейнеров кадры не извлекаются заново.
        /// </summary>
        private static readonly Dictionary<string, ImageSource> ThumbnailCache = new();

        /// <summary>Список файлов коллажа изменился.</summary>
        public event EventHandler CollageChanged;

        public CollageMediaWindow(EditProject project)
        {
            _project = project ?? throw new ArgumentNullException(nameof(project));

            InitializeComponent();

            Title = "Медиатека коллажа";

            // Тот же фон окна, что и в главном окне приложения.
            ApplyBackdrop();

            // Кастомный заголовок окна, как в главном окне.
            try
            {
                ExtendsContentIntoTitleBar = true;
                SetTitleBar(AppTitleBar);

                var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hWnd);
                var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);

                var titleBar = appWindow.TitleBar;
                titleBar.ButtonForegroundColor = Application.Current.RequestedTheme == ApplicationTheme.Dark
                    ? Microsoft.UI.Colors.White
                    : Microsoft.UI.Colors.Black;
            }
            catch
            {
                // заголовок не критичен
            }

            try
            {
                var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hWnd);
                var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
                appWindow.Resize(new Windows.Graphics.SizeInt32(1120, 780));
            }
            catch
            {
                // размер окна не критичен
            }

            SortCombo.ItemsSource = new[]
            {
                "По имени",
                "По дате (новые)",
                "По дате (старые)",
                "По размеру",
                "По типу"
            };
            SortCombo.SelectedIndex = 1;

            TypeFilterCombo.ItemsSource = new[] { "Все", "Фото", "Видео" };
            TypeFilterCombo.SelectedIndex = 0;

            MediaGrid.ItemsSource = _view;

            _statusTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(800)
            };
            _statusTimer.Tick += (s, e) => UpdateStatuses();
            _statusTimer.Start();

            Closed += (s, e) => _statusTimer.Stop();

            LoadExistingCollageItems();
        }

        /// <summary>
        /// Применяет тот же системный фон (Mica / Acrylic), что и в главном окне.
        /// </summary>
        private void ApplyBackdrop()
        {
            try
            {
                var set = SettingsTable.GetSetting("backDrop");
                string backdropKey = set?.settingValue ?? "acrylic_default";

                // Миграция со старого формата.
                if (backdropKey == "1")
                    backdropKey = "mica_basealt";

                switch (backdropKey)
                {
                    case "null":
                        if (SystemBackdrop != null)
                            SystemBackdrop = null;
                        break;

                    case "mica_base":
                        if (!(SystemBackdrop is MicaBackdrop) ||
                            (SystemBackdrop is MicaBackdrop mica && mica.Kind != MicaKind.Base))
                            SystemBackdrop = new MicaBackdrop() { Kind = MicaKind.Base };
                        break;

                    case "mica_basealt":
                        if (!(SystemBackdrop is MicaBackdrop) ||
                            (SystemBackdrop is MicaBackdrop micaAlt && micaAlt.Kind != MicaKind.BaseAlt))
                            SystemBackdrop = new MicaBackdrop() { Kind = MicaKind.BaseAlt };
                        break;

                    case "acrylic_default":
                        if (!(SystemBackdrop is DesktopAcrylicBackdrop))
                            SystemBackdrop = new DesktopAcrylicBackdrop();
                        break;

                    case "transparent":
                        if (!(SystemBackdrop is TransparentBackdrop))
                            SystemBackdrop = new TransparentBackdrop();
                        break;

                    default:
                        if (!(SystemBackdrop is DesktopAcrylicBackdrop))
                            SystemBackdrop = new DesktopAcrylicBackdrop();
                        break;
                }
            }
            catch
            {
                // фон не критичен
            }
        }

        // ---- Загрузка существующих элементов коллажа ----

        private void LoadExistingCollageItems()
        {
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in _project.CollageItems)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Path))
                    continue;

                // Один и тот же файл не должен попасть в медиатеку дважды.
                if (!known.Add(item.Path))
                    continue;

                var libraryItem = CreateLibraryItem(item.Path, item.IsVideo);
                libraryItem.InCollage = true;
                _items.Add(libraryItem);
            }

            ApplySort();
            UpdateCounts();
        }

        private static MediaLibraryItem CreateLibraryItem(string path, bool? isVideo = null)
        {
            var info = new FileInfo(path);

            return new MediaLibraryItem
            {
                Path = path,
                Name = info.Name,
                Extension = info.Extension,
                IsVideo = isVideo ?? IsVideoExtension(path),
                Created = info.Exists ? info.CreationTime : DateTime.MinValue,
                SizeBytes = info.Exists ? info.Length : 0
            };
        }

        private static bool IsVideoExtension(string path)
        {
            var ext = Path.GetExtension(path)?.ToLowerInvariant();
            return ext != null && VideoExtensions.Contains(ext);
        }

        private static bool IsSupportedExtension(string path)
        {
            var ext = Path.GetExtension(path)?.ToLowerInvariant();
            if (string.IsNullOrEmpty(ext))
                return false;

            return ImageExtensions.Contains(ext) || VideoExtensions.Contains(ext);
        }

        // ---- Превью ----

        /// <summary>
        /// Превью грузится лениво — только когда элемент реально попадает
        /// в видимую область списка (виртуализация ListView).
        /// </summary>
        private void MediaGrid_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue)
                return;

            if (args.Item is not MediaLibraryItem item)
                return;

            if (item.Thumbnail != null || item.ThumbnailRequested)
                return;

            item.ThumbnailRequested = true;
            _ = LoadThumbnailAsync(item);
        }

        private async Task LoadThumbnailAsync(MediaLibraryItem item)
        {
            // Уже загружали — берём из кэша мгновенно.
            lock (ThumbnailCache)
            {
                if (ThumbnailCache.TryGetValue(item.Path, out var cached) && cached != null)
                {
                    item.Thumbnail = cached;
                    return;
                }
            }

            await ThumbnailGate.WaitAsync();
            try
            {
                // Пока ждали очередь, превью могло уже загрузиться.
                if (item.Thumbnail != null)
                    return;
                if (item.IsVideo)
                {
                    // Сначала пробуем системный поставщик миниатюр — он умеет
                    // доставать кадр из видео без декодирования.
                    if (await TryLoadShellThumbnailAsync(item, ThumbnailMode.VideosView))
                        return;

                    // Фолбэк — извлекаем постер через FFmpeg (в фоне, с низким приоритетом).
                    var poster = await Task.Run(() =>
                    {
                        try { System.Threading.Thread.CurrentThread.Priority = System.Threading.ThreadPriority.BelowNormal; } catch { /* ignore */ }
                        return CollageFrameRenderer.ExtractPoster(item.Path);
                    });
                    if (poster == null)
                        return;

                    var stream = new MemoryStream(poster.Value.Bytes);
                    var bitmap = new BitmapImage();
                    bitmap.SetSource(stream.AsRandomAccessStream());
                    SetThumbnail(item, bitmap);
                }
                else
                {
                    try
                    {
                        var bitmap = new BitmapImage
                        {
                            DecodePixelWidth = 220,
                            UriSource = new Uri(item.Path)
                        };
                        SetThumbnail(item, bitmap);
                    }
                    catch
                    {
                        // Некоторые форматы (например, HEIC) WIC не читает —
                        // пробуем системный поставщик миниатюр.
                        await TryLoadShellThumbnailAsync(item, ThumbnailMode.PicturesView);
                    }
                }
            }
            catch
            {
                // превью недоступно — останется пустая карточка
            }
            finally
            {
                ThumbnailGate.Release();
            }
        }

        /// <summary>Устанавливает превью и кладёт его в кэш.</summary>
        private static void SetThumbnail(MediaLibraryItem item, ImageSource thumbnail)
        {
            if (item == null || thumbnail == null)
                return;

            item.Thumbnail = thumbnail;

            lock (ThumbnailCache)
            {
                ThumbnailCache[item.Path] = thumbnail;
            }
        }

        private static async Task<bool> TryLoadShellThumbnailAsync(MediaLibraryItem item, ThumbnailMode mode)
        {
            try
            {
                var file = await StorageFile.GetFileFromPathAsync(item.Path);
                using var thumb = await file.GetThumbnailAsync(
                    mode,
                    220,
                    ThumbnailOptions.UseCurrentScale);

                if (thumb == null || thumb.Size == 0)
                    return false;

                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(thumb);
                SetThumbnail(item, bitmap);
                return true;
            }
            catch
            {
                return false;
            }
        }

        // ---- Добавление файлов (сразу в коллаж) ----

        private async void AddFilesButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new FileOpenPicker
                {
                    ViewMode = PickerViewMode.Thumbnail,
                    SuggestedStartLocation = PickerLocationId.PicturesLibrary
                };

                foreach (var ext in ImageExtensions)
                    picker.FileTypeFilter.Add(ext);
                foreach (var ext in VideoExtensions)
                    picker.FileTypeFilter.Add(ext);

                var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hWnd);

                var files = await picker.PickMultipleFilesAsync();
                if (files == null)
                    return;

                AddPaths(files.Select(f => f.Path));
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Ошибка выбора файлов: {ex.Message}";
            }
        }

        private async void AddFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new FolderPicker
                {
                    SuggestedStartLocation = PickerLocationId.PicturesLibrary
                };
                picker.FileTypeFilter.Add("*");

                var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hWnd);

                var folder = await picker.PickSingleFolderAsync();
                if (folder == null)
                    return;

                var files = await Task.Run(() =>
                {
                    try
                    {
                        return Directory
                            .EnumerateFiles(folder.Path, "*.*", SearchOption.TopDirectoryOnly)
                            .Where(IsSupportedExtension)
                            .ToList();
                    }
                    catch
                    {
                        return new List<string>();
                    }
                });

                AddPaths(files);
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Ошибка выбора папки: {ex.Message}";
            }
        }

        /// <summary>
        /// Добавляет файлы в список и сразу — в коллаж (и на обработку).
        /// </summary>
        private void AddPaths(IEnumerable<string> paths)
        {
            int added = 0;
            int skipped = 0;

            var newItems = new List<MediaLibraryItem>();

            // Множество уже известных путей — чтобы не сканировать список
            // целиком на каждый файл (на больших папках это O(n²)).
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var existing in _items)
            {
                if (!string.IsNullOrWhiteSpace(existing.Path))
                    known.Add(existing.Path);
            }

            foreach (var path in paths)
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    continue;

                if (!IsSupportedExtension(path))
                    continue;

                // Дубликат: такой файл уже есть в медиатеке (или в этой же пачке).
                if (!known.Add(path))
                {
                    skipped++;
                    continue;
                }

                var item = CreateLibraryItem(path);
                item.InCollage = true;

                newItems.Add(item);

                _project.CollageItems.Add(new CollageItem
                {
                    Path = item.Path,
                    IsVideo = item.IsVideo
                });

                added++;
            }

            if (newItems.Count > 0)
            {
                foreach (var item in newItems)
                    _items.Add(item);
            }

            if (added > 0)
            {
                // Кэш не сбрасываем: уже обработанные файлы остаются готовыми,
                // обрабатываются только новые.
                CollageChanged?.Invoke(this, EventArgs.Empty);
                StatusText.Text = skipped > 0
                    ? $"Добавлено в коллаж: {added}, пропущено дубликатов: {skipped}"
                    : $"Добавлено в коллаж: {added}";
            }
            else if (skipped > 0)
            {
                StatusText.Text = $"Все файлы уже в коллаже (пропущено дубликатов: {skipped})";
            }

            ApplySort();
            UpdateCounts();
        }

        // ---- Drag & Drop ----

        private void RootGrid_DragOver(object sender, DragEventArgs e)
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = "Добавить в коллаж";
                e.DragUIOverride.IsCaptionVisible = true;
            }
        }

        private async void RootGrid_Drop(object sender, DragEventArgs e)
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems))
                return;

            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var paths = new List<string>();

                foreach (var item in items)
                {
                    if (item is StorageFile file)
                    {
                        paths.Add(file.Path);
                    }
                    else if (item is StorageFolder folder)
                    {
                        try
                        {
                            paths.AddRange(Directory
                                .EnumerateFiles(folder.Path, "*.*", SearchOption.TopDirectoryOnly)
                                .Where(IsSupportedExtension));
                        }
                        catch
                        {
                            // папка недоступна
                        }
                    }
                }

                AddPaths(paths);
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Ошибка перетаскивания: {ex.Message}";
            }
        }

        // ---- Сортировка ----

        private void SortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplySort();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplySort();
        }

        private void TypeFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplySort();
        }

        /// <summary>
        /// Пересобирает отображаемый список: фильтр по типу и поиску + сортировка.
        /// </summary>
        private void ApplySort()
        {
            string query = SearchBox?.Text?.Trim() ?? string.Empty;
            int typeFilter = TypeFilterCombo?.SelectedIndex ?? 0;

            IEnumerable<MediaLibraryItem> filtered = _items;

            if (typeFilter == 1)
                filtered = filtered.Where(i => !i.IsVideo);
            else if (typeFilter == 2)
                filtered = filtered.Where(i => i.IsVideo);

            if (!string.IsNullOrEmpty(query))
            {
                filtered = filtered.Where(i =>
                    i.Name != null &&
                    i.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            IEnumerable<MediaLibraryItem> sorted = SortCombo.SelectedIndex switch
            {
                0 => filtered.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
                1 => filtered.OrderByDescending(i => i.Created),
                2 => filtered.OrderBy(i => i.Created),
                3 => filtered.OrderByDescending(i => i.SizeBytes),
                4 => filtered.OrderBy(i => i.TypeText).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
                _ => filtered
            };

            var list = sorted.ToList();

            // Если порядок не изменился — ничего не делаем.
            bool same = list.Count == _view.Count;
            if (same)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (!ReferenceEquals(_view[i], list[i]))
                    {
                        same = false;
                        break;
                    }
                }
            }

            if (!same)
            {
                // Перестраиваем список одним сбросом, а не сотнями Move —
                // иначе UI подвисает на больших папках.
                MediaGrid.ItemsSource = null;
                _view.Clear();

                foreach (var item in list)
                    _view.Add(item);

                MediaGrid.ItemsSource = _view;
            }

            UpdateEmptyState();
        }

        private void UpdateEmptyState()
        {
            try
            {
                if (EmptyStatePanel != null)
                    EmptyStatePanel.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch
            {
                // ignore
            }
        }

        // ---- Выбор ----

        private void MediaGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateCounts();
        }

        private void UpdateCounts()
        {
            int selected = MediaGrid.SelectedItems?.Count ?? 0;

            CountText.Text = $"Файлов: {_items.Count} · выбрано: {selected}";

            if (RemoveButton != null)
                RemoveButton.IsEnabled = selected > 0;
        }

        // ---- Удаление (сразу из коллажа) ----

        private void RemoveButton_Click(object sender, RoutedEventArgs e)
        {
            RemoveSelectedFromCollage();
        }

        private void RemoveSelectedFromCollage()
        {
            var selected = GetSelectedItems();
            if (selected.Count == 0)
                return;

            int removed = 0;

            foreach (var item in selected)
            {
                // Убираем все вхождения этого пути (на случай, если дубликат
                // всё же успел попасть в коллаж раньше).
                for (int i = _project.CollageItems.Count - 1; i >= 0; i--)
                {
                    var candidate = _project.CollageItems[i];
                    if (candidate != null &&
                        string.Equals(candidate.Path, item.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        _project.CollageItems.RemoveAt(i);
                    }
                }

                _items.Remove(item);
                removed++;
            }

            if (removed > 0)
            {
                // Освобождаем только удалённые файлы — остальные остаются
                // в кэше и не перерабатываются.
                foreach (var item in selected)
                    CollageFrameRenderer.RemoveFromCache(item.Path);

                CollageChanged?.Invoke(this, EventArgs.Empty);
                StatusText.Text = $"Удалено из коллажа: {removed}";
            }

            UpdateCounts();
        }

        private List<MediaLibraryItem> GetSelectedItems()
        {
            var result = new List<MediaLibraryItem>();

            if (MediaGrid.SelectedItems == null)
                return result;

            foreach (var obj in MediaGrid.SelectedItems)
            {
                if (obj is MediaLibraryItem item)
                    result.Add(item);
            }

            return result;
        }

        // ---- Контекстное меню (ПКМ) ----

        private void MediaGrid_RightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
        {
            if (e.OriginalSource is not FrameworkElement element)
                return;

            var item = element.DataContext as MediaLibraryItem;
            if (item == null)
                return;

            // Если элемент не выделен — выделяем его, чтобы действия применялись к нему.
            if (!MediaGrid.SelectedItems.Contains(item))
            {
                MediaGrid.SelectedItems.Clear();
                MediaGrid.SelectedItems.Add(item);
            }

            var flyout = new MenuFlyout();

            var removeItem = new MenuFlyoutItem { Text = "Удалить из коллажа" };
            removeItem.Click += (s, args) => RemoveSelectedFromCollage();
            flyout.Items.Add(removeItem);

            flyout.ShowAt(element, e.GetPosition(element));
            e.Handled = true;
        }

        // ---- Режим отображения ----

        private void ViewModeToggle_Click(object sender, RoutedEventArgs e)
        {
            bool listMode = ViewModeToggle.IsChecked == true;

            if (listMode)
            {
                MediaGrid.ItemsPanel = (ItemsPanelTemplate)RootGrid.Resources["ListPanel"];
                MediaGrid.ItemTemplate = (DataTemplate)RootGrid.Resources["ListItemTemplate"];
                ViewModeToggle.Content = "Сетка";
            }
            else
            {
                MediaGrid.ItemsPanel = (ItemsPanelTemplate)RootGrid.Resources["GridPanel"];
                MediaGrid.ItemTemplate = (DataTemplate)RootGrid.Resources["GridItemTemplate"];
                ViewModeToggle.Content = "Список";
            }
        }

        // ---- Статус обработки ----

        private void UpdateStatuses()
        {
            foreach (var item in _items)
            {
                bool isProcessing = CollageFrameRenderer.IsPathProcessing(item.Path);
                bool processed = CollageFrameRenderer.IsPathProcessed(item.Path);

                item.IsProcessing = isProcessing;

                string status = isProcessing
                    ? "Обработка…"
                    : processed
                        ? "Готово"
                        : "В очереди";

                if (item.StatusText != status)
                    item.StatusText = status;
            }

            UpdateProgress();
        }

        /// <summary>Обновляет общий прогресс обработки файлов коллажа.</summary>
        private void UpdateProgress()
        {
            try
            {
                if (ProgressPanel == null)
                    return;

                bool loading = CollageFrameRenderer.IsLoading;

                ProgressPanel.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;

                if (!loading)
                    return;

                var (done, total) = CollageFrameRenderer.LoadCounts;

                LoadProgressBar.Value = CollageFrameRenderer.LoadProgress;
                ProgressText.Text = $"Обработка: {done}/{total}";
            }
            catch
            {
                // ignore
            }
        }
    }
}

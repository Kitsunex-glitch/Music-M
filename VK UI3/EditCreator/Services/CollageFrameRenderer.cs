using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using FFMediaToolkit.Decoding;
using FFMediaToolkit.Graphics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using VK_UI3.EditCreator.Models;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Прогресс подготовки файлов коллажа (декодирование видео и загрузка фото).
    /// </summary>
    public sealed class CollageLoadProgress
    {
        /// <summary>Имя обрабатываемого файла.</summary>
        public string ItemName { get; init; } = string.Empty;

        /// <summary>Индекс элемента в списке.</summary>
        public int Index { get; init; }

        /// <summary>Всего элементов.</summary>
        public int Total { get; init; }

        /// <summary>Общий прогресс 0..1.</summary>
        public double Fraction { get; init; }

        /// <summary>Видео ли обрабатывается.</summary>
        public bool IsVideo { get; init; }
    }

    /// <summary>
    /// Рисует анимированный коллаж в кадре эдита: карточки с фото/видео
    /// вылетают на экран по таймингам музыки и ведут себя «физически» —
    /// падают под гравитацией, отскакивают, вращаются и пульсируют от амплитуды.
    /// </summary>
    /// <remarks>
    /// Состояние каждой карточки вычисляется аналитически по времени <c>t</c>,
    /// поэтому рендер детерминирован и одинаково работает и в видео, и в превью
    /// (в том числе при перемотке).
    /// <para>
    /// Видео декодируется <b>один раз</b> при загрузке (берётся постер-кадр),
    /// а не в <see cref="Draw"/>: вызовы FFmpeg из UI-потока во время отрисовки
    /// приводили к нативному падению в <c>avformat</c>.
    /// </para>
    /// </remarks>
    public sealed class CollageFrameRenderer : IDisposable
    {
        /// <summary>Раскладка карточек: смещение по X/Y (доли кадра) и наклон (радианы).</summary>
        private static readonly (float X, float Y, float Rot)[] Layouts =
        {
            (0.00f, 0.00f, 0.00f),
            (-0.13f, 0.09f, -0.07f),
            (0.13f, -0.09f, 0.07f),
            (0.09f, 0.13f, 0.05f),
            (-0.09f, -0.13f, -0.05f),
        };

        /// <summary>
        /// Размер фотографий в куче и в дожде относительно обычной карточки.
        /// Маленькие снимки физически скатываются и складываются в кучу.
        /// </summary>
        private const float PileCardScaleFactor = 0.30f;

        /// <summary>Размер фотографий в фоновом дожде относительно обычной карточки.</summary>
        private const float RainCardScaleFactor = 0.34f;

        /// <summary>
        /// Максимум фотографий в физической куче. Симуляция квадратична по числу
        /// снимков, поэтому на больших наборах ограничиваем количество.
        /// </summary>
        private const int MaxPileItems = 80;

        private readonly CollageSettings _settings;
        private readonly CollageTimeline _timeline;
        private readonly IReadOnlyList<CollageItem> _items;

        /// <summary>
        /// Для каждого элемента — момент, когда его впервые «вытащили» из кучи.
        /// Считается один раз, чтобы не перебирать весь таймлайн на каждом кадре.
        /// </summary>
        private readonly Dictionary<int, double> _itemFirstStart = new();

        /// <summary>Максимальная длительность карточки для каждого элемента.</summary>
        private readonly Dictionary<int, double> _itemDuration = new();

        /// <summary>Битмапы карточек (индекс элемента → битмап).</summary>
        private readonly Dictionary<int, CanvasBitmap> _bitmaps = new();

        /// <summary>
        /// Кадры видео для элементов-видео (индекс элемента → последовательность кадров).
        /// Декодируются один раз при загрузке, чтобы <see cref="Draw"/> не трогал FFmpeg.
        /// </summary>
        private readonly Dictionary<int, CanvasBitmap[]> _videoFrames = new();

        /// <summary>
        /// Частота воспроизведения кадров видео (индекс элемента → кадров в секунду).
        /// Подбирается так, чтобы фрагмент ровно укладывался в длительность карточки.
        /// </summary>
        private readonly Dictionary<int, double> _videoFps = new();

        /// <summary>Базовая частота кадров видео в коллаже.</summary>
        private const int VideoFrameFps = 24;

        /// <summary>Максимальное число кадров видео (защита от огромных клипов).</summary>
        private const int VideoMaxFrames = 72;

        /// <summary>Максимальная ширина кадра видео (чтобы не есть память).</summary>
        private const int VideoMaxWidth = 320;

        /// <summary>
        /// Кэш декодированных видеофрагментов (путь + параметры → кадры).
        /// Позволяет не передекодировать видео при каждой пересборке превью.
        /// </summary>
        private static readonly Dictionary<string, (List<byte[]> Frames, int Width, int Height)> VideoClipCache = new();

        private static readonly object VideoClipCacheLock = new();

        /// <summary>
        /// Кэш готовых битмапов фотографий (путь → битмап). Общий для всех
        /// экземпляров рендерера, чтобы смена настроек не перезагружала файлы.
        /// </summary>
        private static readonly Dictionary<string, CanvasBitmap> PhotoBitmapCache = new();

        /// <summary>Кэш готовых битмапов кадров видео (путь → кадры).</summary>
        private static readonly Dictionary<string, CanvasBitmap[]> VideoBitmapCache = new();

        private static readonly object BitmapCacheLock = new();

        /// <summary>Пути файлов, которые уже обработаны (загружены в кэш).</summary>
        private static readonly HashSet<string> ProcessedPaths = new();

        /// <summary>Файлы, которые обрабатываются прямо сейчас (может быть несколько).</summary>
        private static readonly HashSet<string> ProcessingPaths = new();

        /// <summary>
        /// Сколько видео декодируется одновременно. Держим низким, чтобы
        /// фоновое декодирование не отбирало CPU у UI-потока.
        /// </summary>
        private static readonly int MaxParallelVideoDecodes = Math.Clamp(Environment.ProcessorCount / 4, 1, 2);

        private static int _loadTotal;
        private static int _loadDone;

        /// <summary>Общий прогресс загрузки файлов коллажа (0..1).</summary>
        public static double LoadProgress
        {
            get
            {
                lock (BitmapCacheLock)
                {
                    return _loadTotal > 0 ? Math.Clamp(_loadDone / (double)_loadTotal, 0.0, 1.0) : 0.0;
                }
            }
        }

        /// <summary>Идёт ли сейчас загрузка файлов коллажа.</summary>
        public static bool IsLoading
        {
            get
            {
                lock (BitmapCacheLock)
                {
                    return _loadDone < _loadTotal;
                }
            }
        }

        /// <summary>Сколько файлов уже обработано и сколько всего.</summary>
        public static (int Done, int Total) LoadCounts
        {
            get
            {
                lock (BitmapCacheLock)
                {
                    return (_loadDone, _loadTotal);
                }
            }
        }

        private static void ResetLoadProgress(int total)
        {
            lock (BitmapCacheLock)
            {
                _loadTotal = total;
                _loadDone = 0;
            }
        }

        private static void IncrementLoadProgress()
        {
            lock (BitmapCacheLock)
            {
                _loadDone++;
            }
        }

        /// <summary>Проверяет, обработан ли файл (загружен в кэш).</summary>
        public static bool IsPathProcessed(string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;

            lock (BitmapCacheLock)
            {
                return ProcessedPaths.Contains(path);
            }
        }

        /// <summary>Проверяет, обрабатывается ли файл прямо сейчас.</summary>
        public static bool IsPathProcessing(string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;

            lock (BitmapCacheLock)
            {
                return ProcessingPaths.Contains(path);
            }
        }

        private static void MarkProcessing(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;

            lock (BitmapCacheLock)
            {
                ProcessingPaths.Add(path);
            }
        }

        private static void UnmarkProcessing(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;

            lock (BitmapCacheLock)
            {
                ProcessingPaths.Remove(path);
            }
        }

        private static void MarkProcessed(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;

            lock (BitmapCacheLock)
            {
                ProcessedPaths.Add(path);
            }
        }

        /// <summary>
        /// Убирает из кэша данные одного файла (например, его удалили из
        /// коллажа). Остальные файлы остаются в кэше и не перерабатываются.
        /// </summary>
        public static void RemoveFromCache(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            lock (BitmapCacheLock)
            {
                if (PhotoBitmapCache.TryGetValue(path, out var photo))
                {
                    try { photo?.Dispose(); } catch { /* ignore */ }
                    PhotoBitmapCache.Remove(path);
                }

                // Ключи видео: "<путь>|<кадров>|<seed>".
                string prefix = path + "|";
                var videoKeys = new List<string>();
                foreach (var key in VideoBitmapCache.Keys)
                {
                    if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        videoKeys.Add(key);
                }

                foreach (var key in videoKeys)
                {
                    if (VideoBitmapCache.TryGetValue(key, out var frames) && frames != null)
                    {
                        foreach (var frame in frames)
                        {
                            try { frame?.Dispose(); } catch { /* ignore */ }
                        }
                    }

                    VideoBitmapCache.Remove(key);
                }

                ProcessedPaths.Remove(path);
                ProcessingPaths.Remove(path);
            }

            lock (VideoClipCacheLock)
            {
                string prefix = path + "|";
                var clipKeys = new List<string>();
                foreach (var key in VideoClipCache.Keys)
                {
                    if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        clipKeys.Add(key);
                }

                foreach (var key in clipKeys)
                    VideoClipCache.Remove(key);
            }
        }

        /// <summary>
        /// Сбрасывает кэш загруженных файлов. Вызывается, когда список
        /// элементов коллажа изменился (добавили/удалили файлы).
        /// </summary>
        public static void ClearCache()
        {
            lock (BitmapCacheLock)
            {
                foreach (var kv in PhotoBitmapCache)
                {
                    try { kv.Value?.Dispose(); } catch { /* ignore */ }
                }

                PhotoBitmapCache.Clear();

                foreach (var kv in VideoBitmapCache)
                {
                    if (kv.Value == null)
                        continue;

                    foreach (var frame in kv.Value)
                    {
                        try { frame?.Dispose(); } catch { /* ignore */ }
                    }
                }

                VideoBitmapCache.Clear();
            }

            lock (VideoClipCacheLock)
            {
                VideoClipCache.Clear();
            }

            lock (BitmapCacheLock)
            {
                ProcessedPaths.Clear();
            }

            lock (BitmapCacheLock)
            {
                ProcessingPaths.Clear();
            }
        }

        /// <summary>
        /// Кэш цепочек эффектов (индекс элемента + стиль + конкретный кадр → изображение).
        /// Кадр входит в ключ, потому что у видео он меняется каждый кадр.
        /// </summary>
        private readonly Dictionary<(int Index, CollageStyle Style, CanvasBitmap Bitmap), ICanvasImage> _effects = new();

        /// <summary>Есть ли в таймлайне карточки, появляющиеся из дождя фотографий.</summary>
        private readonly bool _anyRain;

        /// <summary>Элементы, которые в таймлайне появляются из дождя.</summary>
        private readonly HashSet<int> _rainItems = new();

        /// <summary>Есть ли в таймлайне карточки, вытягиваемые из кучи.</summary>
        private readonly bool _anyPile;

        /// <summary>Есть ли в таймлайне карточки в режиме «доска расследования».</summary>
        private readonly bool _anyBoard;

        /// <summary>Кэш раскладки снимков на стене (позиции в координатах стены).</summary>
        private Vector2[] _boardLayout;
        private int _boardLayoutCount = -1;
        private float _boardLayoutWidth;
        private float _boardLayoutHeight;

        /// <summary>Кэш траектории падения фотографий в кучу.</summary>
        private PileTrajectory _pileTrajectory;
        private int _pileTrajectoryCount = -1;
        private float _pileTrajectoryWidth;
        private float _pileTrajectoryHeight;

        /// <summary>Кэш параметров частиц дождя из фотографий.</summary>
        private RainParticle[] _rainParticles;

        /// <summary>Параметры одной «капли» дождя из фотографий.</summary>
        private struct RainParticle
        {
            public int ItemIndex;
            public float StartX;
            public float Phase;
            public float AngleBase;
            public float AngleYBase;
            public float SpeedMul;
        }

        public CollageFrameRenderer(
            CollageSettings settings,
            CollageTimeline timeline,
            IReadOnlyList<CollageItem> items)
        {
            _settings = settings ?? new CollageSettings();
            _timeline = timeline;
            _items = items;

            if (_timeline?.Cards != null)
            {
                foreach (var card in _timeline.Cards)
                {
                    if (card.EnterStyle == CollageEnterStyle.PhotoRain)
                    {
                        _anyRain = true;
                        _rainItems.Add(card.ItemIndex);
                    }
                    else if (card.EnterStyle == CollageEnterStyle.Pile)
                        _anyPile = true;
                    else if (card.EnterStyle == CollageEnterStyle.Board)
                        _anyBoard = true;

                    if (!_itemFirstStart.TryGetValue(card.ItemIndex, out var first) ||
                        card.StartSeconds < first)
                    {
                        _itemFirstStart[card.ItemIndex] = card.StartSeconds;
                    }

                    if (!_itemDuration.TryGetValue(card.ItemIndex, out var duration) ||
                        card.DurationSeconds > duration)
                    {
                        _itemDuration[card.ItemIndex] = card.DurationSeconds;
                    }
                }
            }
        }

        public bool Enabled => _settings.Enabled && _timeline != null && _timeline.Cards.Count > 0;

        /// <summary>
        /// Загружает картинки коллажа в память. Для видео декодируется короткий
        /// фрагмент (в фоне), чтобы <see cref="Draw"/> не трогал FFmpeg.
        /// </summary>
        public async Task LoadAsync(CanvasDevice device, IProgress<CollageLoadProgress> progress = null)
        {
            if (device == null || _items == null)
                return;

            int total = _items.Count;
            ResetLoadProgress(total);

            // ---- 1. Собираем задания на декодирование видео ----
            var videoJobs = new List<VideoJob>();

            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item == null || string.IsNullOrWhiteSpace(item.Path) || !item.IsVideo)
                    continue;

                if (!File.Exists(item.Path))
                    continue;

                // Длительность карточки, в которую попадёт это видео: под неё
                // подбираем длину фрагмента, чтобы кадры не дублировались.
                double cardDuration = GetItemDuration(i);
                if (cardDuration <= 0.1)
                    cardDuration = 2.0;

                // В дожде карточка живёт дольше слота (падает, пока не уйдёт
                // за кадр), поэтому и видеофрагмент берём длиннее.
                if (_rainItems.Contains(i))
                    cardDuration += CollageCard.RainTailSeconds;

                int maxFrames = Math.Clamp(
                    (int)Math.Ceiling(cardDuration * VideoFrameFps) + 1,
                    2,
                    VideoMaxFrames);

                int seed = _settings.RandomSeed * 31 + i * 17;

                videoJobs.Add(new VideoJob
                {
                    Index = i,
                    Item = item,
                    CardDuration = cardDuration,
                    MaxFrames = maxFrames,
                    Seed = seed,
                    CacheKey = $"{item.Path}|{maxFrames}|{seed}"
                });
            }

            // ---- 2. Декодируем видео в фоне (с пониженным приоритетом) ----
            var decodedBitmaps = new Dictionary<int, CanvasBitmap[]>();
            var decodedLock = new object();

            if (videoJobs.Count > 0)
            {
                using var gate = new SemaphoreSlim(MaxParallelVideoDecodes);

                var tasks = videoJobs.Select(job => Task.Run(async () =>
                {
                    await gate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        // Понижаем приоритет потока, чтобы не тормозил UI.
                        try { Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; } catch { /* ignore */ }

                        // Уже декодировано ранее — берём из кэша.
                        lock (BitmapCacheLock)
                        {
                            if (VideoBitmapCache.TryGetValue(job.CacheKey, out var cachedFrames) && cachedFrames != null)
                            {
                                lock (decodedLock)
                                    decodedBitmaps[job.Index] = cachedFrames;

                                return;
                            }
                        }

                        MarkProcessing(job.Item.Path);

                        progress?.Report(new CollageLoadProgress
                        {
                            ItemName = job.Item.DisplayName,
                            Index = job.Index,
                            Total = total,
                            Fraction = total > 0 ? job.Index / (double)total : 0,
                            IsVideo = true
                        });

                        var clip = ExtractVideoClip(
                            job.Item.Path,
                            VideoMaxWidth,
                            job.Seed);

                        if (clip == null)
                            return;

                        // Из длинного кэшированного клипа берём столько кадров,
                        // сколько нужно текущей карточке.
                        int frameCount = Math.Min(job.MaxFrames, clip.Value.Frames.Count);
                        if (frameCount <= 0)
                            return;

                        // Битмапы создаём тоже в фоне — иначе UI-поток подвисает
                        // на загрузке десятков кадров в GPU.
                        var frames = new CanvasBitmap[frameCount];
                        for (int f = 0; f < frames.Length; f++)
                        {
                            frames[f] = CanvasBitmap.CreateFromBytes(
                                device,
                                clip.Value.Frames[f],
                                clip.Value.Width,
                                clip.Value.Height,
                                Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized);
                        }

                        lock (BitmapCacheLock)
                        {
                            VideoBitmapCache[job.CacheKey] = frames;
                        }

                        lock (decodedLock)
                            decodedBitmaps[job.Index] = frames;
                    }
                    catch
                    {
                        // битый файл — пропускаем
                    }
                    finally
                    {
                        UnmarkProcessing(job.Item.Path);
                        gate.Release();
                    }
                })).ToList();

                await Task.WhenAll(tasks);
            }

            // ---- 3. Привязываем готовые битмапы видео ----
            foreach (var job in videoJobs)
            {
                if (!decodedBitmaps.TryGetValue(job.Index, out var frames) || frames == null || frames.Length == 0)
                    continue;

                _videoFrames[job.Index] = frames;
                _bitmaps[job.Index] = frames[0];

                // Проигрываем весь фрагмент ровно за длительность карточки —
                // без зацикливания и дублирования кадров.
                _videoFps[job.Index] = frames.Length / Math.Max(0.1, job.CardDuration);

                MarkProcessed(job.Item.Path);
                IncrementLoadProgress();
            }

            // ---- 4. Загружаем фотографии в фоне (не блокируя UI) ----
            var photoJobs = new List<(int Index, CollageItem Item)>();

            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item == null || string.IsNullOrWhiteSpace(item.Path) || item.IsVideo)
                    continue;

                if (!File.Exists(item.Path))
                    continue;

                photoJobs.Add((i, item));
            }

            if (photoJobs.Count > 0)
            {
                var photoBitmaps = new Dictionary<int, CanvasBitmap>();
                var photoLock = new object();

                using var photoGate = new SemaphoreSlim(MaxParallelVideoDecodes);

                var photoTasks = photoJobs.Select(job => Task.Run(async () =>
                {
                    await photoGate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        try { Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; } catch { /* ignore */ }

                        CanvasBitmap bitmap;

                        lock (BitmapCacheLock)
                        {
                            PhotoBitmapCache.TryGetValue(job.Item.Path, out bitmap);
                        }

                        if (bitmap == null)
                        {
                            MarkProcessing(job.Item.Path);

                            progress?.Report(new CollageLoadProgress
                            {
                                ItemName = job.Item.DisplayName,
                                Index = job.Index,
                                Total = total,
                                Fraction = total > 0 ? job.Index / (double)total : 0,
                                IsVideo = false
                            });

                            bitmap = await CanvasBitmap.LoadAsync(device, job.Item.Path)
                                .AsTask()
                                .ConfigureAwait(false);

                            lock (BitmapCacheLock)
                            {
                                PhotoBitmapCache[job.Item.Path] = bitmap;
                            }

                            UnmarkProcessing(job.Item.Path);
                        }

                        lock (photoLock)
                            photoBitmaps[job.Index] = bitmap;
                    }
                    catch
                    {
                        UnmarkProcessing(job.Item.Path);
                    }
                    finally
                    {
                        photoGate.Release();
                    }
                })).ToList();

                await Task.WhenAll(photoTasks);

                foreach (var job in photoJobs)
                {
                    if (!photoBitmaps.TryGetValue(job.Index, out var bitmap) || bitmap == null)
                        continue;

                    _bitmaps[job.Index] = bitmap;
                    MarkProcessed(job.Item.Path);
                    IncrementLoadProgress();
                }
            }
        }

        /// <summary>Задание на декодирование одного видео.</summary>
        private sealed class VideoJob
        {
            public int Index { get; init; }
            public CollageItem Item { get; init; }
            public double CardDuration { get; init; }
            public int MaxFrames { get; init; }
            public int Seed { get; init; }
            public string CacheKey { get; init; }
        }

        /// <summary>Рисует все карточки, видимые в момент <paramref name="t"/>.</summary>
        public void Draw(CanvasDrawingSession ds, float width, float height, double t, float energy)
        {
            if (!Enabled || ds == null || width <= 1f || height <= 1f)
                return;

            // Доска расследования — полностью собственный сценарий: стена,
            // камера по нити и появление снимков. Обычный пайплайн карточек
            // здесь не используется.
            if (_anyBoard)
            {
                DrawBoardScene(ds, width, height, t, energy);
                DrawBeatFlash(ds, width, height, t);
                return;
            }

            var activeCards = new List<CollageCard>(_timeline.CardsAt(t));

            // Фон: дождь из фотографий и/или куча, из которой вытягиваются снимки.
            if (_anyRain)
                DrawRainBackground(ds, width, height, t, energy, activeCards);

            if (_anyPile)
                DrawPileBackground(ds, width, height, t, energy, activeCards);

            foreach (var card in activeCards)
                DrawCard(ds, width, height, card, t, energy);

            DrawBeatFlash(ds, width, height, t);
        }

        // ---- Дождь из фотографий ----

        /// <summary>
        /// Фоновый дождь: фотографии падают сверху под гравитацией под разными
        /// углами и с 3D-искажением. Из этого дождя потом «вытягиваются» карточки.
        /// </summary>
        private void DrawRainBackground(
            CanvasDrawingSession ds,
            float width,
            float height,
            double t,
            float energy,
            List<CollageCard> activeCards)
        {
            if (_items == null || _items.Count == 0)
                return;

            var particles = GetRainParticles();
            if (particles == null || particles.Length == 0)
                return;

            float baseCardW = width * (float)Math.Clamp(_settings.CardScale, 0.2, 1.2) * RainCardScaleFactor;

            for (int i = 0; i < particles.Length; i++)
            {
                var p = particles[i];
                if (!_bitmaps.TryGetValue(p.ItemIndex, out var bitmap) || bitmap == null)
                    continue;

                // Фотографии в дожде не скрываем: они падают, пока полностью
                // не покинут кадр (цикл падения заканчивается за его пределами).
                float aspect = GetAspect(bitmap);
                float cw = baseCardW;
                float ch = cw * aspect;

                if (!TryGetRainParticleState(i, width, height, cw, ch, t, out float x, out float y, out float angle, out float angleY))
                    continue;

                DrawSimpleCard(ds, p.ItemIndex, bitmap, x, y, cw, ch, 0.85f, angle, angleY, 0.55f, t, energy);
            }
        }

        // ---- Доска расследования ----

        /// <summary>Во сколько раз фоновые снимки на стене меньше активной карточки.</summary>
        private const float BoardCardScaleFactor = 0.52f;

        /// <summary>Длительность переезда камеры от одного снимка к другому, сек.</summary>
        private const double BoardCameraMoveSeconds = 0.9;

        /// <summary>Длительность «прикрепления» снимка к стене, сек.</summary>
        private const double BoardAppearSeconds = 0.45;

        /// <summary>
        /// Полностью собственный сценарий «доски расследования»: стена со всеми
        /// снимками, камера едет по красной нити от снимка к снимку, а сами снимки
        /// появляются (прикрепляются к стене) в момент своей карточки.
        /// </summary>
        private void DrawBoardScene(
            CanvasDrawingSession ds,
            float width,
            float height,
            double t,
            float energy)
        {
            if (_items == null || _items.Count == 0)
                return;

            var layout = GetBoardLayout(width, height);
            if (layout == null || layout.Length == 0)
                return;

            // Текущая карточка — с самым поздним стартом, который уже наступил.
            CollageCard current = null;
            if (_timeline?.Cards != null)
            {
                foreach (var c in _timeline.Cards)
                {
                    if (c.StartSeconds <= t && (current == null || c.StartSeconds > current.StartSeconds))
                        current = c;
                }
            }

            int currentItem = current != null ? Math.Clamp(current.ItemIndex, 0, layout.Length - 1) : -1;

            // Камера: плавно едет по нити от предыдущего снимка к текущему.
            GetBoardCamera(layout, current, t, out float camX, out float camY);

            float centerX = width * 0.5f;
            float centerY = height * 0.5f;

            // ---- Стена (в экранных координатах) ----
            float wallOpacity = (float)Math.Clamp(_settings.BoardWallOpacity, 0.0, 1.0);
            var wallColor = _settings.BoardWallColor;

            if (wallOpacity > 0.001f)
            {
                ds.FillRectangle(new Rect(0, 0, width, height),
                    Color.FromArgb((byte)(255 * wallOpacity), wallColor.R, wallColor.G, wallColor.B));
            }

            // Крапинки «пробки» — темнее цвета стены, с учётом её прозрачности.
            if (wallOpacity > 0.001f)
            {
                byte speckR = (byte)Math.Clamp(wallColor.R * 0.5, 0, 255);
                byte speckG = (byte)Math.Clamp(wallColor.G * 0.5, 0, 255);
                byte speckB = (byte)Math.Clamp(wallColor.B * 0.5, 0, 255);

                var rnd = new Random(4242);
                for (int i = 0; i < 240; i++)
                {
                    float sx = (float)(rnd.NextDouble() * width);
                    float sy = (float)(rnd.NextDouble() * height);
                    float sr = (float)(1.0 + rnd.NextDouble() * 2.4);
                    byte a = (byte)((26 + rnd.Next(0, 36)) * wallOpacity);
                    ds.FillCircle(sx, sy, sr, Color.FromArgb(a, speckR, speckG, speckB));
                }
            }

            float photoScale = (float)Math.Clamp(_settings.BoardPhotoScale, 0.2, 1.0);
            float cardW = width * (float)Math.Clamp(_settings.CardScale, 0.2, 1.2) * photoScale;

            // ---- Прогресс появления и масштаб каждого снимка ----
            var appear = new float[layout.Length];
            var scales = new float[layout.Length];

            for (int i = 0; i < layout.Length; i++)
            {
                double start = GetItemAppearStart(i);
                float p = (float)Math.Clamp((t - start) / BoardAppearSeconds, 0.0, 1.0);
                appear[i] = p;

                // Появление: снимок «втыкается» в стену — чуть больше, с наклоном,
                // затем садится на место.
                float ease = 1f - (float)Math.Pow(1.0 - p, 3.0);
                float overshoot = (float)Math.Sin(p * Math.PI) * 0.10f;
                scales[i] = 0.55f + 0.45f * ease + overshoot;
            }

            float dim = (float)Math.Clamp(_settings.BoardDim, 0.0, 0.9);

            // ---- Снимки на стене ----
            // Текущий рисуем последним, чтобы он был поверх остальных.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < layout.Length; i++)
                {
                    bool isCurrent = i == currentItem;
                    if ((pass == 0) == isCurrent)
                        continue;

                    float p = appear[i];
                    if (p <= 0f)
                        continue; // снимок ещё не появился

                    if (!_bitmaps.TryGetValue(i, out var bitmap) || bitmap == null)
                        continue;

                    float aspect = GetAspect(bitmap);
                    float cw = cardW;
                    float ch = cw * aspect;

                    float x = layout[i].X - camX + centerX;
                    float y = layout[i].Y - camY + centerY;

                    // За пределами кадра — не тратим время.
                    if (x < -cw * 1.6f || x > width + cw * 1.6f ||
                        y < -ch * 1.6f || y > height + ch * 1.6f)
                        continue;

                    float ease = 1f - (float)Math.Pow(1.0 - p, 3.0);
                    float scale = scales[i];

                    float baseAngle = (((i * 37) % 11) - 5) * 0.02f;
                    float angle = baseAngle + (1f - ease) * 0.35f * ((i % 2 == 0) ? 1f : -1f);

                    float alpha = isCurrent ? 1.0f : (1.0f - dim);
                    alpha *= Math.Clamp(p * 1.4f, 0f, 1f);

                    DrawBoardPhoto(ds, i, bitmap, x, y, cw * scale, ch * scale, angle, alpha);

                    // Вспышка-«гвоздь» в момент прикрепления.
                    if (p < 1f)
                    {
                        var nail = GetBoardNailWorld(i, layout[i], cardW * scale, camX, camY, centerX, centerY);
                        float flash = 1f - p;
                        float r = Math.Max(6f, cw * 0.09f) * (0.6f + flash);
                        ds.FillCircle(nail.X, nail.Y, r, Color.FromArgb((byte)(120 * flash), 255, 240, 200));
                    }
                }
            }

            // ---- Красные нити: от гвоздя к гвоздю, с провисанием ----
            // Рисуются ПОСЛЕ снимков, чтобы лежать поверх фотографий.
            // Нить появляется только в момент, когда камера начинает переезд
            // к следующему снимку (то есть когда стартует его карточка).
            var thread = Color.FromArgb(235, 200, 30, 30);
            float threadWidth = Math.Max(2f, width * 0.0035f);

            var hasThread = new bool[layout.Length];

            if (_settings.BoardShowThreads)
            {
                // Связи между снимками просчитаны заранее (см. GetBoardLinks):
                // известно, от какой фотографии к какой идёт нить.
                var links = GetBoardLinks(layout.Length);

                float sagFactor = (float)Math.Clamp(_settings.BoardThreadSag, 0.0, 1.0);

                foreach (var (a, b) in links)
                {
                    if (appear[a] <= 0f || appear[b] <= 0f)
                        continue;

                    hasThread[a] = true;
                    hasThread[b] = true;

                    var nailA = GetBoardNailWorld(a, layout[a], cardW * scales[a], camX, camY, centerX, centerY);
                    var nailB = GetBoardNailWorld(b, layout[b], cardW * scales[b], camX, camY, centerX, centerY);

                    // Фаза покачивания — своя у каждой нити.
                    float phase = a * 1.7f + b * 2.3f;

                    float sway = (float)Math.Clamp(_settings.BoardThreadSway, 0.0, 1.0);
                    float swaySpeed = (float)Math.Clamp(_settings.BoardThreadSwaySpeed, 0.1, 4.0);

                    DrawSaggingThread(ds, nailA, nailB, thread, threadWidth, sagFactor, t, phase, sway, swaySpeed);
                }
            }

            // ---- Гвозди поверх нитей ----
            // Рисуем только те гвозди, к которым реально привязана хотя бы одна нить:
            // «пустых» гвоздей на стене быть не должно.
            for (int i = 0; i < layout.Length; i++)
            {
                if (!hasThread[i])
                    continue;

                if (appear[i] <= 0f)
                    continue;

                if (!_bitmaps.TryGetValue(i, out var bmp) || bmp == null)
                    continue;

                var nail = GetBoardNailWorld(i, layout[i], cardW * scales[i], camX, camY, centerX, centerY);
                float nailAlpha = (i == currentItem ? 1.0f : (1.0f - dim))
                                  * Math.Clamp(appear[i] * 1.4f, 0f, 1f);

                float nailScale = (float)Math.Clamp(_settings.BoardNailSize, 0.3, 3.0);
                DrawBoardNail(ds, nail.X, nail.Y, Math.Max(4f, cardW * 0.024f) * nailScale, nailAlpha);
            }
        }

        /// <summary>Момент, когда снимок появляется на стене (старт его первой карточки).</summary>
        private double GetItemAppearStart(int itemIndex)
        {
            if (_itemFirstStart.TryGetValue(itemIndex, out var start))
                return start;

            return 0;
        }

        /// <summary>
        /// Раскладка снимков на стене: детерминированная сетка 3×N с разбросом,
        /// чтобы доска выглядела «живой», а не строгой таблицей.
        /// </summary>
        private Vector2[] GetBoardLayout(float width, float height)
        {
            int count = _items?.Count ?? 0;
            if (count <= 0)
                return null;

            if (_boardLayout != null &&
                _boardLayoutCount == count &&
                Math.Abs(_boardLayoutWidth - width) < 0.5f &&
                Math.Abs(_boardLayoutHeight - height) < 0.5f)
            {
                return _boardLayout;
            }

            var result = new Vector2[count];

            // Плотность: чем больше, тем меньше ячейка и ближе снимки друг к другу.
            float density = (float)Math.Clamp(_settings.BoardDensity, 0.3, 2.5);
            float cellW = width * 0.95f / density;
            float cellH = height * 0.95f / density;

            // Разброс: 0 — ровная сетка, 1 — снимки сильно вразнобой.
            float scatter = (float)Math.Clamp(_settings.BoardScatter, 0.0, 1.0);

            for (int i = 0; i < count; i++)
            {
                int col = i % 3;
                int row = i / 3;

                var rnd = new Random(_settings.RandomSeed * 7919 + i * 104729);
                float jx = (float)(rnd.NextDouble() - 0.5) * cellW * scatter;
                float jy = (float)(rnd.NextDouble() - 0.5) * cellH * scatter;

                result[i] = new Vector2(col * cellW + jx, row * cellH + jy);
            }

            _boardLayout = result;
            _boardLayoutCount = count;
            _boardLayoutWidth = width;
            _boardLayoutHeight = height;

            return result;
        }

        /// <summary>
        /// Позиция камеры: плавно едет по нити от предыдущего снимка к текущему.
        /// </summary>
        private void GetBoardCamera(
            Vector2[] layout,
            CollageCard current,
            double t,
            out float camX,
            out float camY)
        {
            if (current == null)
            {
                camX = layout[0].X;
                camY = layout[0].Y;
                return;
            }

            int curIdx = Math.Clamp(current.ItemIndex, 0, layout.Length - 1);
            var target = layout[curIdx];

            // Предыдущая карточка в таймлайне.
            CollageCard prev = null;
            if (_timeline?.Cards != null)
            {
                foreach (var c in _timeline.Cards)
                {
                    if (c.StartSeconds < current.StartSeconds &&
                        (prev == null || c.StartSeconds > prev.StartSeconds))
                    {
                        prev = c;
                    }
                }
            }

            var from = prev != null
                ? layout[Math.Clamp(prev.ItemIndex, 0, layout.Length - 1)]
                : target;

            float speed = (float)Math.Clamp(_settings.BoardCameraSpeed, 0.2, 4.0);
            double moveSeconds = BoardCameraMoveSeconds / speed;

            double p = Math.Clamp((t - current.StartSeconds) / moveSeconds, 0.0, 1.0);
            // Плавное замедление (smoothstep).
            p = p * p * (3.0 - 2.0 * p);

            camX = from.X + (target.X - from.X) * (float)p;
            camY = from.Y + (target.Y - from.Y) * (float)p;
        }

        /// <summary>Фоновый снимок на стене: белая рамка, объёмная тень, 3D-наклон и гвоздь.</summary>
        private void DrawBoardPhoto(
            CanvasDrawingSession ds,
            int itemIndex,
            CanvasBitmap bitmap,
            float x,
            float y,
            float cardW,
            float cardH,
            float angle,
            float alpha,
            float tiltX = 0f,
            float tiltY = 0f)
        {
            // 3D-наклон: снимок «отворачивается» от центра кадра — появляется объём.
            var shear = new Matrix3x2(1f, tiltY, tiltX, 1f, 0f, 0f);

            var transform =
                Matrix3x2.CreateTranslation(-cardW / 2f, -cardH / 2f) *
                shear *
                Matrix3x2.CreateRotation(angle) *
                Matrix3x2.CreateTranslation(x, y);

            var previous = ds.Transform;
            ds.Transform = transform * previous;

            try
            {
                float border = Math.Max(3f, cardW * 0.035f);
                var frame = new Rect(-border, -border, cardW + border * 2, cardH + border * 2);

                // Объёмная тень: несколько слоёв с нарастающим смещением.
                for (int s = 3; s >= 1; s--)
                {
                    float off = s * 3.5f;
                    byte a = (byte)(26 * alpha / s);
                    ds.FillRectangle(new Rect(frame.X + off, frame.Y + off * 1.4f, frame.Width, frame.Height),
                        Color.FromArgb(a, 0, 0, 0));
                }

                // Белая рамка.
                ds.FillRectangle(frame, Color.FromArgb((byte)(255 * alpha), 248, 246, 240));

                // Тонкая тень под рамкой — «толщина» картона.
                ds.DrawRectangle(frame, Color.FromArgb((byte)(60 * alpha), 0, 0, 0), 1.5f);

                // Само фото.
                var size = bitmap.SizeInPixels;
                using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, cardW, cardH)))
                using (var layer = ds.CreateLayer(alpha, geometry))
                {
                    ds.DrawImage(bitmap, new Rect(0, 0, cardW, cardH),
                        new Rect(0, 0, size.Width, size.Height));
                }

                // Блик по верхнему левому краю — глянец и объём.
                using (var gloss = new CanvasLinearGradientBrush(ds,
                    Color.FromArgb((byte)(70 * alpha), 255, 255, 255),
                    Color.FromArgb(0, 255, 255, 255))
                {
                    StartPoint = new Vector2(0, 0),
                    EndPoint = new Vector2(cardW * 0.7f, cardH * 0.7f),
                })
                {
                    ds.FillRectangle(new Rect(0, 0, cardW, cardH), gloss);
                }

                // Затемнение по нижнему правому краю — «толщина» снимка.
                using (var shade = new CanvasLinearGradientBrush(ds,
                    Color.FromArgb(0, 0, 0, 0),
                    Color.FromArgb((byte)(60 * alpha), 0, 0, 0))
                {
                    StartPoint = new Vector2(cardW * 0.4f, cardH * 0.4f),
                    EndPoint = new Vector2(cardW, cardH),
                })
                {
                    ds.FillRectangle(new Rect(0, 0, cardW, cardH), shade);
                }

                // Гвоздь здесь НЕ рисуется: он рисуется отдельно поверх нитей
                // и только у тех снимков, к которым привязана хотя бы одна нить.
            }
            finally
            {
                ds.Transform = previous;
            }
        }

        /// <summary>Кэш связей между снимками (кто с кем соединён нитью).</summary>
        private List<(int A, int B)> _boardLinks;
        private int _boardLinksCount = -1;

        /// <summary>
        /// Заранее просчитанный граф связей: от какой фотографии к какой идёт нить.
        /// Строится один раз по порядку карточек в таймлайне (плюс перекрёстные связи),
        /// чтобы во время отрисовки не гадать, кого с кем соединять.
        /// </summary>
        private List<(int A, int B)> GetBoardLinks(int itemCount)
        {
            if (_boardLinks != null && _boardLinksCount == itemCount)
                return _boardLinks;

            var links = new List<(int A, int B)>();
            var seen = new HashSet<long>();

            void Add(int a, int b)
            {
                if (a < 0 || b < 0 || a >= itemCount || b >= itemCount || a == b)
                    return;

                int lo = Math.Min(a, b);
                int hi = Math.Max(a, b);
                long key = ((long)lo << 32) | (uint)hi;

                if (seen.Add(key))
                    links.Add((a, b));
            }

            // Цепочка по порядку карточек: каждая следующая карточка цепляется
            // к предыдущей — именно по этой нити поедет камера.
            if (_timeline?.Cards != null)
            {
                var ordered = _timeline.Cards
                    .OrderBy(c => c.StartSeconds)
                    .ToList();

                for (int i = 0; i + 1 < ordered.Count; i++)
                    Add(ordered[i].ItemIndex, ordered[i + 1].ItemIndex);
            }

            // Перекрёстные связи — чтобы к одному гвоздю цеплялось несколько нитей.
            int extraCount = Math.Clamp(_settings.BoardExtraThreads, 0, 3);
            for (int i = 0; i < itemCount; i++)
            {
                for (int k = 0; k < extraCount; k++)
                {
                    int extra = GetBoardExtraLink(i, k, itemCount);
                    if (extra >= 0)
                        Add(i, extra);
                }
            }

            _boardLinks = links;
            _boardLinksCount = itemCount;

            return links;
        }

        /// <summary>
        /// «Перекрёстная» связь для снимка: ещё один снимок, к которому тянется нить.
        /// Детерминированно, чтобы к одному гвоздю цеплялось несколько нитей.
        /// </summary>
        private static int GetBoardExtraLink(int itemIndex, int slot, int count)
        {
            if (count <= 2)
                return -1;

            var rnd = new Random(31337 + itemIndex * 6151 + slot * 7919);

            // Пробуем несколько раз, чтобы не попасть в соседа по цепочке.
            for (int attempt = 0; attempt < 4; attempt++)
            {
                int candidate = rnd.Next(0, count);

                if (candidate == itemIndex || candidate == itemIndex + 1 || candidate == itemIndex - 1)
                    continue;

                return candidate;
            }

            return -1;
        }

        /// <summary>
        /// Локальная позиция гвоздя на снимке (относительно центра карточки).
        /// Детерминированно зависит от индекса элемента.
        /// </summary>
        private static Vector2 GetBoardNailLocal(int itemIndex, float cardW, float cardH)
        {
            var rnd = new Random(9001 + itemIndex * 7919);
            float nx = (float)(0.15 + rnd.NextDouble() * 0.7) * cardW;
            float ny = (float)(0.12 + rnd.NextDouble() * 0.35) * cardH;

            return new Vector2(nx - cardW * 0.5f, ny - cardH * 0.5f);
        }

        /// <summary>
        /// Мировая (экранная) позиция гвоздя снимка с учётом камеры и наклона карточки.
        /// </summary>
        private Vector2 GetBoardNailWorld(
            int itemIndex,
            Vector2 boardPos,
            float cardW,
            float camX,
            float camY,
            float centerX,
            float centerY)
        {
            float aspect = 1f;
            if (_bitmaps.TryGetValue(itemIndex, out var bmp) && bmp != null)
                aspect = GetAspect(bmp);

            float cw = cardW;
            float ch = cw * aspect;

            var local = GetBoardNailLocal(itemIndex, cw, ch);
            float angle = (((itemIndex * 37) % 11) - 5) * 0.02f;

            float cos = (float)Math.Cos(angle);
            float sin = (float)Math.Sin(angle);

            float rx = local.X * cos - local.Y * sin;
            float ry = local.X * sin + local.Y * cos;

            return new Vector2(
                boardPos.X - camX + centerX + rx,
                boardPos.Y - camY + centerY + ry);
        }

        /// <summary>Гвоздь с объёмом: тень, шляпка с градиентом, ободок и блик.</summary>
        private static void DrawBoardNail(CanvasDrawingSession ds, float x, float y, float radius, float alpha)
        {
            // Тень на стене.
            ds.FillCircle(x + radius * 0.45f, y + radius * 0.55f, radius * 1.05f,
                Color.FromArgb((byte)(90 * alpha), 0, 0, 0));

            // Шляпка с градиентом.
            using (var brush = new CanvasRadialGradientBrush(ds,
                Color.FromArgb((byte)(255 * alpha), 120, 124, 132),
                Color.FromArgb((byte)(255 * alpha), 28, 30, 36))
            {
                Center = new Vector2(x - radius * 0.35f, y - radius * 0.35f),
                RadiusX = radius * 1.6f,
                RadiusY = radius * 1.6f,
            })
            {
                ds.FillCircle(x, y, radius, brush);
            }

            // Ободок.
            ds.DrawCircle(x, y, radius, Color.FromArgb((byte)(200 * alpha), 12, 12, 16),
                Math.Max(1f, radius * 0.18f));

            // Блик.
            ds.FillCircle(x - radius * 0.32f, y - radius * 0.32f, radius * 0.3f,
                Color.FromArgb((byte)(210 * alpha), 235, 240, 250));
        }

        /// <summary>
        /// Провисающая нить между двумя гвоздями: квадратичная кривая с провисанием
        /// вниз, тенью и бликом — чтобы выглядела объёмной.
        /// </summary>
        private static void DrawSaggingThread(
            CanvasDrawingSession ds,
            Vector2 a,
            Vector2 b,
            Color color,
            float width,
            float sagFactor,
            double t,
            float phase,
            float sway,
            float swaySpeed)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            if (dist < 1f)
                return;

            // Провисание: тем сильнее, чем длиннее нить и чем больше настройка.
            float sag = Math.Min(dist * 0.16f, 90f) * sagFactor;

            // Колыхание: нить едва заметно покачивается во времени (как от сквозняка).
            // Амплитуда намеренно небольшая — нить не должна «летать».
            float swayX = (float)Math.Sin(t * 1.1 * swaySpeed + phase) * dist * 0.012f * sway;
            float swayY = (float)Math.Sin(t * 1.5 * swaySpeed + phase * 1.7) * dist * 0.006f * sway;

            var ctrl = new Vector2(
                (a.X + b.X) * 0.5f + swayX,
                (a.Y + b.Y) * 0.5f + sag + swayY);

            const int segments = 18;

            // Тень нити (чуть ниже и темнее).
            using (var shadowBuilder = new CanvasPathBuilder(ds))
            {
                shadowBuilder.BeginFigure(new Vector2(a.X + 2f, a.Y + 3f));
                for (int s = 1; s <= segments; s++)
                {
                    float u = s / (float)segments;
                    float iu = 1f - u;
                    float x = iu * iu * a.X + 2f * iu * u * ctrl.X + u * u * b.X;
                    float y = iu * iu * a.Y + 2f * iu * u * ctrl.Y + u * u * b.Y;
                    shadowBuilder.AddLine(new Vector2(x + 2f, y + 3f));
                }
                shadowBuilder.EndFigure(CanvasFigureLoop.Open);

                using var shadowGeo = CanvasGeometry.CreatePath(shadowBuilder);
                ds.DrawGeometry(shadowGeo, Color.FromArgb(70, 0, 0, 0), width * 1.2f);
            }

            // Сама нить.
            using (var builder = new CanvasPathBuilder(ds))
            {
                builder.BeginFigure(a);
                for (int s = 1; s <= segments; s++)
                {
                    float u = s / (float)segments;
                    float iu = 1f - u;
                    float x = iu * iu * a.X + 2f * iu * u * ctrl.X + u * u * b.X;
                    float y = iu * iu * a.Y + 2f * iu * u * ctrl.Y + u * u * b.Y;
                    builder.AddLine(new Vector2(x, y));
                }
                builder.EndFigure(CanvasFigureLoop.Open);

                using var geo = CanvasGeometry.CreatePath(builder);

                ds.DrawGeometry(geo, color, width);

                // Блик по нити — объём.
                ds.DrawGeometry(geo, Color.FromArgb(90, 255, 200, 200), width * 0.35f);
            }
        }

        /// <summary>
        /// Вычисляет состояние «капли» дождя (позиция, угол, 3D-наклон) в момент <paramref name="t"/>.
        /// Используется и для фона дождя, и для старта карточки, которая из него вылетает.
        /// </summary>
        private bool TryGetRainParticleState(
            int particleIndex,
            float width,
            float height,
            float cardW,
            float cardH,
            double t,
            out float x,
            out float y,
            out float angle,
            out float angleY)
        {
            x = 0f;
            y = 0f;
            angle = 0f;
            angleY = 0f;

            var particles = GetRainParticles();
            if (particles == null || particles.Length == 0)
                return false;

            int index = ((particleIndex % particles.Length) + particles.Length) % particles.Length;
            var p = particles[index];

            float g = (float)(7000.0 * Math.Clamp(_settings.Gravity, 0.05, 4.0) * (height / 1920.0))
                      * (float)Math.Clamp(_settings.RainSpeed, 0.05, 4.0);

            float spread = (float)Math.Clamp(_settings.RainAngleSpread, 0.0, 1.0);
            float tilt3d = (float)Math.Clamp(_settings.Rain3D, 0.0, 1.0);

            // Период, за который фото пролетает кадр сверху вниз.
            float fallTime = (float)Math.Sqrt(2.0 * (height + cardH * 2f) / Math.Max(1f, g)) / Math.Max(0.1f, p.SpeedMul);
            double cycle = (t + p.Phase) % Math.Max(0.25, fallTime);

            y = -cardH + (float)(0.5 * g * p.SpeedMul * cycle * cycle);
            x = p.StartX * width + (float)Math.Sin(t * 0.7 + index) * width * 0.05f;

            angle = p.AngleBase + (float)Math.Sin(t * 1.3 + index) * 0.25f * spread;
            angleY = p.AngleYBase + (float)Math.Sin(t * 0.9 + index * 1.7) * 0.5f * tilt3d;

            return true;
        }

        /// <summary>Индекс «капли» дождя, в которой падает фотография с данным индексом.</summary>
        private int FindRainParticleForItem(int itemIndex, int fallback)
        {
            var particles = GetRainParticles();
            if (particles == null || particles.Length == 0)
                return fallback;

            for (int i = 0; i < particles.Length; i++)
            {
                if (particles[i].ItemIndex == itemIndex)
                    return i;
            }

            return fallback;
        }

        private RainParticle[] GetRainParticles()
        {
            if (_rainParticles != null)
                return _rainParticles;

            if (_items == null || _items.Count == 0)
                return Array.Empty<RainParticle>();

            int density = Math.Clamp(_settings.RainDensity, 1, 60);
            var particles = new RainParticle[density];

            float spread = (float)Math.Clamp(_settings.RainAngleSpread, 0.0, 1.0);
            float tilt3d = (float)Math.Clamp(_settings.Rain3D, 0.0, 1.0);

            for (int i = 0; i < density; i++)
            {
                var rnd = new Random(_settings.RandomSeed * 131 + i * 977 + 7);

                particles[i] = new RainParticle
                {
                    ItemIndex = i % _items.Count,
                    StartX = (float)rnd.NextDouble(),
                    Phase = (float)rnd.NextDouble() * 4f,
                    AngleBase = (float)(rnd.NextDouble() - 0.5) * 1.6f * spread,
                    AngleYBase = (float)(rnd.NextDouble() - 0.5) * 2.0f * tilt3d,
                    SpeedMul = 0.7f + (float)rnd.NextDouble() * 0.6f
                };
            }

            _rainParticles = particles;
            return _rainParticles;
        }

        // ---- Куча фотографий ----

        /// <summary>
        /// Фоновая куча: фотографии падают сверху в начале эдита, затем лежат
        /// внизу под разными углами и с 3D-наклоном. Снимки, которые уже
        /// вытащили на экран, из кучи исчезают.
        /// </summary>
        private void DrawPileBackground(
            CanvasDrawingSession ds,
            float width,
            float height,
            double t,
            float energy,
            List<CollageCard> activeCards)
        {
            if (_items == null || _items.Count == 0)
                return;

            var slots = GetPileSlots(width, height, t);
            if (slots == null || slots.Length == 0)
                return;

            float baseCardW = width * (float)Math.Clamp(_settings.CardScale, 0.2, 1.2) * PileCardScaleFactor;

            int pileCount = Math.Min(_items.Count, Math.Min(slots.Length, MaxPileItems));

            for (int i = 0; i < pileCount; i++)
            {
                if (!_bitmaps.TryGetValue(i, out var bitmap) || bitmap == null)
                    continue;

                // Фото, которое уже вытащили из кучи, в куче больше не показываем.
                if (IsItemTaken(i, t))
                    continue;

                var slot = slots[i];
                float aspect = GetAspect(bitmap);
                float cw = baseCardW;
                float ch = cw * aspect;

                DrawSimpleCard(
                    ds,
                    i,
                    bitmap,
                    width * slot.X,
                    height * slot.Y,
                    cw,
                    ch,
                    0.9f,
                    slot.Angle,
                    slot.AngleY,
                    0.92f,
                    t,
                    energy);
            }
        }

        /// <summary>
        /// Возвращает true, если фотография с индексом <paramref name="itemIndex"/>
        /// уже была вытащена из кучи к моменту <paramref name="t"/>.
        /// </summary>
        private bool IsItemTaken(int itemIndex, double t)
        {
            // O(1): момент «вытаскивания» элемента посчитан заранее.
            return _itemFirstStart.TryGetValue(itemIndex, out var first) && t >= first;
        }

        /// <summary>Возвращает (и кэширует) траекторию падения фотографий в кучу.</summary>
        private PileTrajectory GetPileTrajectory(float width, float height)
        {
            int count = _items?.Count ?? 0;
            if (count == 0)
                return null;

            // Физика кучи — O(n²) по числу фотографий. На больших наборах
            // ограничиваем количество, иначе расчёт подвисает на UI-потоке.
            count = Math.Min(count, MaxPileItems);

            if (_pileTrajectory != null &&
                _pileTrajectoryCount == count &&
                Math.Abs(_pileTrajectoryWidth - width) < 1f &&
                Math.Abs(_pileTrajectoryHeight - height) < 1f)
            {
                return _pileTrajectory;
            }

            // Фотографии в куче маленькие — тогда они физически скатываются
            // и складываются в кучу, а не перекрывают весь кадр.
            float cardW = width * (float)Math.Clamp(_settings.CardScale, 0.2, 1.2) * PileCardScaleFactor;

            _pileTrajectory = CollagePileSimulator.SimulateTrajectory(count, width, height, cardW, cardW, _settings);
            _pileTrajectoryCount = count;
            _pileTrajectoryWidth = width;
            _pileTrajectoryHeight = height;

            return _pileTrajectory;
        }

        /// <summary>Положения фотографий в куче в момент <paramref name="t"/>.</summary>
        private PileSlot[] GetPileSlots(float width, float height, double t)
        {
            var trajectory = GetPileTrajectory(width, height);
            return trajectory?.Sample(t) ?? Array.Empty<PileSlot>();
        }

        /// <summary>
        /// Возвращает визуальный стиль, в котором фотография показывается
        /// в куче и в дожде — тот же, что и у её карточки на экране.
        /// </summary>
        private CollageStyle GetStyleForItem(int itemIndex)
        {
            if (_timeline?.Cards != null)
            {
                foreach (var card in _timeline.Cards)
                {
                    if (card.ItemIndex == itemIndex)
                        return card.Style;
                }
            }

            return _settings.Style;
        }

        /// <summary>
        /// Рисует «служебную» карточку (фон дождя или кучи) без анимации появления.
        /// </summary>
        private void DrawSimpleCard(
            CanvasDrawingSession ds,
            int itemIndex,
            CanvasBitmap bitmap,
            float x,
            float y,
            float cardW,
            float cardH,
            float scale,
            float angle,
            float angleY,
            float alpha,
            double localSeconds,
            float energy)
        {
            var style = GetStyleForItem(itemIndex);

            float cosY = (float)Math.Cos(angleY);
            float sinY = (float)Math.Sin(angleY);

            bool showBack = cosY < 0f;
            float depthScale = Math.Max(0.02f, Math.Abs(cosY));
            float skew = sinY * 0.18f;

            var shear = new Matrix3x2(1f, skew, 0f, 1f, 0f, 0f);

            var transform =
                Matrix3x2.CreateTranslation(-cardW / 2f, -cardH / 2f) *
                Matrix3x2.CreateScale(depthScale, scale) *
                shear *
                Matrix3x2.CreateRotation(angle) *
                Matrix3x2.CreateTranslation(x, y);

            var previous = ds.Transform;
            ds.Transform = transform * previous;

            try
            {
                var size = bitmap.SizeInPixels;

                CollageStylePainter.Draw(ds, new CollageCardContext
                {
                    Bitmap = bitmap,
                    Image = GetEffect(itemIndex, style, bitmap),
                    SourceRect = new Rect(0, 0, size.Width, size.Height),
                    Width = cardW,
                    Height = cardH,
                    Alpha = alpha,
                    LocalSeconds = localSeconds,
                    DurationSeconds = 1.0,
                    Energy = energy,
                    Slot = itemIndex,
                    Style = style,
                    ShowBack = showBack,
                    Settings = _settings,
                });
            }
            finally
            {
                ds.Transform = previous;
            }
        }

        /// <summary>Короткая вспышка кадра на музыкальный акцент.</summary>
        private void DrawBeatFlash(CanvasDrawingSession ds, float width, float height, double t)
        {
            if (!_settings.BeatFlash || _timeline.Beats.Count == 0)
                return;

            const double flashSeconds = 0.18;

            double hit = -1;
            for (int i = 0; i < _timeline.Beats.Count; i++)
            {
                double beat = _timeline.Beats[i];
                if (beat <= t && t - beat < flashSeconds)
                {
                    hit = beat;
                    break;
                }
            }

            if (hit < 0)
                return;

            double p = (t - hit) / flashSeconds;
            byte a = (byte)Math.Clamp(255.0 * _settings.BeatFlashAmount * (1.0 - p), 0.0, 255.0);
            if (a <= 0)
                return;

            ds.FillRectangle(new Rect(0, 0, width, height), Color.FromArgb(a, 255, 255, 255));
        }

        private void DrawCard(
            CanvasDrawingSession ds,
            float width,
            float height,
            CollageCard card,
            double t,
            float energy)
        {
            if (_items == null || card.ItemIndex < 0 || card.ItemIndex >= _items.Count)
                return;

            double local = t - card.StartSeconds;
            if (local < 0)
                return;

            // В дожде карточка не исчезает в конце слота: она продолжает падать,
            // пока полностью не уйдёт за нижний край кадра.
            bool isRain = card.EnterStyle == CollageEnterStyle.PhotoRain;
            double lifetime = card.DurationSeconds + (isRain ? card.TailSeconds : 0.0);
            if (local > lifetime)
                return;

            // Для видео берём текущий кадр анимации, для фото — статичный битмап.
            var bitmap = GetBitmapForCard(card, local);
            if (bitmap == null)
                return;

            // Stop-motion для скрапбукинга: квантуем время до 10 кадров/с.
            double animLocal = local;
            if (card.Style == CollageStyle.Scrapbook)
                animLocal = Math.Floor(local * 10.0) / 10.0;

            // Размеры карточки.
            float cardW = width * (float)Math.Clamp(_settings.CardScale, 0.2, 1.2);
            float aspect = GetAspect(bitmap);
            float cardH = cardW * aspect;

            float maxH = height * 0.78f;
            if (cardH > maxH)
            {
                cardH = maxH;
                cardW = cardH / aspect;
            }

            // Целевая позиция и наклон.
            var layout = Layouts[Math.Abs(card.Slot) % Layouts.Length];
            float targetX = width * (0.5f + layout.X);
            float targetY = height * (0.5f + layout.Y);
            float baseAngle = layout.Rot * (float)Math.Clamp(_settings.RotationAmount, 0.0, 1.0) * 2f;

            double enter = Math.Max(0.05, Math.Min(_settings.EnterSeconds, card.DurationSeconds * 0.5));
            double exit = Math.Max(0.0, Math.Min(_settings.ExitSeconds, card.DurationSeconds * 0.4));

            // Гравитация в пикселях/с², нормированная по высоте кадра.
            float g = (float)(7000.0 * Math.Clamp(_settings.Gravity, 0.05, 4.0) * (height / 1920.0));
            float restitution = (float)Math.Clamp(_settings.Bounciness, 0.0, 0.92);

            float x = targetX;
            float y = targetY;
            float scale = 1f;
            float scaleX = 1f;
            float angle = baseAngle;
            float angleY = 0f;
            float alpha = 1f;

            switch (card.EnterStyle)
            {
                case CollageEnterStyle.Drop:
                {
                    // Падение сверху с отскоками.
                    float startY = -cardH * 0.6f;
                    y = SimulateDrop(startY, targetY, g, restitution, animLocal);

                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);

                    // Небольшой боковой дрейф при падении.
                    float drift = (float)Math.Sin(card.Slot * 1.7) * width * 0.10f;
                    x = targetX + drift * (1f - ease);

                    // Покачивание при приземлении.
                    float wobble = (float)(Math.Exp(-3.0 * animLocal) * Math.Cos(9.0 * animLocal));
                    angle = baseAngle + wobble * 0.14f * (float)Math.Clamp(_settings.RotationAmount, 0.0, 1.0);

                    scale = 0.88f + 0.12f * ease;
                    break;
                }

                case CollageEnterStyle.Slide:
                {
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutBack(p);
                    float dir = card.Slot % 2 == 0 ? -1f : 1f;

                    x = targetX + dir * width * 0.9f * (1f - ease);
                    angle = baseAngle + dir * 0.55f * (1f - ease);
                    scale = 0.9f + 0.1f * ease;
                    break;
                }

                case CollageEnterStyle.Pop:
                {
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutBack(p);

                    scale = 0.2f + 0.8f * ease;
                    angle = baseAngle + (1f - ease) * 0.4f;
                    break;
                }

                case CollageEnterStyle.Flip:
                {
                    // Переворот по горизонтали: сжимаем по X и разворачиваем.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);

                    scaleX = Math.Max(0.02f, ease);
                    scale = 0.9f + 0.1f * ease;
                    angle = baseAngle + (1f - ease) * 0.25f;
                    break;
                }

                case CollageEnterStyle.Zoom:
                {
                    // Резкий наезд из глубины.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutBack(p);

                    scale = 0.08f + 0.92f * ease;
                    angle = baseAngle + (1f - ease) * 0.15f;
                    break;
                }

                case CollageEnterStyle.Spin:
                {
                    // Вкручивается с вращением на 360°.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);
                    float dir = card.Slot % 2 == 0 ? -1f : 1f;

                    angle = baseAngle + dir * (float)(Math.PI * 2.0) * (1f - ease);
                    scale = 0.25f + 0.75f * ease;
                    break;
                }

                case CollageEnterStyle.Rise:
                {
                    // Поднимается снизу вверх.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutBack(p);

                    y = targetY + height * 0.9f * (1f - ease);
                    angle = baseAngle + (1f - ease) * 0.2f;
                    scale = 0.9f + 0.1f * ease;
                    break;
                }

                case CollageEnterStyle.Swing:
                {
                    // Влетает по дуге с маятниковым покачиванием.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);
                    float dir = card.Slot % 2 == 0 ? -1f : 1f;

                    x = targetX + dir * width * 0.8f * (1f - ease);
                    y = targetY - (float)Math.Sin(p * Math.PI) * height * 0.12f;

                    float swing = (float)(Math.Exp(-2.5 * animLocal) * Math.Cos(7.0 * animLocal));
                    angle = baseAngle + dir * 0.7f * (1f - ease) + swing * 0.25f;

                    scale = 0.9f + 0.1f * ease;
                    break;
                }

                case CollageEnterStyle.Toss:
                {
                    // Бросается из угла по параболе.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);
                    float dir = card.Slot % 2 == 0 ? -1f : 1f;

                    x = targetX + dir * width * 0.7f * (1f - ease);
                    y = targetY - height * 0.55f * (1f - ease) + (float)(0.5 * g * 0.15 * (1f - ease) * (1f - ease));

                    angle = baseAngle + dir * 1.1f * (1f - ease);
                    scale = 0.7f + 0.3f * ease;
                    break;
                }

                case CollageEnterStyle.Flip3D:
                {
                    // 3D-переворот: карточка повёрнута рубашкой (180°) и
                    // разворачивается к зрителю картинкой (0°).
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);

                    angleY = (float)(Math.PI * (1.0 - ease));
                    scale = 0.85f + 0.15f * ease;
                    break;
                }

                case CollageEnterStyle.PhotoRain:
                {
                    // Фото «приплывает» из дождя: стартует из той самой капли,
                    // которая падает в этот момент, и летит к зрителю.
                    float attract = (float)Math.Clamp(_settings.RainAttractSpeed, 0.1, 4.0);
                    double enterDuration = Math.Max(0.05, enter / attract);

                    float p = (float)Math.Clamp(animLocal / enterDuration, 0.0, 1.0);
                    float ease = EaseOutCubic(p);
                    float easeBack = EaseOutBack(p);

                    // Стартовая точка — реальная «капля» дождя в момент начала слота.
                    int particleIndex = FindRainParticleForItem(card.ItemIndex, card.Slot);

                    if (!TryGetRainParticleState(
                            particleIndex,
                            width,
                            height,
                            cardW,
                            cardH,
                            card.StartSeconds,
                            out float startX,
                            out float startY,
                            out float startAngle,
                            out float startAngleY))
                    {
                        startX = targetX;
                        startY = height * 0.05f;
                        startAngle = baseAngle;
                        startAngleY = 0f;
                    }

                    x = startX + (targetX - startX) * ease;
                    y = startY + (targetY - startY) * ease;

                    // В дожде фото маленькое и повёрнутое, к зрителю — увеличивается.
                    scale = 0.12f + 0.88f * easeBack;

                    angle = startAngle + (baseAngle - startAngle) * ease;
                    angleY = startAngleY * (1f - ease);

                    // Лёгкое «подлётное» покачивание по дуге.
                    y += (float)Math.Sin(p * Math.PI) * height * 0.05f;
                    break;
                }

                case CollageEnterStyle.Pile:
                {
                    // Фото вытягивается из кучи: стартует маленьким в своей точке
                    // кучи (под углом и с 3D-наклоном) и «вылетает» на экран.
                    // Стартуем из той точки кучи, где фото лежало в момент начала слота.
                    var slots = GetPileSlots(width, height, card.StartSeconds);
                    var slot = slots.Length > 0
                        ? slots[Math.Abs(card.ItemIndex) % slots.Length]
                        : default;

                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutBack(p);

                    float pileX = width * slot.X;
                    float pileY = height * slot.Y;

                    x = pileX + (targetX - pileX) * ease;
                    y = pileY + (targetY - pileY) * ease;

                    angle = slot.Angle + (baseAngle - slot.Angle) * ease;
                    angleY = slot.AngleY * (1f - ease);

                    // В куче фото маленькое, на экране — полного размера.
                    scale = PileCardScaleFactor + (1f - PileCardScaleFactor) * ease;
                    break;
                }
            }

            // Объёмный наклон карточки в 3D (покачивание вокруг вертикальной оси).
            if (_settings.Tilt3D > 0.001)
            {
                double speed = Math.Max(0.05, _settings.Tilt3DSpeed);
                angleY += (float)(Math.Sin(local * speed * Math.PI * 2.0 + card.Slot * 1.3) * _settings.Tilt3D * 0.6);
            }

            // Реакция на амплитуду музыки.
            scale *= 1f + Math.Clamp(energy, 0f, 1f) * (float)_settings.PulseAmount;

            // Исчезновение в конце слота.
            if (isRain)
            {
                // Дождь: карточка не растворяется — она либо падает вниз и уходит
                // за кадр целиком, либо (если включён возврат) улетает обратно
                // в дождь, из которого вылетела.
                if (local > card.DurationSeconds)
                {
                    double tail = Math.Max(0.05, card.TailSeconds);
                    float p = (float)Math.Clamp((local - card.DurationSeconds) / tail, 0.0, 1.0);

                    if (_settings.RainReturnToRain)
                    {
                        float ease = EaseOutCubic(p);

                        int particleIndex = FindRainParticleForItem(card.ItemIndex, card.Slot);
                        if (TryGetRainParticleState(
                                particleIndex,
                                width,
                                height,
                                cardW,
                                cardH,
                                t,
                                out float backX,
                                out float backY,
                                out float backAngle,
                                out float backAngleY))
                        {
                            x += (backX - x) * ease;
                            y += (backY - y) * ease;
                            angle += (backAngle - angle) * ease;
                            angleY += (backAngleY - angleY) * ease;
                        }

                        // Уменьшается до размера «капли» дождя и растворяется в ней.
                        scale *= 1f - (1f - RainCardScaleFactor) * ease;
                        alpha = 1f - 0.15f * ease;
                    }
                    else
                    {
                        double fall = local - card.DurationSeconds;
                        float rainG = g * 0.6f;

                        y += (float)(0.5 * rainG * fall * fall);
                        angle += (float)(fall * 0.5);
                    }
                }
            }
            else if (exit > 0.01 && local > card.DurationSeconds - exit)
            {
                float p = (float)Math.Clamp((local - (card.DurationSeconds - exit)) / exit, 0.0, 1.0);
                alpha = 1f - p;
                scale *= 1f - 0.12f * p;

                if (card.EnterStyle == CollageEnterStyle.Pile)
                {
                    // Фото «растворяется» на месте — в кучу оно не возвращается.
                    scale *= 1f - 0.25f * p;
                }
                else
                {
                    // Карточка «уезжает» вниз, будто её утянуло гравитацией.
                    y += (float)(0.5 * g * 0.25 * p * p * exit * exit);
                }
            }

            if (alpha <= 0.01f)
                return;

            DrawCardImage(ds, card, bitmap, x, y, cardW, cardH, scale, scaleX, angle, angleY, alpha, local, energy);
        }

        private void DrawCardImage(
            CanvasDrawingSession ds,
            CollageCard card,
            CanvasBitmap bitmap,
            float x,
            float y,
            float cardW,
            float cardH,
            float scale,
            float scaleX,
            float angle,
            float angleY,
            float alpha,
            double localSeconds,
            float energy)
        {
            // 3D-поворот вокруг вертикальной оси: ширина сжимается по cos,
            // а перспектива добавляется лёгким вертикальным скосом.
            float cosY = (float)Math.Cos(angleY);
            float sinY = (float)Math.Sin(angleY);

            bool showBack = cosY < 0f;
            float depthScale = Math.Max(0.02f, Math.Abs(cosY));
            float skew = sinY * 0.18f;

            var shear = new Matrix3x2(1f, skew, 0f, 1f, 0f, 0f);

            var transform =
                Matrix3x2.CreateTranslation(-cardW / 2f, -cardH / 2f) *
                Matrix3x2.CreateScale(scaleX * depthScale, scale) *
                shear *
                Matrix3x2.CreateRotation(angle) *
                Matrix3x2.CreateTranslation(x, y);

            var previous = ds.Transform;
            ds.Transform = transform * previous;

            try
            {
                var size = bitmap.SizeInPixels;

                CollageStylePainter.Draw(ds, new CollageCardContext
                {
                    Bitmap = bitmap,
                    Image = GetEffect(card.ItemIndex, card.Style, bitmap),
                    SourceRect = new Rect(0, 0, size.Width, size.Height),
                    Width = cardW,
                    Height = cardH,
                    Alpha = alpha,
                    LocalSeconds = localSeconds,
                    DurationSeconds = card.DurationSeconds,
                    Energy = energy,
                    Slot = card.Slot,
                    Style = card.Style,
                    ShowBack = showBack,
                    Settings = _settings,
                });
            }
            finally
            {
                ds.Transform = previous;
            }
        }

        /// <summary>
        /// Возвращает (и кэширует) цепочку эффектов для пары «элемент + стиль».
        /// </summary>
        private ICanvasImage GetEffect(int index, CollageStyle style, CanvasBitmap bitmap)
        {
            var key = (index, style, bitmap);
            if (_effects.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var effect = CollageImageEffects.Build(bitmap, style);
            _effects[key] = effect;
            return effect;
        }

        private static float GetAspect(CanvasBitmap bitmap)
        {
            if (bitmap == null)
                return 1.0f;

            var size = bitmap.SizeInPixels;
            if (size.Width <= 0 || size.Height <= 0)
                return 1.0f;

            // Допускаем как вертикальные (9:16), так и горизонтальные кадры.
            return Math.Clamp(size.Height / (float)size.Width, 0.4f, 2.2f);
        }

        /// <summary>
        /// Достаёт один постер-кадр из видео. Вызывается в фоне при загрузке,
        /// чтобы во время отрисовки FFmpeg вообще не трогался.
        /// </summary>
        public static (byte[] Bytes, int Width, int Height)? ExtractPoster(string path)
        {
            try
            {
                // Нативные библиотеки FFmpeg должны быть загружены до первого
                // обращения к декодеру (в том числе из фоновых потоков).
                FFMediaToolkit.FFmpegLoader.LoadFFmpeg();

                using var file = MediaFile.Open(path, new MediaOptions
                {
                    StreamsToLoad = MediaMode.Video,
                    VideoPixelFormat = ImagePixelFormat.Bgra32
                });

                var stream = file.Video;
                if (stream == null)
                    return null;

                // Пробуем взять кадр из середины клипа, иначе — с начала.
                double at = 0.5;
                try
                {
                    double duration = file.Info.Duration.TotalSeconds;
                    if (duration > 0.4)
                        at = Math.Min(duration * 0.35, 2.0);
                }
                catch
                {
                    // длительность неизвестна — берём 0.5 с
                }

                if (!stream.TryGetFrame(TimeSpan.FromSeconds(at), out var frame) &&
                    !stream.TryGetFrame(TimeSpan.Zero, out frame))
                {
                    return null;
                }

                return (frame.Data.ToArray(), frame.ImageSize.Width, frame.ImageSize.Height);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Декодирует короткий фрагмент видео со случайного момента: набор кадров
        /// уменьшенного размера. Звук не декодируется (StreamsToLoad = Video),
        /// поэтому в коллаже видео всегда без звука.
        /// </summary>
        private static (List<byte[]> Frames, int Width, int Height)? ExtractVideoClip(
            string path,
            int maxWidth,
            int seed)
        {
            // Ключ кэша не зависит от длительности карточки: клип всегда
            // декодируется одной и той же длины, а нужное число кадров
            // отрезается при использовании. Так смена тайминга не заставляет
            // заново декодировать все видео.
            string cacheKey = $"{path}|{maxWidth}|{seed}";

            lock (VideoClipCacheLock)
            {
                if (VideoClipCache.TryGetValue(cacheKey, out var cached))
                    return cached;
            }

            int maxFrames = VideoMaxFrames;
            double clipDuration = VideoMaxFrames / (double)VideoFrameFps;

            try
            {
                // Нативные библиотеки FFmpeg должны быть загружены до первого
                // обращения к декодеру (в том числе из фоновых потоков).
                FFMediaToolkit.FFmpegLoader.LoadFFmpeg();

                using var file = MediaFile.Open(path, new MediaOptions
                {
                    StreamsToLoad = MediaMode.Video,
                    VideoPixelFormat = ImagePixelFormat.Bgra32
                });

                var stream = file.Video;
                if (stream == null)
                    return null;

                double duration = 0;
                try { duration = file.Info.Duration.TotalSeconds; } catch { /* неизвестно */ }

                // Случайный момент старта, но так, чтобы фрагмент нужной длины
                // целиком поместился в клип (иначе пришлось бы дублировать кадры).
                var rnd = new Random(seed);
                double start = 0;
                if (duration > 0.5)
                {
                    double maxStart = Math.Max(0.0, duration - Math.Max(0.1, clipDuration));
                    start = rnd.NextDouble() * maxStart;
                }

                if (!stream.TryGetFrame(TimeSpan.FromSeconds(start), out var frame) &&
                    !stream.TryGetFrame(TimeSpan.Zero, out frame))
                {
                    return null;
                }

                int srcW = frame.ImageSize.Width;
                int srcH = frame.ImageSize.Height;
                if (srcW <= 0 || srcH <= 0)
                    return null;

                // Уменьшаем кадр, чтобы не занимать десятки мегабайт на видео.
                int dstW = Math.Min(srcW, Math.Max(64, maxWidth));
                int dstH = Math.Max(1, (int)Math.Round(srcH * (dstW / (double)srcW)));

                // Ориентация из метаданных (телефонные видео часто лежат
                // «боком» с флагом поворота) — иначе вертикальное видео
                // превращается в горизонтальное.
                int rotation = 0;
                try
                {
                    rotation = (int)Math.Round(stream.Info.Rotation);
                }
                catch
                {
                    // метаданных нет — считаем, что поворота нет
                }

                int rot = ((rotation % 360) + 360) % 360;
                bool swapAxes = rot == 90 || rot == 270;
                int finalW = swapAxes ? dstH : dstW;
                int finalH = swapAxes ? dstW : dstH;

                byte[] ProcessFrame(byte[] data)
                {
                    var scaled = Downscale(data, srcW, srcH, dstW, dstH);
                    return rot == 0 ? scaled : Rotate(scaled, dstW, dstH, rot);
                }

                // Родная частота кадров видео: чтобы не получить замедление,
                // берём каждый N-й кадр, соответствующий VideoFrameFps.
                double nativeFps = 30;
                try
                {
                    double avg = stream.Info.AvgFrameRate;
                    if (avg > 0.5 && avg < 240)
                        nativeFps = avg;
                }
                catch
                {
                    // оставляем 30 fps
                }

                // Отбираем кадры по времени, а не по счётчику: так частота
                // получается ровной независимо от родного fps видео.
                double frameDuration = 1.0 / Math.Max(1.0, nativeFps);
                double targetInterval = 1.0 / VideoFrameFps;
                double currentTime = 0;
                double nextTarget = targetInterval;

                var frames = new List<byte[]>(maxFrames)
                {
                    ProcessFrame(frame.Data.ToArray())
                };

                while (frames.Count < maxFrames)
                {
                    if (!stream.TryGetNextFrame(out var next))
                        break;

                    currentTime += frameDuration;

                    if (currentTime + 1e-6 < nextTarget)
                        continue;

                    frames.Add(ProcessFrame(next.Data.ToArray()));
                    nextTarget += targetInterval;
                }

                var result = (frames, finalW, finalH);

                lock (VideoClipCacheLock)
                {
                    VideoClipCache[cacheKey] = result;
                }

                return result;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Простое уменьшение BGRA-кадра (ближайший сосед).</summary>
        private static byte[] Downscale(byte[] src, int srcW, int srcH, int dstW, int dstH)
        {
            if (srcW == dstW && srcH == dstH)
                return src;

            var dst = new byte[dstW * dstH * 4];

            for (int y = 0; y < dstH; y++)
            {
                int sy = (int)((long)y * srcH / dstH);
                int srcRow = sy * srcW * 4;
                int dstRow = y * dstW * 4;

                for (int x = 0; x < dstW; x++)
                {
                    int sx = (int)((long)x * srcW / dstW);
                    int si = srcRow + sx * 4;
                    int di = dstRow + x * 4;

                    dst[di] = src[si];
                    dst[di + 1] = src[si + 1];
                    dst[di + 2] = src[si + 2];
                    dst[di + 3] = src[si + 3];
                }
            }

            return dst;
        }

        /// <summary>
        /// Поворачивает BGRA-кадр на 90/180/270 градусов по часовой стрелке.
        /// Нужно для телефонных видео, у которых ориентация задана метаданными.
        /// </summary>
        private static byte[] Rotate(byte[] src, int srcW, int srcH, int rotationDegrees)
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

            // 90 или 270 градусов — меняются местами ширина и высота.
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
                        // по часовой стрелке
                        dx = srcH - 1 - y;
                        dy = x;
                    }
                    else
                    {
                        // против часовой стрелки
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

        /// <summary>
        /// Возвращает кадр для карточки: для видео — текущий кадр анимации,
        /// для фото — статичный битмап.
        /// </summary>
        private CanvasBitmap GetBitmapForCard(CollageCard card, double localSeconds)
        {
            if (_videoFrames.TryGetValue(card.ItemIndex, out var frames) && frames != null && frames.Length > 0)
            {
                // Частота подобрана под длительность карточки, поэтому фрагмент
                // проигрывается целиком и кадры не дублируются.
                double fps = _videoFps.TryGetValue(card.ItemIndex, out var f) && f > 0.01
                    ? f
                    : VideoFrameFps;

                int index = (int)(localSeconds * fps);
                index = Math.Clamp(index, 0, frames.Length - 1);
                return frames[index];
            }

            return _bitmaps.TryGetValue(card.ItemIndex, out var bitmap) ? bitmap : null;
        }

        /// <summary>
        /// Максимальная длительность карточки, в которой показывается элемент —
        /// под неё подбирается длина видеофрагмента.
        /// </summary>
        private double GetItemDuration(int itemIndex)
        {
            // O(1): длительности посчитаны заранее в конструкторе.
            return _itemDuration.TryGetValue(itemIndex, out var duration) ? duration : 0;
        }

        /// <summary>
        /// Аналитическая симуляция падения с отскоками: тело стартует из <paramref name="startY"/>
        /// без начальной скорости, падает с ускорением <paramref name="g"/> до <paramref name="targetY"/>
        /// и отскакивает с коэффициентом восстановления <paramref name="restitution"/>.
        /// </summary>
        private static float SimulateDrop(float startY, float targetY, float g, float restitution, double time)
        {
            float distance = targetY - startY;
            if (distance <= 0.001f || g <= 0.001f)
                return targetY;

            double tFall = Math.Sqrt(2.0 * distance / g);
            if (time <= tFall)
                return startY + (float)(0.5 * g * time * time);

            double t = time - tFall;
            float impactV = (float)(g * tFall);

            for (int i = 0; i < 8; i++)
            {
                float upV = impactV * restitution;
                if (upV < 30f)
                    break;

                double tBounce = 2.0 * upV / g;
                if (t <= tBounce)
                    return targetY - (float)(upV * t) + (float)(0.5 * g * t * t);

                t -= tBounce;
                impactV = upV;
            }

            return targetY;
        }

        private static float EaseOutCubic(float p)
        {
            float q = 1f - p;
            return 1f - q * q * q;
        }

        private static float EaseOutBack(float p)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float q = p - 1f;
            return 1f + c3 * q * q * q + c1 * q * q;
        }

        public void Dispose()
        {
            foreach (var kv in _effects)
            {
                // Базовый стиль возвращает сам битмап — его освобождает кэш.
                if (kv.Value is IDisposable disposable && !ReferenceEquals(kv.Value, kv.Key.Bitmap))
                {
                    try { disposable.Dispose(); } catch { /* ignore */ }
                }
            }

            _effects.Clear();

            // Битмапы не освобождаем: они лежат в общем статическом кэше
            // и переиспользуются при следующей пересборке превью.
            _videoFrames.Clear();
            _bitmaps.Clear();
        }
    }
}

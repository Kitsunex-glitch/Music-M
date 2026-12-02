#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace VK_UI3.Controls.BetterLyric;

/// <summary>
/// Категории отладочных сообщений <see cref="BetterLyric"/>.
/// Позволяют включать только нужный слой: например, только отрисовку или только раскладку.
/// </summary>
[Flags]
public enum BetterLyricLogCategory
{
    None = 0,

    /// <summary>Жизненный цикл контрола: ApplyTemplate, CreateResources, Loaded/Unloaded.</summary>
    Lifecycle = 1 << 0,

    /// <summary>Пересоздание строк и раскладка: TriggerRelayout, RequestRelayout, MeasureAndArrange.</summary>
    Layout = 1 << 1,

    /// <summary>Отрисовка: диапазон видимых строк, пропуски, пустые кадры.</summary>
    Draw = 1 << 2,

    /// <summary>Анимации появления/исчезновения: YOffset, Scale, Blur, Opacity.</summary>
    Anim = 1 << 3,

    /// <summary>Прокрутка: прилипание к строке, колесо, дебаунс-возврат.</summary>
    Scroll = 1 << 4,

    /// <summary>Загрузка и применение текста песни (LyricsPage).</summary>
    Data = 1 << 5,

    All = Lifecycle | Layout | Draw | Anim | Scroll | Data
}

/// <summary>
/// Централизованный переключаемый логгер для контроля <see cref="BetterLyric"/>.
/// <para>
/// Выключен по умолчанию — при <see cref="Enabled"/> = <c>false</c> все вызовы
/// сводятся к проверке булевого поля, поэтому оверхед нулевой.
/// </para>
/// <para>
/// Включить можно двумя способами:
/// <list type="bullet">
///   <item>из XAML: <c>IsDebugLoggingEnabled="True"</c> у <c>BetterLyric</c>;</item>
///   <item>из кода: <c>BetterLyricDebugLog.Enabled = true;</c></item>
/// </list>
/// </para>
/// <para>
/// ВАЖНО: запись выполняется в фоновом потоке через очередь. <c>Debug.WriteLine</c>
/// синхронно блокирует вызывающий поток, а логгер вызывается из кадрового цикла
/// <c>CompositionTarget.Rendering</c> (UI-поток, ~60 раз/с). Раньше это давало
/// регулярные «подвисания» интерфейса при открытом тексте песни в DEBUG-сборке.
/// </para>
/// </summary>
public static class BetterLyricDebugLog
{
    /// <summary>
    /// Глобальный переключатель. Проверяется в горячем пути, поэтому держим его как volatile-поле.
    /// <para>
    /// Выключен по умолчанию в ЛЮБОЙ конфигурации: диагностика включается явно
    /// (свойство <c>IsDebugLoggingEnabled</c> или <see cref="Enabled"/>).
    /// </para>
    /// </summary>
    private static volatile bool _enabled = false;

    /// <summary>Активные категории сообщений.</summary>
    private static volatile int _categories = (int)BetterLyricLogCategory.All;

    /// <summary>Минимальный интервал между «кадровыми» сообщениями одной категории, мс.</summary>
    private static volatile int _frameThrottleMs = 250;

    private static long _frameCounter;

    // Время последнего сообщения по каждой категории (Environment.TickCount64).
    private static readonly long[] LastWriteTicks = new long[8];

    /// <summary>Включена ли отладочная запись.</summary>
    public static bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (value)
            {
                ResetCounters();
                Write(BetterLyricLogCategory.Lifecycle, "=== Debug logging ENABLED ===");
            }
            else
            {
                Write(BetterLyricLogCategory.Lifecycle, "=== Debug logging DISABLED ===");
                Flush();
            }
        }
    }

    /// <summary>Активные категории.</summary>
    public static BetterLyricLogCategory Categories
    {
        get => (BetterLyricLogCategory)_categories;
        set => _categories = (int)value;
    }

    /// <summary>Троттлинг для сообщений, которые потенциально пишутся каждый кадр.</summary>
    public static int FrameThrottleMs
    {
        get => _frameThrottleMs;
        set => _frameThrottleMs = Math.Max(0, value);
    }

    /// <summary>Номер текущего кадра отрисовки (увеличивается в <see cref="NextFrame"/>).</summary>
    public static long Frame => Interlocked.Read(ref _frameCounter);

    /// <summary>Увеличивает счётчик кадров. Вызывается из кадрового цикла.</summary>
    public static void NextFrame() => Interlocked.Increment(ref _frameCounter);

    /// <summary>Сбрасывает счётчик кадров и метки троттлинга.</summary>
    public static void ResetCounters()
    {
        Interlocked.Exchange(ref _frameCounter, 0);
        for (int i = 0; i < LastWriteTicks.Length; i++)
            LastWriteTicks[i] = 0;
    }

    /// <summary>Включена ли указанная категория.</summary>
    public static bool IsEnabled(BetterLyricLogCategory category)
    {
        if (!_enabled) return false;
        return (_categories & (int)category) != 0;
    }

    /// <summary>Записать сообщение, если включены логи и категория.</summary>
    public static void Write(BetterLyricLogCategory category, string message)
    {
        if (!IsEnabled(category)) return;
        Enqueue(Format(category, message));
    }

    /// <summary>
    /// Записать сообщение с троттлингом по категории.
    /// Возвращает <c>true</c>, если сообщение действительно было записано.
    /// </summary>
    public static bool WriteThrottled(BetterLyricLogCategory category, string message)
    {
        if (!IsEnabled(category)) return false;
        if (!PassThrottle(category)) return false;

        Enqueue(Format(category, message));
        return true;
    }

    /// <summary>
    /// Записать «важное» сообщение (пустой кадр, ошибка, смена трека).
    /// <para>
    /// Раньше писал без ограничений — но вызывается и из кадрового цикла, поэтому
    /// теперь тоже проходит троттлинг: очередь не должна расти на 60 строк/с.
    /// </para>
    /// </summary>
    public static void WriteAlways(BetterLyricLogCategory category, string message)
    {
        if (!IsEnabled(category)) return;
        if (!PassThrottle(category)) return;

        Enqueue(Format(category, message));
    }

    /// <summary>
    /// Дожидается записи всех накопленных сообщений. Вызывать при завершении
    /// приложения и при выключении логирования.
    /// </summary>
    public static void Flush()
    {
        while (_queue.TryDequeue(out var line))
        {
            Interlocked.Decrement(ref _queueCount);
            try { Debug.WriteLine(line); } catch { /* канал диагностики может быть закрыт */ }
        }
    }

    #region Асинхронная запись

    // Ограничение очереди: при всплеске сообщения отбрасываются, а не блокируют UI.
    private const int MaxQueueLength = 2000;

    private static readonly ConcurrentQueue<string> _queue = new();
    private static readonly AutoResetEvent _hasItems = new(false);
    private static readonly object _writerLock = new();

    private static int _queueCount;
    private static volatile bool _writerRunning;
    private static Thread? _writerThread;

    private static void Enqueue(string line)
    {
        if (Interlocked.Increment(ref _queueCount) > MaxQueueLength)
        {
            // Переполнение — сообщение отбрасываем (диагностика не важнее отзывчивости UI).
            Interlocked.Decrement(ref _queueCount);
            return;
        }

        _queue.Enqueue(line);
        EnsureWriterStarted();
        _hasItems.Set();
    }

    private static void EnsureWriterStarted()
    {
        if (_writerRunning) return;

        lock (_writerLock)
        {
            if (_writerRunning) return;

            _writerRunning = true;
            _writerThread = new Thread(WriterLoop)
            {
                IsBackground = true,
                Name = "BetterLyricDebugLog",
                // Ниже обычного: диагностика не должна конкурировать с UI-потоком.
                Priority = ThreadPriority.BelowNormal,
            };
            _writerThread.Start();
        }
    }

    private static void WriterLoop()
    {
        while (_writerRunning)
        {
            // Таймаут — чтобы поток не занимал CPU, когда сообщений нет.
            _hasItems.WaitOne(200);

            while (_queue.TryDequeue(out var line))
            {
                Interlocked.Decrement(ref _queueCount);
                try { Debug.WriteLine(line); } catch { /* канал диагностики может быть закрыт */ }
            }
        }
    }

    #endregion

    /// <summary>Проходит ли сообщение категории троттлинг (обновляет метку времени).</summary>
    private static bool PassThrottle(BetterLyricLogCategory category)
    {
        int index = CategoryIndex(category);
        if (index < 0) return true;

        long now = Environment.TickCount64;
        long last = Interlocked.Read(ref LastWriteTicks[index]);
        if (now - last < _frameThrottleMs) return false;

        Interlocked.Exchange(ref LastWriteTicks[index], now);
        return true;
    }

    private static int CategoryIndex(BetterLyricLogCategory category)
    {
        for (int i = 0; i < 8; i++)
        {
            if ((int)category == 1 << i) return i;
        }
        return -1;
    }

    private static string Format(BetterLyricLogCategory category, string message)
        => $"[{DateTime.Now:HH:mm:ss.fff}] [BetterLyric/{category}] [f{Interlocked.Read(ref _frameCounter)}] {message}";
}

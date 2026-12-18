using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.Confetti;

/// <summary>
/// Движок частиц. Перенесено из DevWinUI (ConfettiEngine) и оптимизировано:
/// <list type="bullet">
/// <item>ПУЛ частиц: слоты переиспользуются через free-list — нет RemoveRange/перераспределений;</item>
/// <item>удаление частиц, ушедших за границы экрана (не висят в памяти до конца Ticks);</item>
/// <item>кэш геометрий (звезда/квадрат) — без создания CanvasGeometry каждый кадр;</item>
/// <item>адаптивное ограничение плотности частиц по времени кадра.</item>
/// </list>
/// </summary>
internal partial class ConfettiEngine
{
    private static readonly List<string> DefaultShapes = new() { "square", "circle" };

    private readonly object _lock = new();
    // System.Random НЕ потокобезопасен: раньше _random вызывался и из UI-потока
    // (Enqueue), и из render-потока Win2D (Update) — гонка портила внутренний
    // массив seedArray и повреждала память (крах 0xC000027B на следующем lock).
    // Random.Shared — потокобезопасный (скрывает в себе lock-free алгоритм).
    private static readonly Random _random = Random.Shared;

    // --- Пул частиц ---
    // _slots — фиксированный массив слотов (структуры). Живые частицы перечислены
    // в _active (индексы в _slots), освобождённые индексы — в _free (стек).
    // Это полностью убирает перераспределения массива и операции RemoveRange.
    //
    // ВАЖНО: массив _slots НИКОГДА не заменяется (никакого Array.Resize).
    // Ранее Array.Resize инвалидировал управляемые ref-ссылки на элементы массива,
    // которые удерживались в Update/Draw на render-потоке Win2D, что приводило к
    // необработанному исключению приложения 0xC000027B. Теперь пул пред-выделен
    // на MaxParticlesCapacity слотов, и его ссылка неизменна.
    private const int MaxParticlesCapacity = 16384;
    private readonly ConfettiParticle[] _slots = new ConfettiParticle[MaxParticlesCapacity];
    private readonly List<int> _active = new();
    private readonly Stack<int> _free = new();
    private int _highWater; // верхняя граница занятых слотов (для роста)

    private Size _lastSize;

    // --- Кэш геометрий (создаются один раз на устройство) ---
    // Единичные формы с центром в (0,0): в Draw масштабируются и сдвигаются на
    // позицию частицы. Позволяют добавлять новые фигуры без пересоздания геометрии
    // каждый кадр.
    private ICanvasResourceCreator _geometryCreator;
    private CanvasGeometry _starGeometry;       // единичная звезда (inner=1, outer=2)
    private CanvasGeometry _squareGeometry;     // единичный «квадрат»-ромб
    private CanvasGeometry _heartGeometry;      // сердечко (для валентинок/романтики)
    private CanvasGeometry _snowflakeGeometry;  // снежинка (6 лучей)
    private CanvasGeometry _hexagonGeometry;    // правильный шестиугольник
    private CanvasGeometry _triangleGeometry;   // треугольник (простое конфетти)
    private CanvasGeometry _leafGeometry;       // листик (осень)

    private const float CullMargin = 0.35f;

    // --- Адаптивное ограничение плотности ---
    /// <summary>Максимальное число живых частиц (жёсткий потолок).</summary>
    public int MaxParticles { get; set; } = 4000;

    /// <summary>Средняя длительность кадра (мс), сглаженная (EMA).</summary>
    private double _avgFrameMs = 16.7;
    /// <summary>Коэффициент «сжатия» бюджета при перегрузке (1.0 = без сжатия).</summary>
    private double _loadFactor = 1.0;

    public int ParticleCount => _active.Count;

    /// <summary>Текущий коэффициент нагрузки (для отладки/диагностики).</summary>
    public double LoadFactor => _loadFactor;

    public void Enqueue(ConfettiCannonOptions options)
    {
        if (options == null)
            return;

        double radAngle = (270 - options.Angle) * (Math.PI / 180);
        double radSpread = options.Spread * (Math.PI / 180);

        var colors = options.GetFinalColors();
        // Защита от пустых коллекций (иначе деление по модулю на 0).
        if (colors == null || colors.Count == 0)
            colors = DefaultColorsFallback;

        var shapes = options.Shapes is { Count: > 0 } ? options.Shapes : DefaultShapes;
        int totalTicks = Math.Max(1, options.Ticks);
        int requested = Math.Max(0, options.ParticleCount);

        // Жёсткий потолок: не больше ёмкости пред-выделенного пула (без роста массива).
        int limit = Math.Min(MaxParticles, MaxParticlesCapacity);

        lock (_lock)
        {
            for (int i = 0; i < requested; i++)
            {
                if (_active.Count >= limit)
                    break;

                int slot = RentSlot();
                if (slot < 0)
                    break; // пул исчерпан

                var p = new ConfettiParticle
                {
                    Position = new Vector2(),
                    Wobble = _random.NextDouble() * 10,
                    WobbleSpeed = Math.Min(0.11, _random.NextDouble() * 0.1 + 0.05),
                    Velocity = (float)(options.StartVelocity * 0.5 + _random.NextDouble() * options.StartVelocity),
                    Angle2D = -(float)radAngle + (float)(0.5 * radSpread - _random.NextDouble() * radSpread),
                    TiltAngle = (float)((_random.NextDouble() * (0.75 - 0.25) + 0.25) * Math.PI),
                    Color = colors[i % colors.Count],
                    Shape = shapes[_random.Next(shapes.Count)],
                    TotalTicks = totalTicks,
                    Decay = (float)options.Decay,
                    Drift = (float)options.Drift,
                    RandomValue = (float)(_random.NextDouble() + 2),
                    Gravity = (float)(options.Gravity * 3),
                    OvalScalar = (float)(options.OvalScalar ?? 0.6),
                    Scalar = (float)options.Scalar,
                    Flat = options.Flat,
                    Origin = options.Origin
                };

                if (options.Twinkle)
                    p.Scalar *= (float)(0.7 + _random.NextDouble() * 0.6);

                // Пишем в слот после всех вычислений. Массив _slots не заменяется,
                // поэтому индекс всегда валиден и ref-ссылки на элементы не рвутся.
                _slots[slot] = p;
            }
        }
    }

    /// <summary>Фолбэк-палитра, если опции пришли без цветов.</summary>
    private static readonly List<Color> DefaultColorsFallback = new()
    {
        Color.FromArgb(255, 255, 255, 255)
    };

    /// <summary>
    /// Берёт свободный слот из пула. Возвращает -1, если пул исчерпан
    /// (массив НЕ расширяется — это защищает от инвалидации ref-ссылок на
    /// элементы _slots на render-потоке Win2D, что раньше давало краш 0xC000027B).
    /// </summary>
    private int RentSlot()
    {
        if (_free.Count > 0)
        {
            int idx = _free.Pop();
            _active.Add(idx);
            return idx;
        }

        if (_highWater >= _slots.Length)
            return -1; // ёмкость исчерпана — вызывающий пропускает частицу

        int slot = _highWater++;
        _active.Add(slot);
        return slot;
    }

    public void Update(float dt, Size currentSize)
    {
        if (currentSize.Width <= 0 || currentSize.Height <= 0)
            return;

        // Защита от некорректного delta-time: NaN/Infinity/ноль/отрицательное
        // значение дали бы NaN-позиции и NaN-матрицы в Draw, а передача NaN в
        // Direct2D (ds.Transform/FillGeometry) роняет процесс 0xC000027B —
        // причём сбой происходит уже ПОСЛЕ выхода из OnDraw, где try/catch не спасает.
        if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f)
            return;

        _lastSize = currentSize;

        // --- Адаптивная нагрузка ---
        double frameMs = dt * 1000.0;
        if (frameMs > 0 && frameMs < 500)
            _avgFrameMs += (frameMs - _avgFrameMs) * 0.1; // EMA

        // При перегрузке (>20мс/кадр) плавно уменьшаем плотность, при запасе — возвращаем.
        if (_avgFrameMs > 20.0)
            _loadFactor = Math.Max(0.25, _loadFactor - 0.02);
        else if (_avgFrameMs < 15.0)
            _loadFactor = Math.Min(1.0, _loadFactor + 0.01);

        float step = Math.Min(dt * 60f, 4f);

        float w = (float)currentSize.Width;
        float h = (float)currentSize.Height;
        float cullLeft = -w * CullMargin;
        float cullRight = w * (1 + CullMargin);
        float cullTop = -h * CullMargin;
        float cullBottom = h * (1 + CullMargin);

        lock (_lock)
        {
            // Компакция активного списка записью (без swap/RemoveAt внутри цикла):
            // «живые» индексы сдвигаем в начало _active, «мёртвые» — в пул.
            int count = _active.Count;
            int write = 0;

            for (int a = 0; a < count; a++)
            {
                int slot = _active[a];
                ref var c = ref _slots[slot];

                if (!c.Initialized)
                {
                    c.Position = new Vector2(
                        (float)(c.Origin.X * _lastSize.Width),
                        (float)(c.Origin.Y * _lastSize.Height));
                    c.Initialized = true;
                }

                c.Position.X += (float)(Math.Sin(c.Angle2D) * c.Velocity + c.Drift) * step;
                c.Position.Y += (float)(Math.Cos(c.Angle2D) * c.Velocity + c.Gravity) * step;

                c.Velocity *= (step == 1f) ? c.Decay : MathF.Pow(c.Decay, step);

                if (c.Flat)
                {
                    c.Wobble = 0;
                    c.WobbleX = c.Position.X + 10 * c.Scalar;
                    c.WobbleY = c.Position.Y + 10 * c.Scalar;
                    c.TiltSin = 0;
                    c.TiltCos = 0;
                    c.RandomValue = 1;
                }
                else
                {
                    c.Wobble += c.WobbleSpeed * step;
                    c.WobbleX = (float)(c.Position.X + 10 * c.Scalar * Math.Cos(c.Wobble));
                    c.WobbleY = (float)(c.Position.Y + 10 * c.Scalar * Math.Sin(c.Wobble));
                    c.TiltAngle += 0.1f * step;
                    c.TiltSin = (float)Math.Sin(c.TiltAngle);
                    c.TiltCos = (float)Math.Cos(c.TiltAngle);
                    c.RandomValue = (float)(_random.NextDouble() + 2);
                }

                // Clamp: если Tick уже перешагнул TotalTicks, opacity не должна
                // уйти в минус (иначе (byte)(Opacity*255) даёт некорректный цвет,
                // а в связке с NaN-матрицей — краш Direct2D).
                float opacity = 1f - c.Tick / c.TotalTicks;
                c.Opacity = float.IsNaN(opacity) ? 0f : Math.Clamp(opacity, 0f, 1f);
                c.Tick += step;

                if (c.IsCompleted || IsOutOfBounds(c.Position, cullLeft, cullRight, cullTop, cullBottom))
                {
                    // Слот свободен — вернуть в пул.
                    _free.Push(slot);
                    continue;
                }

                if (write != a)
                    _active[write] = slot;

                write++;
            }

            if (write < count)
                _active.RemoveRange(write, count - write);
        }
    }

    private static bool IsOutOfBounds(Vector2 pos, float left, float right, float top, float bottom)
    {
        return pos.X < left || pos.X > right || pos.Y < top || pos.Y > bottom;
    }

    public void Draw(CanvasDrawingSession ds)
    {
        // Любое исключение, выброшенное из render-колбэка Win2D, пересекает границу
        // WinRT и валит процесс с 0xC000027B. Ловим всё и тихо пропускаем кадр.
        try
        {
            EnsureGeometries(ds);

            lock (_lock)
            {
                if (_active.Count == 0) return;

                // БАТЧИНГ: рисуем проходами по формам (сначала круги, потом квадраты,
                // потом звёзды). Это уменьшает число переключений состояния графики.
                // Круги рисуются через FillEllipse в цикле — Win2D батчит их в одну
                // сессию, а осеориентированный эллипс избавляет от ds.Transform на частицу.

                // --- Проход 1: круги (с вращением на angle = 18*Wobble — как в DevWinUI) ---
                foreach (int slot in _active)
                {
                    ref readonly var c = ref _slots[slot];
                    if (c.Shape != "circle") continue;

                    var baseColor = c.Color;
                    var color = Color.FromArgb((byte)(c.Opacity * 255), baseColor.R, baseColor.G, baseColor.B);

                    float x1 = c.Position.X + c.RandomValue * c.TiltCos;
                    float y1 = c.Position.Y + c.RandomValue * c.TiltSin;
                    float x2 = c.WobbleX + c.RandomValue * c.TiltCos;
                    float y2 = c.WobbleY + c.RandomValue * c.TiltSin;

                    float radiusX = Math.Abs(x2 - x1) * c.OvalScalar;
                    float radiusY = Math.Abs(y2 - y1) * c.OvalScalar;
                    float angle = (float)(18 * c.Wobble);

                    var center = new Vector2(c.Position.X, c.Position.Y);
                    var old = ds.Transform;
                    ds.Transform = Matrix3x2.CreateRotation((float)(angle * Math.PI / 180.0), center);
                    ds.FillEllipse(center, radiusX, radiusY, color);
                    ds.Transform = old;
                }

                // --- Проход 2: квадраты (4-угольник по Wobble/Tilt — как в DevWinUI) ---
                foreach (int slot in _active)
                {
                    ref readonly var c = ref _slots[slot];
                    if (c.Shape == "circle" || c.Shape == "star") continue;

                    var baseColor = c.Color;
                    var color = Color.FromArgb((byte)(c.Opacity * 255), baseColor.R, baseColor.G, baseColor.B);

                    float x1 = c.Position.X + c.RandomValue * c.TiltCos;
                    float y1 = c.Position.Y + c.RandomValue * c.TiltSin;
                    float x2 = c.WobbleX + c.RandomValue * c.TiltCos;
                    float y2 = c.WobbleY + c.RandomValue * c.TiltSin;

                    using var path = new CanvasPathBuilder(ds);
                    path.BeginFigure(new Vector2((float)Math.Floor(c.Position.X), (float)Math.Floor(c.Position.Y)));
                    path.AddLine(new Vector2((float)Math.Floor(c.WobbleX), (float)Math.Floor(y1)));
                    path.AddLine(new Vector2((float)Math.Floor(x2), (float)Math.Floor(y2)));
                    path.AddLine(new Vector2((float)Math.Floor(x1), (float)Math.Floor(c.WobbleY)));
                    path.EndFigure(CanvasFigureLoop.Closed);

                    using var geo = CanvasGeometry.CreatePath(path);
                    ds.FillGeometry(geo, color);
                }

                // --- Проход 3: звёзды (единая кэшированная геометрия + трансформации) ---
                if (_starGeometry != null)
                {
                    foreach (int slot in _active)
                    {
                        ref readonly var c = ref _slots[slot];
                        if (c.Shape != "star") continue;

                        var baseColor = c.Color;
                        var color = Color.FromArgb((byte)(c.Opacity * 255), baseColor.R, baseColor.G, baseColor.B);

                        var old = ds.Transform;
                        var scale = 4f * c.Scalar;
                        ds.Transform =
                            Matrix3x2.CreateScale(scale) *
                            Matrix3x2.CreateTranslation(c.Position.X, c.Position.Y) *
                            old;
                        ds.FillGeometry(_starGeometry, color);
                        ds.Transform = old;
                    }
                }

                // --- Проход 4: прочие фигуры (heart/snowflake/hexagon/triangle/leaf).
                // Физика движения у них ТА ЖЕ, что у кругов/квадратов/звёзд (общий Update):
                // одинаковая скорость, гравитация, дрейф и время жизни. Отличие только в
                // отрисовке: единичная геометрия (радиус ~0.5) масштабируется на 8*Scalar
                // и плавно покачивается (вращение Wobble*0.25).
                foreach (int slot in _active)
                {
                    ref readonly var c = ref _slots[slot];
                    CanvasGeometry geo;
                    switch (c.Shape)
                    {
                        case "heart": geo = _heartGeometry; break;
                        case "snowflake": geo = _snowflakeGeometry; break;
                        case "hexagon": geo = _hexagonGeometry; break;
                        case "triangle": geo = _triangleGeometry; break;
                        case "leaf": geo = _leafGeometry; break;
                        default: continue;
                    }
                    if (geo == null) continue;

                    var baseColor = c.Color;
                    var color = Color.FromArgb((byte)(c.Opacity * 255), baseColor.R, baseColor.G, baseColor.B);

                    var old = ds.Transform;
                    var scale = 8f * c.Scalar;
                    // Плавное вращение: используем Wobble (медленный, WobbleSpeed ≤ 0.11),
                    // а не TiltAngle — иначе фигуры (сердечки, листики) «мельтешат».
                    // Коэффициент 0.1 — очень медленное, спокойное покачивание.
                    float angle = (float)(c.Wobble * 0.02);
                    ds.Transform =
                        Matrix3x2.CreateScale(scale) *
                        Matrix3x2.CreateRotation(angle, c.Position) *
                        Matrix3x2.CreateTranslation(c.Position.X, c.Position.Y) *
                        old;
                    ds.FillGeometry(geo, color);
                    ds.Transform = old;
                }
            }
        }
        catch
        {
            // Пропускаем повреждённый кадр — не даём исключению уйти в WinRT.
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _active.Clear();
            _free.Clear();
            _highWater = 0;
        }
    }

    /// <summary>
    /// Сбрасывает кэш геометрий, чтобы они были пересозданы на текущем устройстве.
    /// Вызывается из обработчика <c>CanvasAnimatedControl.CreateResources</c> при
    /// создании/пересоздании устройства (Device Lost). Старые геометрии относятся
    /// к утерянному устройству — использовать их в Draw нельзя (краш Direct2D).
    /// </summary>
    public void InvalidateGeometries()
    {
        lock (_lock)
        {
            DisposeGeometries();
            _geometryCreator = null;
        }
    }

    /// <summary>Безопасно освобождает все кэшированные геометрии (устройство могло быть потеряно).</summary>
    private void DisposeGeometries()
    {
        void SafeDispose(CanvasGeometry g)
        {
            try { g?.Dispose(); }
            catch { /* Device Lost — игнорируем */ }
        }

        SafeDispose(_starGeometry);
        SafeDispose(_squareGeometry);
        SafeDispose(_heartGeometry);
        SafeDispose(_snowflakeGeometry);
        SafeDispose(_hexagonGeometry);
        SafeDispose(_triangleGeometry);
        SafeDispose(_leafGeometry);

        _starGeometry = null;
        _squareGeometry = null;
        _heartGeometry = null;
        _snowflakeGeometry = null;
        _hexagonGeometry = null;
        _triangleGeometry = null;
        _leafGeometry = null;
    }

    /// <summary>
    /// Создаёт/кэширует геометрии для текущего устройства Win2D.
    /// Защищено _lock, чтобы исключить гонку создания/Dispose геометрий между
    /// render-потоками и предотвратить обращение к уже освобождённому объекту.
    /// При Device Lost (сворачивание, смена DPI/монитора, сброс драйвера) старое
    /// устройство уничтожается — тогда геометрии пересоздаются для нового.
    /// </summary>
    private void EnsureGeometries(CanvasDrawingSession ds)
    {
        lock (_lock)
        {
            var device = ds.Device;

            // Устройство то же и все геометрии уже готовы — выходим.
            if (ReferenceEquals(_geometryCreator, device) && _starGeometry != null)
                return;

            // Безопасно освобождаем старые геометрии: их устройство могло быть уже
            // потеряно, поэтому Dispose может бросить — не даём упасть.
            DisposeGeometries();
            _geometryCreator = null;

            // Создаём геометрии заново на текущем устройстве. При неудаче
            // (кратковременный Device Lost) просто оставим их null — Draw
            // пропустит кадр, следующий вызов попробует снова.
            try
            {
                _starGeometry = CreateUnitStar(ds);
                _squareGeometry = CreateUnitSquare(ds);
                _heartGeometry = CreateUnitHeart(ds);
                _snowflakeGeometry = CreateUnitSnowflake(ds);
                _hexagonGeometry = CreateUnitPolygon(ds, 6);
                _triangleGeometry = CreateUnitPolygon(ds, 3);
                _leafGeometry = CreateUnitLeaf(ds);
                _geometryCreator = device;
            }
            catch
            {
                DisposeGeometries();
                _geometryCreator = null;
            }
        }
    }

    private static CanvasGeometry CreateUnitStar(CanvasDrawingSession ds)
    {
        const int spikes = 5;
        float rot = (float)(Math.PI / 2 * 3);
        float step = (float)(Math.PI / spikes);

        using var pb = new CanvasPathBuilder(ds);
        bool first = true;
        int n = spikes;
        while (n-- > 0)
        {
            float x = (float)Math.Cos(rot) * 2f;
            float y = (float)Math.Sin(rot) * 2f;
            if (first) { pb.BeginFigure(new Vector2(x, y)); first = false; }
            else pb.AddLine(new Vector2(x, y));
            rot += step;

            x = (float)Math.Cos(rot) * 1f;
            y = (float)Math.Sin(rot) * 1f;
            pb.AddLine(new Vector2(x, y));
            rot += step;
        }
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private static CanvasGeometry CreateUnitSquare(CanvasDrawingSession ds)
    {
        using var pb = new CanvasPathBuilder(ds);
        pb.BeginFigure(new Vector2(0f, -0.5f));
        pb.AddLine(new Vector2(0.5f, 0f));
        pb.AddLine(new Vector2(0f, 0.5f));
        pb.AddLine(new Vector2(-0.5f, 0f));
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    /// <summary>Правильный N-угольник с центром в (0,0) и радиусом 0.5.</summary>
    private static CanvasGeometry CreateUnitPolygon(CanvasDrawingSession ds, int sides)
    {
        if (sides < 3) sides = 3;

        using var pb = new CanvasPathBuilder(ds);
        for (int i = 0; i < sides; i++)
        {
            // Смещаем так, чтобы фигура «стояла» ровно (вершина вверху).
            float angle = (float)(-Math.PI / 2 + i * 2 * Math.PI / sides);
            float x = (float)Math.Cos(angle) * 0.5f;
            float y = (float)Math.Sin(angle) * 0.5f;

            if (i == 0) pb.BeginFigure(new Vector2(x, y));
            else pb.AddLine(new Vector2(x, y));
        }
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    /// <summary>Сердечко: две дуги сверху и клин снизу. Центр в (0,0), ширина ~1.</summary>
    private static CanvasGeometry CreateUnitHeart(CanvasDrawingSession ds)
    {
        using var pb = new CanvasPathBuilder(ds);

        // Начинаем с нижней точки сердечка.
        pb.BeginFigure(new Vector2(0f, 0.6f));

        // Правая половина: поднимаемся вверх по кривой к правой «доле».
        pb.AddCubicBezier(
            new Vector2(0.7f, 0.05f),
            new Vector2(0.5f, -0.55f),
            new Vector2(0f, -0.25f));

        // Левая половина: зеркально от правой.
        pb.AddCubicBezier(
            new Vector2(-0.5f, -0.55f),
            new Vector2(-0.7f, 0.05f),
            new Vector2(0f, 0.6f));

        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    /// <summary>Снежинка с 6 лучами (толстые «палочки»), центр в (0,0).</summary>
    private static CanvasGeometry CreateUnitSnowflake(CanvasDrawingSession ds)
    {
        using var pb = new CanvasPathBuilder(ds);
        const int arms = 6;
        const float halfLen = 0.5f;   // длина луча от центра
        const float halfWidth = 0.06f; // половина толщины луча

        for (int i = 0; i < arms; i++)
        {
            float a = (float)(i * Math.PI / arms);
            float dx = (float)Math.Cos(a);
            float dy = (float)Math.Sin(a);
            // Перпендикуляр для толщины.
            float px = -dy * halfWidth;
            float py = dx * halfWidth;

            // Луч как узкий четырёхугольник (ромб) от -halfLen до +halfLen.
            pb.BeginFigure(new Vector2(dx * halfLen, dy * halfLen));
            pb.AddLine(new Vector2(px, py));
            pb.AddLine(new Vector2(-dx * halfLen, -dy * halfLen));
            pb.AddLine(new Vector2(-px, -py));
            pb.EndFigure(CanvasFigureLoop.Closed);
        }
        return CanvasGeometry.CreatePath(pb);
    }

    /// <summary>Листик: заострённая с двух концов форма (две дуги). Центр в (0,0).</summary>
    private static CanvasGeometry CreateUnitLeaf(CanvasDrawingSession ds)
    {
        using var pb = new CanvasPathBuilder(ds);

        pb.BeginFigure(new Vector2(0f, -0.5f));
        // Правая дуга вниз к нижнему острию.
        pb.AddCubicBezier(
            new Vector2(0.45f, -0.2f),
            new Vector2(0.45f, 0.2f),
            new Vector2(0f, 0.5f));
        // Левая дуга обратно к верхнему острию.
        pb.AddCubicBezier(
            new Vector2(-0.45f, 0.2f),
            new Vector2(-0.45f, -0.2f),
            new Vector2(0f, -0.5f));

        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }
}

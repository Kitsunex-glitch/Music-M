using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.Confetti;

/// <summary>
/// Контрол конфетти/снега. Перенесено из DevWinUI (ConfettiCannon), но переведено
/// с <c>CanvasAnimatedControl</c> на <c>CanvasControl</c>.
///
/// ПОЧЕМУ ЭТО КРИТИЧНО:
/// <para>
/// <c>CanvasAnimatedControl</c> крутит собственный фоновый render-поток Win2D.
/// Колбэки <c>Update</c>/<c>Draw</c> выполняются НЕ на UI-потоке, и любое
/// взаимодействие с контролом (Paused/Size/RemoveFromVisualTree/Device) при
/// выгрузке/пересоздании даёт нативное исключение (0xC000027B), а необработанное
/// исключение в этом потоке приводит к Fail Fast в combase.dll (0xC0000602).
/// <c>CanvasControl</c> прозрачен и не имеет своего цикла: кадры двигает
/// <see cref="CompositionTarget.Rendering"/> на UI-потоке, а перерисовка
/// запрашивается через <c>Invalidate()</c> — как в BetterLyric.
/// </para>
///
/// ВАЖНО про Fail Fast: любое исключение внутри <c>DispatcherQueue.TryEnqueue</c>
/// или <c>DispatcherTimer.Tick</c> не ловится и валит процесс через combase.dll.
/// Поэтому ВСЕ такие лямбды и подписчики событий обёрнуты в try/catch.
/// </summary>
[TemplatePart(Name = PART_Canvas, Type = typeof(CanvasControl))]
public partial class ConfettiCannon : Control
{
    private const string PART_Canvas = "PART_Canvas";
    private CanvasControl _canvas;
    private readonly ConfettiEngine _engine = new();

    // Кэш UI-потоковых данных.
    private DispatcherQueue _dispatcherQueue;
    private Size _canvasSize;

    // Флаг выгрузки: после Unloaded колбэки/цикл не должны ничего делать.
    private bool _isUnloaded = true;

    // Кадровый цикл (CompositionTarget.Rendering) — на UI-потоке.
    private bool _isRenderLoopRunning;
    private long _lastFrameTimestamp;
    private readonly Stopwatch _renderClock = new();

    // Активные таймеры пресетов (FireSnow/FireFireworks/FireSchoolPride/FireStars).
    private readonly List<DispatcherTimer> _activeTimers = new();

    public event EventHandler AnimationStarted;
    public event EventHandler AnimationCompleted;
    private bool _isAnimating;

    public ConfettiCannon()
    {
        DefaultStyleKey = typeof(ConfettiCannon);
    }

    public bool IsFixedTimeStep
    {
        get { return (bool)GetValue(IsFixedTimeStepProperty); }
        set { SetValue(IsFixedTimeStepProperty, value); }
    }

    // Оставлено для совместимости с разметкой/DevWinUI API. CanvasControl не имеет
    // фиксированного шага, поэтому свойство больше ни на что не влияет.
    public static readonly DependencyProperty IsFixedTimeStepProperty =
        DependencyProperty.Register(nameof(IsFixedTimeStep), typeof(bool), typeof(ConfettiCannon), new PropertyMetadata(true));

    public Color ClearColor
    {
        get { return (Color)GetValue(ClearColorProperty); }
        set { SetValue(ClearColorProperty, value); }
    }

    public static readonly DependencyProperty ClearColorProperty =
        DependencyProperty.Register(nameof(ClearColor), typeof(Color), typeof(ConfettiCannon), new PropertyMetadata(Colors.Transparent, OnClearColorChanged));

    private static void OnClearColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (ConfettiCannon)d;
        if (ctl != null && ctl._canvas != null)
        {
            try { ctl._canvas.ClearColor = (Color)e.NewValue; }
            catch { /* канвас уже невалиден */ }
        }
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _dispatcherQueue = DispatcherQueue;

        if (_canvas != null)
        {
            _canvas.Draw -= OnDraw;
            _canvas.SizeChanged -= OnCanvasSizeChanged;
            _canvas.CreateResources -= OnCreateResources;
        }

        _canvas = GetTemplateChild(PART_Canvas) as CanvasControl;

        if (_canvas == null)
            return;

        _isUnloaded = false;
        _canvas.ClearColor = ClearColor;
        // CanvasControl — не Control, поэтому IsHitTestVisible из стиля контрола
        // на него не распространяется автоматически: задаём программно, чтобы
        // оверлей конфетти не перехватывал ввод.
        _canvas.IsHitTestVisible = IsHitTestVisible;
        _canvasSize = new Size(_canvas.ActualWidth, _canvas.ActualHeight);

        _canvas.SizeChanged += OnCanvasSizeChanged;
        _canvas.CreateResources += OnCreateResources;
        _canvas.Draw += OnDraw;

        Loaded -= OnLoaded;
        Loaded += OnLoaded;

        Unloaded -= OnUnloaded;
        Unloaded += OnUnloaded;
    }

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _canvasSize = e.NewSize;
    }

    /// <summary>
    /// Win2D вызывает CreateResources при создании и ПЕРЕсоздании устройства
    /// (Device Lost). Сбрасываем кэш геометрий, чтобы движок пересоздал их на
    /// новом устройстве.
    /// </summary>
    private void OnCreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args)
    {
        try { _engine.InvalidateGeometries(); }
        catch { /* игнорируем */ }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _isUnloaded = false;
        _dispatcherQueue ??= DispatcherQueue;

        StartRenderLoop();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isUnloaded = true;

        StopRenderLoop();

        // Останавливаем все таймеры пресетов.
        foreach (var timer in _activeTimers)
        {
            try { timer.Stop(); }
            catch { /* игнорируем */ }
        }
        _activeTimers.Clear();

        if (_canvas != null)
        {
            try
            {
                _canvas.Draw -= OnDraw;
                _canvas.SizeChanged -= OnCanvasSizeChanged;
                _canvas.CreateResources -= OnCreateResources;
            }
            catch { /* игнорируем */ }
        }
    }

    /// <summary>Запускает кадровый цикл на UI-потоке через CompositionTarget.Rendering.</summary>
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

    /// <summary>
    /// Кадр цикла (UI-поток). Обновляем движок и просим CanvasControl перерисоваться.
    /// Всё под защитой: исключение здесь не должно уйти в XAML/combase (Fail Fast).
    /// </summary>
    // Ограничение частоты обновления ~60 fps: раньше CanvasAnimatedControl
    // (IsFixedTimeStep=true) вызывал Update ровно 60 раз/с. CompositionTarget.Rendering
    // на 120+ Гц мониторах тикает чаще, из-за чего эмиссия/анимация шли бы быстрее и
    // крупных снежинок (BigFlakes) выпадало больше. Троттлинг возвращает прежний темп.
    private const double TargetFrameSeconds = 1.0 / 60.0;
    private double _frameAccumulator;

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

            // Защита от скачков после паузы/подвисания.
            if (deltaSeconds > 0.1) deltaSeconds = 0.1;
            if (double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds) || deltaSeconds <= 0)
                deltaSeconds = TargetFrameSeconds;

            // Троттлинг до ~60 fps: копим время и обновляем не чаще, чем раз в кадр.
            _frameAccumulator += deltaSeconds;
            if (_frameAccumulator < TargetFrameSeconds)
                return;
            double stepSeconds = _frameAccumulator;
            _frameAccumulator = 0;

            bool hasParticles = _engine.ParticleCount > 0;

            if (hasParticles)
            {
                _engine.Update((float)stepSeconds, _canvasSize);

                // Обновляем состояние анимации (на UI-потоке — TryEnqueue не нужен).
                int count = _engine.ParticleCount;
                if (!_isAnimating && count > 0)
                {
                    _isAnimating = true;
                    RaiseAnimationStarted();
                }
                else if (_isAnimating && count == 0)
                {
                    _isAnimating = false;
                    RaiseAnimationCompleted();
                }

                _canvas.Invalidate();
            }
            else if (_isAnimating)
            {
                // Частицы закончились между кадрами.
                _isAnimating = false;
                RaiseAnimationCompleted();
                _canvas.Invalidate();
            }
        }
        catch
        {
            // Кадр повреждён — пропускаем, не даём исключению уйти в combase.
        }
    }

    private void RaiseAnimationStarted()
    {
        try { AnimationStarted?.Invoke(this, EventArgs.Empty); }
        catch (Exception ex) { Debug.WriteLine($"[ConfettiCannon] AnimationStarted: {ex}"); }
    }

    private void RaiseAnimationCompleted()
    {
        try { AnimationCompleted?.Invoke(this, EventArgs.Empty); }
        catch (Exception ex) { Debug.WriteLine($"[ConfettiCannon] AnimationCompleted: {ex}"); }
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_isUnloaded)
            return;

        try
        {
            _engine.Draw(args.DrawingSession);
        }
        catch
        {
            // Пропускаем повреждённый кадр.
        }
    }

    /// <summary>
    /// Текущий коэффициент нагрузки движка (1.0 = норма). Используется внешним
    /// эмиттером для адаптивного снижения плотности частиц при перегрузке.
    /// </summary>
    public double LoadFactor => _engine.LoadFactor;

    /// <summary>Жёсткий потолок числа живых частиц.</summary>
    public int MaxParticles
    {
        get => _engine.MaxParticles;
        set => _engine.MaxParticles = value;
    }

    public void Fire()
    {
        Fire(new ConfettiCannonOptions());
    }

    public void Fire(ConfettiCannonOptions options)
    {
        _engine.Enqueue(options);
    }

    public void FireBasic()
    {
        Fire(new ConfettiCannonOptions
        {
            ParticleCount = 100,
            Spread = 70,
            Origin = new Windows.Foundation.Point(0.5, 0.6)
        });
    }

    public void FireRandomDirection()
    {
        var random = new Random();
        Fire(new ConfettiCannonOptions
        {
            Angle = random.Next(55, 125),
            Spread = random.Next(50, 70),
            ParticleCount = random.Next(50, 100),
            Origin = new Windows.Foundation.Point(0.5, 0.6)
        });
    }

    public void FireRealistic()
    {
        const int count = 200;

        Fire(0.25, new ConfettiCannonOptions { Spread = 26, StartVelocity = 55 });
        Fire(0.2, new ConfettiCannonOptions { Spread = 60 });
        Fire(0.35, new ConfettiCannonOptions { Spread = 100, Decay = 0.91, Scalar = 0.8 });
        Fire(0.1, new ConfettiCannonOptions { Spread = 120, StartVelocity = 25, Decay = 0.92, Scalar = 1.2 });
        Fire(0.1, new ConfettiCannonOptions { Spread = 120, StartVelocity = 45 });

        void Fire(double particleRatio, ConfettiCannonOptions options)
        {
            options.ParticleCount = (int)Math.Floor(count * particleRatio);
            this.Fire(options);
        }
    }

    public void FireFireworks()
    {
        const int duration = 15 * 1000;
        var random = new Random();
        var animationEnd = DateTime.UtcNow + TimeSpan.FromMilliseconds(duration);
        var timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        timer.Tick += (_, __) =>
        {
            try
            {
                double timeLeft = (animationEnd - DateTime.UtcNow).TotalMilliseconds;

                if (timeLeft <= 0)
                {
                    StopTimer(timer);
                    return;
                }

                var particleCount = (int)(50 * (timeLeft / duration));
                Fire(new ConfettiCannonOptions
                {
                    StartVelocity = 30,
                    Spread = 360,
                    Ticks = 60,
                    ParticleCount = particleCount,
                    Origin = new Windows.Foundation.Point(RandomInRange(0.1, 0.3), random.NextDouble() - 0.2)
                });
                Fire(new ConfettiCannonOptions
                {
                    StartVelocity = 30,
                    Spread = 360,
                    Ticks = 60,
                    ParticleCount = particleCount,
                    Origin = new Windows.Foundation.Point(RandomInRange(0.7, 0.9), random.NextDouble() - 0.2)
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ConfettiCannon] FireFireworks tick: {ex}");
                StopTimer(timer);
            }
        };
        TrackAndStart(timer);
    }

    public void FireStars()
    {
        var colors = new List<Color>
        {
            ColorHelper.GetColorFromHex("#FFE400"),
            ColorHelper.GetColorFromHex("#FFBD00"),
            ColorHelper.GetColorFromHex("#E89400"),
            ColorHelper.GetColorFromHex("#FFCA6C"),
            ColorHelper.GetColorFromHex("#FDFFB8")
        };

        void Shoot()
        {
            Fire(new ConfettiCannonOptions
            {
                Spread = 360,
                Ticks = 50,
                Gravity = 0,
                Decay = 0.94,
                StartVelocity = 30,
                Colors = colors,
                ParticleCount = 40,
                Scalar = 1.2,
                Shapes = new() { "star" }
            });
            Fire(new ConfettiCannonOptions
            {
                Spread = 360,
                Ticks = 50,
                Gravity = 0,
                Decay = 0.94,
                StartVelocity = 30,
                Colors = colors,
                ParticleCount = 10,
                Scalar = 0.75,
                Shapes = new() { "circle" }
            });
        }

        SetTimeout(Shoot, 0);
        SetTimeout(Shoot, 100);
        SetTimeout(Shoot, 200);
    }

    public void FireSnow()
    {
        const int duration = 15 * 1000;

        var random = new Random();
        DateTime animationEnd = DateTime.UtcNow + TimeSpan.FromMilliseconds(duration);
        double skew = 1;
        var colors = new List<Color> { ColorHelper.GetColorFromHex("#ffffff") };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, __) =>
        {
            try
            {
                double timeLeft = (animationEnd - DateTime.UtcNow).TotalMilliseconds;

                if (timeLeft <= 0)
                {
                    StopTimer(timer);
                    return;
                }

                int ticks = (int)Math.Max(200, 500 * (timeLeft / duration));
                skew = Math.Max(0.8, skew - 0.001);

                Fire(new ConfettiCannonOptions
                {
                    ParticleCount = 1,
                    StartVelocity = 0,
                    Ticks = ticks,
                    Origin = new Windows.Foundation.Point(random.NextDouble(), random.NextDouble() * skew - 0.2),
                    Colors = colors,
                    Shapes = new() { "circle" },
                    Gravity = RandomInRange(0.4, 0.6),
                    Scalar = RandomInRange(0.4, 1),
                    Drift = RandomInRange(-0.4, 0.4),
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ConfettiCannon] FireSnow tick: {ex}");
                StopTimer(timer);
            }
        };
        TrackAndStart(timer);
    }

    public void FireSchoolPride()
    {
        const int duration = 15 * 1000;

        DateTime animationEnd = DateTime.UtcNow + TimeSpan.FromMilliseconds(duration);
        var colors = new List<Color> { ColorHelper.GetColorFromHex("#bb0000"), ColorHelper.GetColorFromHex("#ffffff") };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, __) =>
        {
            try
            {
                double timeLeft = (animationEnd - DateTime.UtcNow).TotalMilliseconds;
                if (timeLeft <= 0)
                {
                    StopTimer(timer);
                    return;
                }

                Fire(new ConfettiCannonOptions
                {
                    ParticleCount = 2,
                    Angle = 60,
                    Spread = 55,
                    Origin = new Windows.Foundation.Point(0, 0.5),
                    Colors = colors,
                });
                Fire(new ConfettiCannonOptions
                {
                    ParticleCount = 2,
                    Angle = 120,
                    Spread = 55,
                    Origin = new Windows.Foundation.Point(1, 0.5),
                    Colors = colors,
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ConfettiCannon] FireSchoolPride tick: {ex}");
                StopTimer(timer);
            }
        };
        TrackAndStart(timer);
    }

    /// <summary>Немедленно удаляет все частицы (для остановки снега).</summary>
    public void ClearParticles()
    {
        _engine.Clear();
    }

    private double RandomInRange(double min, double max)
    {
        return Random.Shared.NextDouble() * (max - min) + min;
    }

    /// <summary>Регистрирует таймер в списке активных и запускает его.</summary>
    private void TrackAndStart(DispatcherTimer timer)
    {
        if (_isUnloaded)
            return;

        _activeTimers.Add(timer);
        try { timer.Start(); }
        catch { _activeTimers.Remove(timer); }
    }

    /// <summary>Останавливает таймер и убирает его из списка активных.</summary>
    private void StopTimer(DispatcherTimer timer)
    {
        try { timer.Stop(); }
        catch { /* игнорируем */ }
        _activeTimers.Remove(timer);
    }

    private void SetTimeout(Action action, int delayMilliseconds)
    {
        if (_isUnloaded)
            return;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delayMilliseconds) };
        timer.Tick += (_, __) =>
        {
            StopTimer(timer);
            if (_isUnloaded)
                return;
            try { action(); }
            catch (Exception ex) { Debug.WriteLine($"[ConfettiCannon] SetTimeout: {ex}"); }
        };
        _activeTimers.Add(timer);
        try { timer.Start(); }
        catch { _activeTimers.Remove(timer); }
    }
}

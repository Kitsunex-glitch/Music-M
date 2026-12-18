using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using VK_UI3.Confetti;
using VK_UI3.DB;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.Services
{
    public sealed class ConfettiService
    {
        private readonly ConfettiCannon _confettiCannon;
        private DispatcherTimer _continuousTimer;
        private readonly Random _random = new();

        // --- Состояние снега ---
        /// <summary>Идёт ли сейчас бесконечный режим снега.</summary>
        private bool _snowRunning;
        /// <summary>Последнее время кадра (для расчёта delta-time).</summary>
        private TimeSpan _lastSnowFrame;
        /// <summary>Дробный «бюджет» частиц, накопленный между кадрами.</summary>
        /// <remarks>
        /// Эмиссия снега идёт плавно и равномерно: за кадр выпускается не целое число
        /// частиц, а накапливается дробное. Так снег не «падает горстями», а сыпется
        /// ровным потоком независимо от частоты кадров.
        /// </remarks>
        private double _particleBudget;
        /// <summary>Кэш параметров снега из настроек (перечитывается только при старте/обновлении).</summary>
        private SnowConfig _snowConfig = SnowConfig.Default;

        // --- Состояние «ветра» для режима переменчивого снега ---
        /// <summary>Текущая сила/направление ветра (плавно приближается к цели).</summary>
        private double _windCurrent;
        /// <summary>Целевое значение ветра, к которому плавно идём.</summary>
        private double _windTarget;
        /// <summary>Наклон траектории, также плавно меняется.</summary>
        private double _windAngleCurrent;
        private double _windAngleTarget;
        /// <summary>Осталось «тиков» до выбора нового случайного ветра.</summary>
        private int _windTicksLeft;
        /// <summary>Осталось «тиков» до окончания случайного порыва.</summary>
        private int _gustTicksLeft;
        /// <summary>Сила текущего порыва.</summary>
        private double _gustStrength;

        /// <summary>Бесконечный режим снега сейчас запущен.</summary>
        public bool IsSnowContinuousRunning => _snowRunning;

        public ConfettiService(ConfettiCannon confettiCannon)
        {
            _confettiCannon = confettiCannon ?? throw new ArgumentNullException(nameof(confettiCannon));
        }

        public void Initialize()
        {
            var enabledSetting = SettingsTable.GetSetting("confettiEnabled");

            if (enabledSetting != null && enabledSetting.settingValue == "1")
            {
                // Небольшая задержка, чтобы ConfettiCannon успел инициализироваться (OnApplyTemplate)
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    StartContinuousMode();
                };
                timer.Start();
            }
        }

        public void StartContinuousMode()
        {
            StopContinuousMode();

            int intervalSeconds = GetIntSetting("confettiContinuousInterval", 8);
            if (intervalSeconds < 1) intervalSeconds = 1;

            _continuousTimer = new DispatcherTimer();
            _continuousTimer.Interval = TimeSpan.FromSeconds(intervalSeconds);
            _continuousTimer.Tick += (s, e) =>
            {
                FireConfetti();
            };
            _continuousTimer.Start();
        }

        public void StopContinuousMode()
        {
            if (_continuousTimer != null)
            {
                _continuousTimer.Stop();
                _continuousTimer = null;
            }
        }

        #region Непрерывный снег (FireSnow)

        /// <summary>
        /// Цвета для режима «разноцветного снега» (радуга). Используются,
        /// когда включена настройка snowflakesUseRainbowColors.
        /// </summary>
        private static readonly Color[] SnowRainbowColors = new Color[]
        {
            Color.FromArgb(255, 255, 0, 0),      // Красный
            Color.FromArgb(255, 255, 165, 0),    // Оранжевый
            Color.FromArgb(255, 255, 255, 0),    // Желтый
            Color.FromArgb(255, 0, 128, 0),      // Зеленый
            Color.FromArgb(255, 0, 191, 255),    // Голубой
            Color.FromArgb(255, 0, 0, 255),      // Синий
            Color.FromArgb(255, 128, 0, 128),    // Фиолетовый
            Color.FromArgb(255, 255, 192, 203),  // Розовый
            Color.FromArgb(255, 0, 255, 255),    // Бирюзовый
            Color.FromArgb(255, 255, 215, 0),    // Золотой
            Color.FromArgb(255, 138, 43, 226),   // Сине-фиолетовый
            Color.FromArgb(255, 50, 205, 50),    // Лаймовый
        };

        /// <summary>
        /// Запускает бесконечный режим снега. Параметры считываются из настроек
        /// ОДИН раз и кэшируются; эмиссия частиц синхронизирована с кадровой
        /// отрисовкой (CompositionTarget.Rendering) и идёт ровным потоком.
        /// </summary>
        public void StartSnowContinuousMode()
        {
            StopSnowContinuousMode();

            // Считываем настройки один раз — больше БД в кадровом цикле не трогаем.
            _snowConfig = LoadSnowConfig();

            ResetWind(); // сбрасываем состояние ветра при запуске

            _particleBudget = 0;
            _lastSnowFrame = TimeSpan.Zero;

            _snowRunning = true;
            // CompositionTarget.Rendering синхронизирован с VSync: нет джиттера
            // таймера и лишних кадров, снег плавный при любой частоте обновления.
            CompositionTarget.Rendering -= OnSnowFrame;
            CompositionTarget.Rendering += OnSnowFrame;
        }

        /// <summary>Останавливает бесконечный режим снега.</summary>
        public void StopSnowContinuousMode()
        {
            if (!_snowRunning)
            {
                // Страховка: если подписка осталась, всё равно снимаем её.
                CompositionTarget.Rendering -= OnSnowFrame;
                return;
            }

            _snowRunning = false;
            CompositionTarget.Rendering -= OnSnowFrame;
        }

        /// <summary>
        /// Полностью убирает уже созданные снежинки с экрана. Вызывается при
        /// выключении снега, чтобы он не «догорал» — снятие галочки очищает всё сразу.
        /// </summary>
        public void ClearSnow()
        {
            _confettiCannon?.ClearParticles();
        }

        /// <summary>
        /// Однократный вылет снега (FireSnow) с параметрами из кэшированных настроек.
        /// Оставлен публичным для ручного вызова и совместимости.
        /// </summary>
        public void FireSnow()
        {
            if (_confettiCannon == null)
                return;

            // Если снег не запущен (ручной вызов) — подгружаем конфиг из настроек.
            if (!_snowRunning)
                _snowConfig = LoadSnowConfig();

            UpdateWind(1.0);

            _confettiCannon.Fire(BuildSnowOptions(1, 1.0));
        }

        /// <summary>
        /// Кадровый обработчик снега. Считает delta-time, обновляет ветер и
        /// выпускает частицы ровным потоком с дробным накоплением бюджета.
        /// </summary>
        private void OnSnowFrame(object sender, object e)
        {
            if (!_snowRunning || _confettiCannon == null)
                return;

            // Расчёт delta-time между кадрами (в секундах, 1.0 = один «шаг» ~16мс).
            var now = DateTime.Now.TimeOfDay;
            double dt = 1.0;
            if (_lastSnowFrame != TimeSpan.Zero)
            {
                double ms = (now - _lastSnowFrame).TotalMilliseconds;
                if (ms > 0)
                {
                    // Нормализуем к 60 fps и ограничиваем, чтобы после «залипания»
                    // не вылетела разом огромная горсть частиц.
                    dt = Math.Clamp(ms / 16.0, 0.25, 3.0);
                }
            }
            _lastSnowFrame = now;

            UpdateWind(dt);

            // Дробный бюджет частиц: копим частицы между кадрами, выпускаем целую часть.
            // Адаптивность: движок отдаёт LoadFactor (падает при перегрузке кадра) —
            // плотность снега снижается сама, если система не успевает.
            double loadFactor = _confettiCannon.LoadFactor;
            double perFrame = _snowConfig.EmissionsPerSecond * (dt * 16.0 / 1000.0) * loadFactor;
            _particleBudget += perFrame;
            int count = (int)_particleBudget;
            if (count <= 0)
                return;
            _particleBudget -= count;

            _confettiCannon.Fire(BuildSnowOptions(count, dt));
        }

        /// <summary>
        /// Сбрасывает состояние ветра. Ветер стартует слабым и почти без наклона.
        /// </summary>
        private void ResetWind()
        {
            _windCurrent = 0;
            _windTarget = 0;
            _windAngleCurrent = 0;
            _windAngleTarget = 0;
            _windTicksLeft = NextWindDuration();
            _gustTicksLeft = 0;
            _gustStrength = 0;
        }

        /// <summary>
        /// Случайная длительность «стабильного» периода ветра (в тиках таймера ~16мс).
        /// Ветер меняется нечасто: примерно раз в 2–8 секунд.
        /// </summary>
        private int NextWindDuration()
        {
            // 2..8 секунд при шаге ~16мс.
            return _random.Next(125, 500);
        }

        /// <summary>
        /// Обновляет состояние ветра: плавно ведёт текущие значения к целям,
        /// периодически выбирает новое случайное направление/силу и иногда
        /// запускает короткие сильные порывы. dt — масштаб времени (1.0 ≈ 16мс).
        /// </summary>
        private void UpdateWind(double dt)
        {
            // Плавно приближаем текущие значения к целевым (эффект инерции ветра).
            // Коэффициент масштабируется по dt, чтобы поведение не зависело от fps.
            double ease = Math.Clamp(0.02 * dt, 0.001, 0.2);
            _windCurrent += (_windTarget - _windCurrent) * ease;
            _windAngleCurrent += (_windAngleTarget - _windAngleCurrent) * ease;

            // Периодически выбираем новый случайный ветер (нечасто).
            _windTicksLeft -= (int)Math.Round(dt);
            if (_windTicksLeft <= 0)
            {
                // Направление и сила: от слабого до заметного, в обе стороны.
                _windTarget = (_random.NextDouble() * 2 - 1) * 4.0; // -4..4
                // Иногда ветер почти стихает.
                if (_random.NextDouble() < 0.25)
                    _windTarget *= 0.15;

                _windAngleTarget = (_random.NextDouble() * 2 - 1) * 16; // -16..16 градусов

                _windTicksLeft = NextWindDuration();

                // Иногда (с шансом ~30%) запускаем случайный порыв.
                if (_random.NextDouble() < 0.3)
                {
                    _gustStrength = (_random.NextDouble() * 2 - 1) * 6.0; // -6..6
                    _gustTicksLeft = _random.Next(30, 120);               // ~0.5..2 секунды
                }
            }

            // Затухание порыва.
            if (_gustTicksLeft > 0)
                _gustTicksLeft -= (int)Math.Round(dt);
            else
                _gustStrength *= Math.Pow(0.9, dt); // плавно гасим остаток порыва
        }

        /// <summary>
        /// Создаёт ConfettiCannonOptions для снега из КЭШированных настроек.
        /// count — сколько частиц выпустить за этот вылет. Не читает БД.
        /// </summary>
        private ConfettiCannonOptions BuildSnowOptions(int count, double dt)
        {
            if (count < 1) count = 1;

            var cfg = _snowConfig;

            // Базовый дрейф: снежинки не падают «тупо» вниз, а слегка сносит.
            double baseDrift = (_random.NextDouble() * 2 - 1) * 0.8; // -0.8..0.8
            double drift = baseDrift;
            double angle = 90 + (_random.NextDouble() * 2 - 1) * 4;  // ±4° покачивание
            double spread = 22;      // узкий конус — снежинки падают почти вертикально

            if (cfg.WindVariable)
            {
                double wind = _windCurrent + _gustStrength;      // текущий ветер + порыв
                drift = baseDrift + wind;                        // ветер меняет силу и сторону
                angle = 90 + _windAngleCurrent + (_random.NextDouble() * 2 - 1) * 4;
                spread = 22 + Math.Min(Math.Abs(wind) * 3, 25);  // порывы делают разлёт шире
            }

            // Форма частиц: выбираем СЛУЧАЙНО из набора, выбранного пользователем.
            // Так можно смешивать сразу несколько форм (круги, снежинки, листики и т.д.).
            var shapes = cfg.Shapes is { Length: > 0 } ? cfg.Shapes : new[] { cfg.Shape };
            string shape = shapes[_random.Next(shapes.Length)];
            // Овальность (вытянутость) применяем только к кругам — у прочих форм своя геометрия.
            double? ovalScalar = shape == "circle" ? cfg.OvalScalar : null;

            // Мерцание: случайный разброс размера от 0.75x до 1.35x базового.
            double sizeJitter = 1.0;
            if (cfg.Twinkle)
                sizeJitter = 0.75 + _random.NextDouble() * 0.6;

            // Редкие «крупные» снежинки — добавляют глубины (эффект переднего плана).
            if (cfg.BigFlakes && _random.NextDouble() < 0.06)
                sizeJitter *= 1.8;

            var options = new ConfettiCannonOptions
            {
                ParticleCount = count,
                Angle = angle,       // строго вниз (или с лёгким наклоном при ветре)
                Spread = spread,     // узкий конус — снежинки падают почти вертикально
                StartVelocity = 4,   // медленное падение
                Gravity = 0.35,      // слабая гравитация — снежинки плавно опускаются
                Drift = drift,       // боковой дрейф (ветер)
                Ticks = cfg.Lifetime, // настраиваемое время жизни частиц
                Scalar = cfg.Scalar * sizeJitter, // небольшие частицы с мерцанием размера
                Shapes = new() { shape },
                OvalScalar = ovalScalar, // для «лепестков» — вытянутая форма
                // Вылет сверху в СЛУЧАЙНОЙ точке по всей ширине — снег идёт ровным
                // потоком, а не «горстями» из одной точки.
                Origin = new Point(_random.NextDouble(), -0.05),
            };

            // Цвета уже подготовлены с учётом прозрачности при загрузке конфига.
            options.Colors = BuildRotatedColors(cfg.Palette, cfg.Opacity);

            return options;
        }

        /// <summary>
        /// Готовит список цветов для ConfettiCannon с учётом прозрачности и со случайным
        /// смещением (поворотом палитры). Это важно, потому что движок красит частицу
        /// как colors[i % colors.Count] — при малом числе частиц в кадре он брал бы всегда
        /// одни и те же первые цвета. Поворот палитры гарантирует появление ВСЕХ цветов
        /// даже при небольшом количестве снежинок.
        /// </summary>
        private List<Color> BuildRotatedColors(IReadOnlyList<Color> palette, double opacity)
        {
            int count = palette.Count;
            var colors = new List<Color>(count);
            int offset = count > 0 ? _random.Next(count) : 0;
            for (int i = 0; i < count; i++)
            {
                var c = palette[(i + offset) % count];
                colors.Add(ApplyOpacity(c, opacity));
            }
            return colors;
        }

        /// <summary>
        /// Пресеты палитр для «случайных» цветов снега.
        /// Ключ — название пресета (как в настройке), значение — набор цветов.
        /// </summary>
        public static readonly Dictionary<string, Color[]> ColorPresets = new()
        {
            ["Сакура"] = new[]
            {
                Color.FromArgb(255, 255, 183, 197), // светло-розовый
                Color.FromArgb(255, 255, 160, 186), // розовый лепесток
                Color.FromArgb(255, 255, 192, 203), // розовый
                Color.FromArgb(255, 250, 218, 221), // бледно-розовый
                Color.FromArgb(255, 255, 228, 225), // мистy-роза
            },
            ["Япония"] = new[]
            {
                Color.FromArgb(255, 255, 255, 255), // белый
                Color.FromArgb(255, 255, 182, 193), // светло-розовый (сакура)
                Color.FromArgb(255, 255, 105, 180), // розовый
                Color.FromArgb(255, 220, 20, 60),   // алый
                Color.FromArgb(255, 188, 0, 45),    // кармин (красный круг)
            },
            ["Зима"] = new[]
            {
                Color.FromArgb(255, 255, 255, 255), // белый
                Color.FromArgb(255, 200, 230, 255), // небесно-голубой
                Color.FromArgb(255, 135, 206, 250), // светлый голубой
                Color.FromArgb(255, 70, 130, 180),  // стальной синий
                Color.FromArgb(255, 176, 224, 230), // порошковый голубой
            },
            ["Осень"] = new[]
            {
                Color.FromArgb(255, 255, 140, 0),   // тёмно-оранжевый
                Color.FromArgb(255, 210, 105, 30),  // шоколадный
                Color.FromArgb(255, 184, 134, 11),  // тёмно-золотой
                Color.FromArgb(255, 139, 69, 19),   // седельный коричневый
                Color.FromArgb(255, 178, 34, 34),   // кирпично-красный
            },
            ["Весна"] = new[]
            {
                Color.FromArgb(255, 255, 182, 193), // светло-розовый
                Color.FromArgb(255, 144, 238, 144), // светло-зелёный
                Color.FromArgb(255, 255, 255, 224), // светло-жёлтый
                Color.FromArgb(255, 175, 238, 238), // бледно-бирюзовый
                Color.FromArgb(255, 221, 160, 221), // сливовый
            },
            ["Лето"] = new[]
            {
                Color.FromArgb(255, 255, 215, 0),   // золотой
                Color.FromArgb(255, 255, 99, 71),   // томатный
                Color.FromArgb(255, 50, 205, 50),   // лаймовый
                Color.FromArgb(255, 0, 191, 255),   // голубой
                Color.FromArgb(255, 255, 20, 147),  // ярко-розовый
            },
            ["Неон"] = new[]
            {
                Color.FromArgb(255, 57, 255, 20),   // неоново-зелёный
                Color.FromArgb(255, 255, 20, 147),  // неоново-розовый
                Color.FromArgb(255, 0, 255, 255),   // циан
                Color.FromArgb(255, 191, 0, 255),   // неоново-фиолетовый
                Color.FromArgb(255, 255, 255, 0),   // жёлтый
            },
            ["Космос"] = new[]
            {
                Color.FromArgb(255, 138, 43, 226),  // сине-фиолетовый
                Color.FromArgb(255, 72, 61, 139),   // тёмный слейт-синий
                Color.FromArgb(255, 0, 0, 205),     // средний синий
                Color.FromArgb(255, 148, 0, 211),   // тёмно-фиолетовый
                Color.FromArgb(255, 255, 255, 255), // белый (звёзды)
            },
            ["Рождество"] = new[]
            {
                Color.FromArgb(255, 220, 20, 60),   // алый
                Color.FromArgb(255, 0, 128, 0),     // зелёный
                Color.FromArgb(255, 255, 215, 0),   // золотой
                Color.FromArgb(255, 255, 255, 255), // белый
            },
            ["Пастель"] = new[]
            {
                Color.FromArgb(255, 255, 179, 186), // пастельно-розовый
                Color.FromArgb(255, 255, 223, 186), // пастельно-персиковый
                Color.FromArgb(255, 255, 255, 186), // пастельно-жёлтый
                Color.FromArgb(255, 186, 255, 201), // пастельно-зелёный
                Color.FromArgb(255, 186, 225, 255), // пастельно-голубой
            },
            ["Закат"] = new[]
            {
                Color.FromArgb(255, 255, 94, 77),   // коралловый
                Color.FromArgb(255, 255, 154, 0),   // оранжевый
                Color.FromArgb(255, 255, 206, 84),  // песочный
                Color.FromArgb(255, 214, 69, 141),  // розово-малиновый
                Color.FromArgb(255, 120, 81, 169),  // фиолетовый
            },
        };

        /// <summary>Описание формы частиц для пресета: имя формы и коэффициент вытянутости (для овалов/лепестков).</summary>
        public readonly record struct PresetShape(string Shape, double? OvalScalar);

        /// <summary>
        /// Формы частиц для отдельных пресетов (например, «лепестки сакуры» — вытянутые овалы).
        /// Пресеты, отсутствующие здесь, используют круглые частицы.
        /// </summary>
        public static readonly Dictionary<string, PresetShape> PresetShapes = new()
        {
            ["Сакура"] = new PresetShape("circle", 0.45), // вытянутые овалы — похоже на лепестки
            ["Осень"] = new PresetShape("circle", 0.5),   // листья
            ["Весна"] = new PresetShape("circle", 0.5),
        };

        /// <summary>
        /// Имитирует прозрачность: смешивает цвет частицы с цветом фона приложения.
        /// При opacity = 1 цвет остаётся исходным, при opacity = 0 — полностью фоновым.
        /// </summary>
        private static Color ApplyOpacity(Color color, double opacity)
        {
            var bg = GetBackgroundColor();

            byte Blend(byte fg, byte bgc)
                => (byte)Math.Round(bgc + (fg - bgc) * opacity);

            return Color.FromArgb(255, Blend(color.R, bg.R), Blend(color.G, bg.G), Blend(color.B, bg.B));
        }

        /// <summary>Возвращает цвет фона приложения для текущей темы (для имитации прозрачности).</summary>
        private static Color GetBackgroundColor()
        {
            // По умолчанию ориентируемся на тёмную тему (частый вариант с Mica/Acrylic).
            bool isDark = true;
            try
            {
                isDark = Application.Current?.RequestedTheme != ApplicationTheme.Light;
            }
            catch
            {
                // Вне UI-потока — используем тёмную тему.
            }

            return isDark
                ? Color.FromArgb(255, 32, 32, 32)     // тёмный фон
                : Color.FromArgb(255, 243, 243, 243); // светлый фон
        }

        /// <summary>
        /// Кэш параметров снега. Считывается из настроек один раз при запуске/обновлении
        /// снега, чтобы кадровый цикл не трогал БД и не создавал мусор.
        /// </summary>
        private sealed class SnowConfig
        {
            /// <summary>Сколько частиц выпускать в секунду (суммарно).</summary>
            public double EmissionsPerSecond = 120;
            /// <summary>Базовое время жизни частицы в «тиках» движка.</summary>
            public int Lifetime = 900;
            /// <summary>Включён ли переменчивый ветер.</summary>
            public bool WindVariable;
            /// <summary>Включено ли мерцание (разброс размера частиц).</summary>
            public bool Twinkle;
            /// <summary>Появляются ли редкие крупные снежинки (передний план).</summary>
            public bool BigFlakes;
            /// <summary>Базовый размер частиц.</summary>
            public double Scalar;
            /// <summary>Форма частиц ("circle", "square", "star"...).</summary>
            public string Shape = "circle";
            /// <summary>
            /// Набор доступных форм частиц. Форма выбирается случайно для каждой
            /// снежинки — это позволяет смешивать несколько форм сразу.
            /// </summary>
            public string[] Shapes = new[] { "circle" };
            /// <summary>Коэффициент вытянутости овалов (для лепестков), либо null.</summary>
            public double? OvalScalar;
            /// <summary>Палитра цветов без учёта прозрачности.</summary>
            public IReadOnlyList<Color> Palette = SnowRainbowColors;
            /// <summary>Прозрачность (0..1).</summary>
            public double Opacity = 0.5;

            public static readonly SnowConfig Default = new();
        }

        /// <summary>
        /// Считывает настройки снега из БД и собирает SnowConfig. Вызывается редко
        /// (при старте и при изменении настроек), поэтому здесь допустимы обращения к БД.
        /// </summary>
        private SnowConfig LoadSnowConfig()
        {
            var cfg = new SnowConfig();

            // Количество снежинок -> интенсивность эмиссии (частиц в секунду).
            // Плавный поток: чем больше «количество», тем плотнее снег.
            int total = GetIntSetting("snowflakesCount", 100);
            if (total < 1) total = 1;
            // Каждая «единица» настройки ≈ 1.2 частицы/сек — равномерный поток.
            cfg.EmissionsPerSecond = Math.Clamp(total * 1.2, 10, 1200);

            cfg.Lifetime = GetIntSetting("snowflakesLifetime", 900);
            if (cfg.Lifetime < 20) cfg.Lifetime = 20;

            cfg.WindVariable = SettingsTable.GetSetting("snowflakesWindVariability")?.settingValue == "1";

            // Мерцание (небольшой разброс размера) — оставляем, оно делает снег
            // «живым». А вот редкие КРУПНЫЕ снежинки (BigFlakes, ×1.8) давали заметно
            // более крупные частицы, чем в исходном DevWinUI — отключаем для
            // однородного вида, как было раньше.
            cfg.Twinkle = true;
            cfg.BigFlakes = false;

            // Форма частиц. Приоритет:
            // 1) пользовательский выбор форм (snowflakesShapes — набор чекбоксов);
            // 2) пресет цвета (например, «лепестки сакуры» — овалы);
            // 3) по умолчанию круг.
            var presetName = SettingsTable.GetSetting("snowflakesColorPreset")?.settingValue;
            cfg.Shape = "circle";
            cfg.Shapes = new[] { "circle" };
            cfg.OvalScalar = null;

            var shapesSetting = SettingsTable.GetSetting("snowflakesShapes")?.settingValue;
            var userShapes = ParseShapeList(shapesSetting);
            if (userShapes.Count > 0)
            {
                cfg.Shapes = userShapes.ToArray();
                cfg.Shape = cfg.Shapes[0];
            }
            else if (!string.IsNullOrEmpty(presetName) && PresetShapes.TryGetValue(presetName, out var presetShape))
            {
                cfg.Shape = presetShape.Shape;
                cfg.Shapes = new[] { presetShape.Shape };
                cfg.OvalScalar = presetShape.OvalScalar;
            }

            // Прозрачность снежинок (0..100%), по умолчанию 50%.
            // ВАЖНО: движок ConfettiCannon сам управляет альфой (затухание по времени
            // жизни) и игнорирует альфу в заданных цветах. Поэтому «прозрачность»
            // реализуем смешиванием цвета снежинки с цветом фона.
            int opacityPercent = GetIntSetting("snowflakesOpacity", 50);
            opacityPercent = Math.Clamp(opacityPercent, 0, 100);
            cfg.Opacity = opacityPercent / 100.0;

            // Палитра цветов: пресет -> радуга -> однотонный цвет.
            var useRainbow = SettingsTable.GetSetting("snowflakesUseRainbowColors")?.settingValue == "1";
            if (!string.IsNullOrEmpty(presetName) && ColorPresets.TryGetValue(presetName, out var presetColors))
            {
                cfg.Palette = presetColors;
            }
            else if (useRainbow)
            {
                cfg.Palette = SnowRainbowColors;
            }
            else
            {
                var colorStr = SettingsTable.GetSetting("snowflakesColor")?.settingValue;
                var baseColor = !string.IsNullOrEmpty(colorStr)
                    ? ParseColor(colorStr)
                    : Color.FromArgb(255, 255, 255, 255); // по умолчанию белый
                cfg.Palette = new[] { baseColor };
            }

            cfg.Scalar = 0.6;
            return cfg;
        }

        #endregion

        public void FireConfetti()
        {
            if (_confettiCannon == null)
                return;

            var presetSetting = SettingsTable.GetSetting("confettiPreset");
            string preset = presetSetting?.settingValue ?? "FireBasic";

            switch (preset)
            {
                case "FireBasic":
                    _confettiCannon.FireBasic();
                    break;
                case "FireRandomDirection":
                    _confettiCannon.FireRandomDirection();
                    break;
                case "FireRealistic":
                    _confettiCannon.FireRealistic();
                    break;
                case "FireFireworks":
                    _confettiCannon.FireFireworks();
                    break;
                case "FireStars":
                    _confettiCannon.FireStars();
                    break;
                case "FireSnow":
                    _confettiCannon.FireSnow();
                    break;
                case "FireSchoolPride":
                    _confettiCannon.FireSchoolPride();
                    break;
                case "Custom":
                default:
                    _confettiCannon.Fire(BuildOptions());
                    break;
            }
        }

        /// <summary>
        /// Запускает пресет FireSchoolPride с уменьшенной продолжительностью.
        /// Используется для приветственного конфетти при обновлении версии.
        /// </summary>
        public void FireSchoolPrideConfetti()
        {
            if (_confettiCannon == null)
                return;

            const int duration = 3 * 1000; // 3 секунды вместо 15

            DateTime animationEnd = DateTime.Now + TimeSpan.FromMilliseconds(duration);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += (_, __) =>
            {
                double timeLeft = (animationEnd - DateTime.Now).TotalMilliseconds;
                if (timeLeft <= 0)
                {
                    timer.Stop();
                    return;
                }

                _confettiCannon.Fire(new ConfettiCannonOptions
                {
                    ParticleCount = 2,
                    Angle = 60,
                    Spread = 55,
                    Origin = new Point(0, 0.5),
                    Colors = new() { ParseColor("#bb0000"), ParseColor("#ffffff") },
                });
                _confettiCannon.Fire(new ConfettiCannonOptions
                {
                    ParticleCount = 2,
                    Angle = 120,
                    Spread = 55,
                    Origin = new Point(1, 0.5),
                    Colors = new() { ParseColor("#bb0000"), ParseColor("#ffffff") },
                });
            };
            timer.Start();
        }

        /// <summary>
        /// Создаёт ConfettiCannonOptions на основе всех настроек из БД.
        /// Используется для пресета "Custom".
        /// </summary>
        private ConfettiCannonOptions BuildOptions()
        {
            var options = new ConfettiCannonOptions();

            // Базовые параметры
            options.ParticleCount = GetIntSetting("confettiParticleCount", 100);
            options.Angle = GetDoubleSetting("confettiAngle", 90);
            options.Spread = GetDoubleSetting("confettiSpread", 45);
            options.StartVelocity = GetDoubleSetting("confettiStartVelocity", 45);
            options.Gravity = GetDoubleSetting("confettiGravity", 1);
            options.Drift = GetDoubleSetting("confettiDrift", 0);
            options.Ticks = GetIntSetting("confettiTicks", 200);
            options.Scalar = GetDoubleSetting("confettiScalar", 1);

            // Формы
            var shapesStr = SettingsTable.GetSetting("confettiShapes")?.settingValue ?? "square,circle";
            options.Shapes = shapesStr.Split(',', StringSplitOptions.TrimEntries).ToList();

            // Цвета
            var useRandomColors = SettingsTable.GetSetting("confettiUseRandomColors")?.settingValue == "1";
            if (!useRandomColors)
            {
                var colorStr = SettingsTable.GetSetting("confettiColor")?.settingValue;
                if (!string.IsNullOrEmpty(colorStr))
                {
                    options.Colors = new() { ParseColor(colorStr) };
                }
            }
            // Если useRandomColors == true, Colors не задаём — ConfettiCannon использует дефолтные

            // Origin (случайное место вылета)
            var useRandomOrigin = SettingsTable.GetSetting("confettiUseRandomOrigin")?.settingValue != "0";
            if (useRandomOrigin)
            {
                options.Origin = new Point(_random.NextDouble(), _random.NextDouble());
            }
            else
            {
                options.Origin = new Point(0.5, 0.6);
            }

            return options;
        }

        /// <summary>
        /// Разбирает строку форм "circle,snowflake" в список кодов форм.
        /// Возвращает только известные движку формы, без дубликатов.
        /// </summary>
        private static List<string> ParseShapeList(string value)
        {
            var known = new HashSet<string>
            {
                "circle", "square", "star", "heart", "snowflake", "hexagon", "triangle", "leaf"
            };

            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(value))
                return result;

            foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (known.Contains(part) && !result.Contains(part))
                    result.Add(part);
            }
            return result;
        }

        private int GetIntSetting(string key, int defaultValue)
        {
            var setting = SettingsTable.GetSetting(key);
            if (setting != null && int.TryParse(setting.settingValue, out int value))
                return value;
            return defaultValue;
        }

        private double GetDoubleSetting(string key, double defaultValue)
        {
            var setting = SettingsTable.GetSetting(key);
            if (setting != null && double.TryParse(setting.settingValue, NumberStyles.Any, CultureInfo.InvariantCulture, out double value))
                return value;
            return defaultValue;
        }

        private Color ParseColor(string colorStr)
        {
            try
            {
                string str = colorStr.Trim();
                if (str.StartsWith("#"))
                {
                    str = str.Substring(1);
                    if (str.Length == 6)
                    {
                        str = "FF" + str;
                    }
                    if (str.Length == 8)
                    {
                        byte a = Convert.ToByte(str.Substring(0, 2), 16);
                        byte r = Convert.ToByte(str.Substring(2, 2), 16);
                        byte g = Convert.ToByte(str.Substring(4, 2), 16);
                        byte b = Convert.ToByte(str.Substring(6, 2), 16);
                        return Color.FromArgb(a, r, g, b);
                    }
                }
            }
            catch
            {
                // В случае ошибки используем цвет по умолчанию
            }
            return Color.FromArgb(255, 255, 105, 180); // Розовый по умолчанию
        }
    }
}
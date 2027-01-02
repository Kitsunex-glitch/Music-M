using System;
using Windows.UI;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Стиль появления карточки коллажа.
    /// </summary>
    public enum CollageEnterStyle
    {
        /// <summary>Падает сверху под действием гравитации и отскакивает.</summary>
        Drop,

        /// <summary>Влетает сбоку с вращением.</summary>
        Slide,

        /// <summary>Выпрыгивает из центра с пружиной.</summary>
        Pop,

        /// <summary>Переворачивается по горизонтали (эффект 3D-флипа).</summary>
        Flip,

        /// <summary>Наезжает из глубины (резкий зум).</summary>
        Zoom,

        /// <summary>Вкручивается с вращением на 360°.</summary>
        Spin,

        /// <summary>Поднимается снизу вверх.</summary>
        Rise,

        /// <summary>Влетает по дуге с маятниковым покачиванием.</summary>
        Swing,

        /// <summary>Бросается из угла по параболе.</summary>
        Toss,

        /// <summary>3D-переворот: карточка повёрнута рубашкой и разворачивается к зрителю.</summary>
        Flip3D,

        /// <summary>
        /// Дождь из фотографий: карточки падают сверху под гравитацией под разными
        /// углами с 3D-искажением, а нужная фотография «вытягивается» из этого дождя
        /// и приближается к зрителю.
        /// </summary>
        PhotoRain,

        /// <summary>
        /// Куча: в начале все фотографии физически падают в кучу, сталкиваются друг
        /// с другом, ложатся под разными углами с 3D-искажением и могут переворачиваться.
        /// Затем нужная фотография вытягивается из кучи на экран.
        /// </summary>
        Pile,

        /// <summary>
        /// Доска расследования: все снимки развешены на большой стене, камера
        /// едет по красной нити от одного снимка к другому, соседние снимки
        /// остаются видны на стене.
        /// </summary>
        Board,

        /// <summary>Случайный выбор для каждой карточки.</summary>
        Random
    }

    /// <summary>
    /// Визуальный стиль оформления карточек коллажа.
    /// </summary>
    public enum CollageStyle
    {
        /// <summary>Базовый: чистые карточки со скруглёнными углами.</summary>
        Gravity,

        /// <summary>Polaroid: белая рамка с широким низом, проявление снимка, вспышка.</summary>
        Polaroid,

        /// <summary>Глянцевый Polaroid: белая рамка, диагональный блик и отражение.</summary>
        GlossyPolaroid,

        /// <summary>Старая киноплёнка 8mm: тёплый грейд, зерно, дрожание, перфорация.</summary>
        Vintage8mm,

        /// <summary>Контактный лист: тёмный фон, полоски негатива, маркерная обводка.</summary>
        ContactSheet,

        /// <summary>VHS / камкордер: размытие, помехи, штамп даты и PLAY.</summary>
        Vhs,

        /// <summary>Скрапбукинг: рваные края, скотч, покадровая stop-motion анимация.</summary>
        Scrapbook,

        /// <summary>Видоискатель камеры: сетка третей, рамка фокуса, REC.</summary>
        Viewfinder,

        /// <summary>Фотобудка: вертикальная полоска из нескольких кадров.</summary>
        PhotoBooth,

        /// <summary>Слайд-проектор: квадратные рамки, виньетка, тёплое свечение лампы.</summary>
        SlideProjector,

        /// <summary>Стол проявки: светящийся белый стол, слайды и лупа.</summary>
        LightTable,

        /// <summary>Зин / газетная вырезка: растр, бумага, крупные буквы.</summary>
        Zine,

        /// <summary>Ретро-компьютер: серые окна, панель задач, каскад окон.</summary>
        RetroDesktop,

        /// <summary>Виниловая пластинка: конверт и крутящийся диск.</summary>
        Vinyl,

        /// <summary>Почтовая открытка: марка, штемпель, падение на стол.</summary>
        Postcard,

        /// <summary>
        /// Доска расследования: пробковая стена, снимки на кнопках-гвоздях,
        /// красные нити между фотографиями и рукописные пометки.
        /// </summary>
        InvestigationBoard,

        /// <summary>Неоновая вывеска: тёмный фон и светящаяся трубка-рамка.</summary>
        NeonSign,

        /// <summary>Голограмма: синий оттенок, скан-линии и лёгкий глитч.</summary>
        Hologram,

        /// <summary>Комикс-панель: жирная обводка, жёлтая подложка и лучи-«бах».</summary>
        ComicPanel,

        /// <summary>Чертёж: синяя калька, белая сетка и размерные линии.</summary>
        Blueprint,

        /// <summary>Стикер: белая обводка по контуру и отклеившийся уголок.</summary>
        Sticker
    }

    /// <summary>
    /// Как выбирается визуальный стиль для каждой карточки.
    /// </summary>
    public enum CollageStyleMode
    {
        /// <summary>Все карточки в одном выбранном стиле.</summary>
        Fixed,

        /// <summary>Стили идут по кругу — каждая следующая карточка в новом стиле.</summary>
        Cycle,

        /// <summary>Стиль выбирается случайно (детерминированно) для каждой карточки.</summary>
        Random
    }

    /// <summary>
    /// Настройки сервиса анимированного коллажа: карточки с фото/видео,
    /// которые вылетают на экран по таймингам музыки и ведут себя «физически»
    /// (гравитация, отскок, вращение, инерция).
    /// </summary>
    public sealed class CollageSettings
    {
        /// <summary>Включить коллаж в эдите.</summary>
        public bool Enabled { get; set; } = false;

        /// <summary>Визуальный стиль оформления карточек.</summary>
        public CollageStyle Style { get; set; } = CollageStyle.Gravity;

        /// <summary>Как выбирать стиль для каждой карточки: один на всех, по кругу или случайно.</summary>
        public CollageStyleMode StyleMode { get; set; } = CollageStyleMode.Fixed;

        /// <summary>
        /// Какие визуальные стили разрешены для Cycle/Random. Пустой список — все.
        /// </summary>
        public System.Collections.Generic.List<CollageStyle> AllowedStyles { get; set; } = new();

        /// <summary>
        /// Какие анимации появления разрешены для Random. Пустой список — все.
        /// </summary>
        public System.Collections.Generic.List<CollageEnterStyle> AllowedEnterStyles { get; set; } = new();

        /// <summary>Вспышка кадра на каждый музыкальный акцент.</summary>
        public bool BeatFlash { get; set; } = true;

        /// <summary>Сила вспышки на акцент (0..1).</summary>
        public double BeatFlashAmount { get; set; } = 0.35;

        /// <summary>Объёмный наклон карточки в 3D (0 — плоско, 1 — сильно).</summary>
        public double Tilt3D { get; set; } = 0.0;

        /// <summary>Скорость объёмного покачивания карточки.</summary>
        public double Tilt3DSpeed { get; set; } = 0.6;

        /// <summary>Множитель гравитации (1 — обычная, 0.2 — «лунная», 3 — «тяжёлая»).</summary>
        public double Gravity { get; set; } = 1.0;

        /// <summary>Упругость отскока (0 — карточка «прилипает», 0.9 — сильно скачет).</summary>
        public double Bounciness { get; set; } = 0.45;

        /// <summary>Сила вращения карточек при появлении (0..1).</summary>
        public double RotationAmount { get; set; } = 0.35;

        /// <summary>Размер карточки относительно ширины кадра (0.3..1.2).</summary>
        public double CardScale { get; set; } = 0.72;

        /// <summary>Минимальная длительность показа одной карточки (секунды).</summary>
        public double MinCardSeconds { get; set; } = 1.6;

        /// <summary>Максимальная длительность показа одной карточки (секунды).</summary>
        public double MaxCardSeconds { get; set; } = 4.0;

        /// <summary>Длительность анимации появления (секунды).</summary>
        public double EnterSeconds { get; set; } = 0.55;

        /// <summary>Длительность анимации исчезновения (секунды).</summary>
        public double ExitSeconds { get; set; } = 0.35;

        /// <summary>Привязывать смену карточек к битам трека.</summary>
        public bool BeatSync { get; set; } = true;

        /// <summary>Минимальная энергия (0..1), при которой момент считается «удачным» для вставки.</summary>
        public double EnergyThreshold { get; set; } = 0.25;

        /// <summary>Сколько карточек может быть на экране одновременно (1 — строго по очереди).</summary>
        public int MaxConcurrent { get; set; } = 1;

        /// <summary>Радиус скругления углов карточки (пиксели).</summary>
        public double CornerRadius { get; set; } = 28;

        /// <summary>Толщина рамки карточки (пиксели, 0 — без рамки).</summary>
        public double BorderWidth { get; set; } = 6;

        /// <summary>Сила тени под карточкой (0 — без тени).</summary>
        public double ShadowBlur { get; set; } = 24;

        /// <summary>Реакция размера карточки на амплитуду музыки (0.08 = +8%).</summary>
        public double PulseAmount { get; set; } = 0.08;

        /// <summary>Стиль появления карточек.</summary>
        public CollageEnterStyle EnterStyle { get; set; } = CollageEnterStyle.Random;

        /// <summary>Зерно генератора случайных чисел — чтобы раскладка была воспроизводимой.</summary>
        public int RandomSeed { get; set; } = 1337;

        /// <summary>Показывать рамку вокруг карточки.</summary>
        public bool ShowBorder { get; set; } = true;

        // ---- Дождь из фотографий (PhotoRain) ----

        /// <summary>
        /// Включить режим «дождь из фотографий»: все карточки появляются из дождя
        /// (заменяет обычные анимации появления).
        /// </summary>
        public bool RainEnabled { get; set; } = false;

        /// <summary>Разброс углов падающих фотографий (0 — ровно, 1 — сильно вразнобой).</summary>
        public double RainAngleSpread { get; set; } = 0.7;

        /// <summary>Сила 3D-искажения фотографий в дожде (0 — плоско, 1 — сильно).</summary>
        public double Rain3D { get; set; } = 0.6;

        /// <summary>Сколько фоновых фотографий одновременно падает в дожде.</summary>
        public int RainDensity { get; set; } = 14;

        /// <summary>Скорость падения фотографий в дожде (множитель).</summary>
        public double RainSpeed { get; set; } = 0.35;

        /// <summary>
        /// Скорость «притяжения» фотографии из дождя к зрителю (множитель).
        /// Чем больше — тем быстрее снимок вылетает из дождя на экран.
        /// </summary>
        public double RainAttractSpeed { get; set; } = 1.0;

        /// <summary>
        /// Возвращать карточку обратно в дождь: после показа снимок не падает
        /// за кадр, а уменьшается и улетает назад в дождь.
        /// </summary>
        public bool RainReturnToRain { get; set; } = false;

        // ---- Куча (Pile) ----

        /// <summary>
        /// Включить режим «куча фотографий»: в начале снимки сваливаются в кучу,
        /// а затем по очереди вытягиваются из неё на экран (заменяет обычные анимации).
        /// </summary>
        public bool PileEnabled { get; set; } = false;

        /// <summary>Гравитация, с которой фотографии сваливаются в кучу (множитель).</summary>
        public double PileGravity { get; set; } = 1.0;

        /// <summary>Упругость столкновений фотографий в куче (0..0.9).</summary>
        public double PileBounciness { get; set; } = 0.25;

        /// <summary>Трение фотографий друг о друга (0 — скользкие, 1 — «липкие»).</summary>
        public double PileFriction { get; set; } = 0.55;

        /// <summary>Сила, с которой фотографии переворачиваются в куче (0..1).</summary>
        public double PileFlip { get; set; } = 0.6;

        /// <summary>Насколько широко раскидывается куча (доля ширины кадра, 0.2..1).</summary>
        public double PileSpread { get; set; } = 0.7;

        /// <summary>Сколько секунд длится «сваливание» фотографий в кучу.</summary>
        public double PileSettleSeconds { get; set; } = 2.2;

        // ---- Доска расследования (Board) ----

        /// <summary>
        /// Плотность снимков на стене: 0.5 — редко (снимки далеко друг от друга),
        /// 1 — обычно, 2 — плотно (стена забита фотографиями).
        /// </summary>
        public double BoardDensity { get; set; } = 1.0;

        /// <summary>Размер фоновых снимков на стене относительно активной карточки (0.3..0.9).</summary>
        public double BoardPhotoScale { get; set; } = 0.52;

        /// <summary>Провисание нитей: 0 — прямые, 1 — сильно провисают.</summary>
        public double BoardThreadSag { get; set; } = 0.5;

        /// <summary>Сколько дополнительных (перекрёстных) нитей идёт от каждого гвоздя (0..3).</summary>
        public int BoardExtraThreads { get; set; } = 1;

        /// <summary>Показывать ли красные нити между снимками.</summary>
        public bool BoardShowThreads { get; set; } = true;

        /// <summary>Размер гвоздей (множитель).</summary>
        public double BoardNailSize { get; set; } = 1.0;

        /// <summary>Скорость переезда камеры между снимками (множитель).</summary>
        public double BoardCameraSpeed { get; set; } = 1.0;

        /// <summary>Разброс снимков по стене: 0 — ровная сетка, 1 — сильно вразнобой.</summary>
        public double BoardScatter { get; set; } = 0.35;

        /// <summary>Затемнение фоновых снимков: 0 — яркие, 1 — почти чёрные.</summary>
        public double BoardDim { get; set; } = 0.38;

        /// <summary>Цвет стены (пробки) доски расследования.</summary>
        public Color BoardWallColor { get; set; } = Color.FromArgb(255, 122, 88, 54);

        /// <summary>Прозрачность стены: 0 — стена невидима, 1 — полностью непрозрачна.</summary>
        public double BoardWallOpacity { get; set; } = 1.0;

        /// <summary>Сила покачивания нитей: 0 — нити неподвижны, 1 — сильно колышутся.</summary>
        public double BoardThreadSway { get; set; } = 0.25;

        /// <summary>Скорость покачивания нитей (множитель).</summary>
        public double BoardThreadSwaySpeed { get; set; } = 1.0;
    }
}

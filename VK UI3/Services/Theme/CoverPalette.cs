using Microsoft.UI;
using System;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace VK_UI3.Services.Theme
{
    /// <summary>
    /// Палитра, вычисленная по обложке текущего трека.
    /// <para>
    /// Хранит готовые к применению цвета (фон окна, панели, текст, акцент).
    /// Все цвета рассчитываются от двух источников: самого насыщенного цвета обложки
    /// (акцент) и самого «тяжёлого» (доминирующего) цвета. Расчёт делается в
    /// <see cref="CoverPaletteFactory"/>, поэтому палитра — неизменяемая структура данных.
    /// </para>
    /// </summary>
    public sealed class CoverPalette : IEquatable<CoverPalette>
    {
        /// <summary>Палитра по умолчанию (нейтральная, как в тёмной теме приложения).</summary>
        public static CoverPalette Default { get; } = new CoverPalette
        {
            BackgroundTop = Color.FromArgb(255, 24, 24, 26),
            BackgroundBottom = Color.FromArgb(255, 12, 12, 14),
            PaneBackground = Color.FromArgb(210, 20, 20, 22),
            PrimaryText = Color.FromArgb(255, 255, 255, 255),
            SecondaryText = Color.FromArgb(200, 255, 255, 255),
            Accent = Color.FromArgb(255, 60, 130, 255),
            Divider = Color.FromArgb(40, 255, 255, 255),
            Scrim = Color.FromArgb(217, 16, 16, 16),
        };

        /// <summary>Верхний цвет градиента фона окна.</summary>
        public Color BackgroundTop { get; init; }

        /// <summary>Нижний цвет градиента фона окна.</summary>
        public Color BackgroundBottom { get; init; }

        /// <summary>Полупрозрачный фон панелей (меню, шапка, панель управления).</summary>
        public Color PaneBackground { get; init; }

        /// <summary>Основной цвет текста (заголовок трека, пункты меню).</summary>
        public Color PrimaryText { get; init; }

        /// <summary>Вторичный цвет текста (исполнитель, подписи).</summary>
        public Color SecondaryText { get; init; }

        /// <summary>Акцентный цвет — кнопки, активный пункт меню, прогресс.</summary>
        public Color Accent { get; init; }

        /// <summary>Цвет разделителей и обводок.</summary>
        public Color Divider { get; init; }

        /// <summary>Затемнение поверх фоновой обложки (было фиксированным #D9101010).</summary>
        public Color Scrim { get; init; }

        /// <summary>Цвет, который подходит для текста на акцентном фоне.</summary>
        public Color AccentForeground => CoverPaletteFactory.PickContrastingText(Accent);

        // Осветлённый акцент считается один раз: геттер читается из кадрового
        // цикла текста песни, а Lighten → Mix → 4×Lerp каждый раз — лишняя работа.
        // Палитра неизменяема после создания, поэтому ленивое значение безопасно:
        // при гонке двух потоков оба посчитают один и тот же цвет.
        private Color? _accentLight;

        /// <summary>Осветлённый акцент — обводка/свечение текста песни.</summary>
        public Color AccentLight
        {
            get
            {
                if (_accentLight is { } cached)
                    return cached;

                var computed = CoverPaletteFactory.Lighten(Accent, 0.35);
                _accentLight = computed;
                return computed;
            }
        }

        public bool Equals(CoverPalette other)
        {
            if (other is null)
                return false;

            return BackgroundTop == other.BackgroundTop
                && BackgroundBottom == other.BackgroundBottom
                && PaneBackground == other.PaneBackground
                && PrimaryText == other.PrimaryText
                && SecondaryText == other.SecondaryText
                && Accent == other.Accent
                && Divider == other.Divider
                && Scrim == other.Scrim;
        }

        public override bool Equals(object obj) => Equals(obj as CoverPalette);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                hash = hash * 31 + BackgroundTop.GetHashCode();
                hash = hash * 31 + BackgroundBottom.GetHashCode();
                hash = hash * 31 + PaneBackground.GetHashCode();
                hash = hash * 31 + PrimaryText.GetHashCode();
                hash = hash * 31 + SecondaryText.GetHashCode();
                hash = hash * 31 + Accent.GetHashCode();
                hash = hash * 31 + Divider.GetHashCode();
                hash = hash * 31 + Scrim.GetHashCode();
                return hash;
            }
        }
    }

    /// <summary>
    /// Преобразует цвета, найденные анализатором обложки, в готовую палитру
    /// <see cref="CoverPalette"/>.
    /// </summary>
    public static class CoverPaletteFactory
    {
        // Тёмный фон окна должен оставаться тёмным: текст песни и меню рассчитаны
        // на светлые цвета поверх затемнённой обложки.
        private const double MaxBackgroundLightness = 0.24;
        private const double MinBackgroundLightness = 0.04;

        /// <summary>
        /// Строит палитру по цветам обложки.
        /// <para>
        /// Оттенок (hue) берётся от доминирующего цвета — он формирует «настроение»
        /// обложки; насыщенность и светлота акцента — от самого насыщенного, он даёт
        /// «жизнь». Раньше акцент и фон считались от разных цветов, и палитра
        /// разъезжалась по оттенку (фон зелёный, акцент — фиолетовый).
        /// </para>
        /// </summary>
        /// <param name="accentColor">Самый насыщенный цвет (AccentColorAnalyzer), может быть пустым.</param>
        /// <param name="dominantColor">Самый частый цвет (ColorWeightAnalyzer), может быть пустым.</param>
        /// <param name="coverBrightness">
        /// Средняя яркость обложки 0..1 (может быть пустым — тогда считается по dominant).
        /// Чем светлее обложка, тем слабее затемнение: иначе окно превращается в чёрную плиту.
        /// </param>
        public static CoverPalette Create(Color? accentColor, Color? dominantColor, double? coverBrightness = null)
        {
            if (accentColor is not { } accent && dominantColor is not { } dominant)
                return CoverPalette.Default;

            var baseColor = dominantColor ?? accentColor!.Value;
            var accentSource = accentColor ?? dominantColor!.Value;

            ToHsl(baseColor, out var baseHue, out var baseSat, out var baseLight);
            ToHsl(accentSource, out _, out var accentSat, out var accentLight);

            // Акцент: если обложка почти серая — берём цвет системы, иначе он будет «грязным».
            Color accentOut;
            if (GetSaturation(accentSource) < 0.18 && GetSaturation(baseColor) < 0.18)
            {
                accentOut = GetSystemAccent();
            }
            else
            {
                // Оттенок — от доминирующего, насыщенность/светлота — от насыщенного.
                accentOut = FromHsl(
                    baseHue,
                    Math.Clamp(accentSat, 0.45, 0.85),
                    Math.Clamp(accentLight, 0.42, 0.62),
                    255);
            }

            var backgroundTop = AdjustLightness(Saturate(baseColor, 0.55), MaxBackgroundLightness);
            var backgroundBottom = AdjustLightness(Saturate(baseColor, 0.7), MinBackgroundLightness);

            // Текст окрашивается оттенком акцента, но контраст подбирается по WCAG.
            var primaryText = EnsureReadableOn(AdjustLightness(Saturate(accentOut, 0.55), 0.82), backgroundTop);
            var secondaryText = WithAlpha(primaryText, 0.72);

            // Панели — производные от фона, а не от «сырого» dominant: панель должна
            // выглядеть как часть градиента, а не как отдельная плитка.
            var paneBackground = WithAlpha(
                FromHsl(baseHue, Math.Clamp(baseSat, 0.35, 0.6), 0.14, 255), 0.82);

            // Разделитель — от фона (не от текста): на светлой палитре белый разделитель невидим.
            var divider = WithAlpha(AdjustLightness(backgroundTop, 0.55), 0.20);

            // Затемнение: яркую обложку нужно гасить сильнее, тёмную — почти не трогать.
            var brightness = coverBrightness ?? GetLuminance(baseColor);
            var scrimAlpha = Math.Clamp(0.72 - 0.30 * brightness, 0.45, 0.80);

            return new CoverPalette
            {
                BackgroundTop = backgroundTop,
                BackgroundBottom = backgroundBottom,
                PaneBackground = paneBackground,
                PrimaryText = primaryText,
                SecondaryText = secondaryText,
                Accent = accentOut,
                Divider = divider,
                Scrim = WithAlpha(AdjustLightness(baseColor, 0.06), scrimAlpha),
            };
        }

        /// <summary>Цвет текста (белый/чёрный), который читается на данном фоне.</summary>
        public static Color PickContrastingText(Color background)
            => GetLuminance(background) > 0.55 ? Colors.Black : Colors.White;

        /// <summary>Минимальный контраст текста (WCAG AA для обычного текста).</summary>
        private const double MinTextContrast = 4.5;

        /// <summary>
        /// Делает цвет текста читаемым на фоне: сохраняет оттенок, но подбирает
        /// светлоту до достижения контраста по WCAG (≥ 4.5:1).
        /// <para>
        /// Раньше светлота просто «прибивалась» к 0.80 — на этом уровне цвет обложки
        /// выбеливался, а контраст на светлых палитрах всё равно не гарантировался.
        /// </para>
        /// </summary>
        public static Color EnsureReadableOn(Color text, Color background)
        {
            ToHsl(text, out var h, out var s, out var l);

            // Если оттенок почти отсутствует — не делаем текст серым.
            if (s < 0.28)
                s = 0.28;

            var backgroundLuminance = GetLuminance(background);

            // Светлый фон → текст темним, тёмный → светлим.
            var direction = backgroundLuminance > 0.5 ? -1 : 1;

            // Первое приближение: стартуем от «читаемой» светлоты и идём к контрасту.
            if (direction > 0 && l < 0.70) l = 0.70;
            if (direction < 0 && l > 0.30) l = 0.30;

            const int maxIterations = 14;
            const double step = 0.035;

            for (var i = 0; i < maxIterations; i++)
            {
                var candidate = FromHsl(h, s, Math.Clamp(l, 0, 1), 255);
                if (ContrastRatio(candidate, background) >= MinTextContrast)
                    return candidate;

                l = Math.Clamp(l + step * direction, 0, 1);
            }

            // Крайний случай: чистый белый/чёрный гарантированно читается на тёмном/светлом фоне.
            return direction > 0 ? Colors.White : Colors.Black;
        }

        /// <summary>Контраст двух цветов по WCAG 2.1 (1:1 … 21:1).</summary>
        public static double ContrastRatio(Color a, Color b)
        {
            var luminanceA = GetLuminance(a) + 0.05;
            var luminanceB = GetLuminance(b) + 0.05;
            return luminanceA > luminanceB ? luminanceA / luminanceB : luminanceB / luminanceA;
        }

        /// <summary>Линейное осветление цвета (0 — без изменений, 1 — белый).</summary>
        public static Color Lighten(Color color, double amount)
            => Mix(color, Colors.White, Clamp(amount));

        /// <summary>Линейное затемнение цвета (0 — без изменений, 1 — чёрный).</summary>
        public static Color Darken(Color color, double amount)
            => Mix(color, Colors.Black, Clamp(amount));

        /// <summary>Линейная интерполяция между двумя цветами.</summary>
        public static Color Mix(Color from, Color to, double progress)
        {
            progress = Clamp(progress);

            return Color.FromArgb(
                Lerp(from.A, to.A, progress),
                Lerp(from.R, to.R, progress),
                Lerp(from.G, to.G, progress),
                Lerp(from.B, to.B, progress));
        }

        /// <summary>Копия цвета с другой альфой (0..1).</summary>
        public static Color WithAlpha(Color color, double alpha)
            => Color.FromArgb((byte)Math.Round(Clamp(alpha) * 255), color.R, color.G, color.B);

        #region Color math

        private static byte Lerp(byte from, byte to, double progress)
            => (byte)Math.Round(from + (to - from) * progress);

        private static double Clamp(double value) => Math.Clamp(value, 0d, 1d);

        /// <summary>Относительная яркость по WCAG (0 — чёрный, 1 — белый).</summary>
        private static double GetLuminance(Color color)
        {
            static double Channel(byte value)
            {
                var c = value / 255d;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
        }

        private static double GetSaturation(Color color)
        {
            var r = color.R / 255d;
            var g = color.G / 255d;
            var b = color.B / 255d;

            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));

            return max <= 0 ? 0 : (max - min) / max;
        }

        /// <summary>Приводит цвет к заданной «яркости» (HSL Lightness), сохраняя оттенок.</summary>
        private static Color AdjustLightness(Color color, double lightness)
        {
            ToHsl(color, out var h, out var s, out _);
            return FromHsl(h, s, Clamp(lightness), color.A);
        }

        /// <summary>Повышает насыщенность до заданной, чтобы фон не был серым.</summary>
        private static Color Saturate(Color color, double minSaturation)
        {
            ToHsl(color, out var h, out var s, out var l);
            return FromHsl(h, Math.Max(s, Clamp(minSaturation)), l, color.A);
        }

        private static void ToHsl(Color color, out double h, out double s, out double l)
        {
            var r = color.R / 255d;
            var g = color.G / 255d;
            var b = color.B / 255d;

            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var delta = max - min;

            l = (max + min) / 2d;
            s = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * l - 1));

            if (delta == 0)
                h = 0;
            else if (max == r)
                h = 60 * (((g - b) / delta) % 6);
            else if (max == g)
                h = 60 * ((b - r) / delta + 2);
            else
                h = 60 * ((r - g) / delta + 4);

            if (h < 0)
                h += 360;
        }

        private static Color FromHsl(double h, double s, double l, byte alpha)
        {
            var c = (1 - Math.Abs(2 * l - 1)) * s;
            var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
            var m = l - c / 2;

            var (r, g, b) = h switch
            {
                < 60 => (c, x, 0d),
                < 120 => (x, c, 0d),
                < 180 => (0d, c, x),
                < 240 => (0d, x, c),
                < 300 => (x, 0d, c),
                _ => (c, 0d, x),
            };

            return Color.FromArgb(
                alpha,
                (byte)Math.Round(Clamp(r + m) * 255),
                (byte)Math.Round(Clamp(g + m) * 255),
                (byte)Math.Round(Clamp(b + m) * 255));
        }

        private static Color GetSystemAccent()
        {
            try
            {
                return new UISettings().GetColorValue(UIColorType.Accent);
            }
            catch
            {
                return CoverPalette.Default.Accent;
            }
        }

        #endregion
    }
}

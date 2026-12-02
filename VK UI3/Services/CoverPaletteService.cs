using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using VK_UI3.Services.Theme;
using Windows.UI;

namespace VK_UI3.Services
{
    /// <summary>
    /// Хранит палитры, вычисленные по обложкам треков, и умеет плавно применять их к элементам.
    /// <para>
    /// Сама палитра считается анализатором DevWinUI (<c>ColorAnalyzer</c>) — он работает
    /// в окне плеера, где есть реальный <c>CoverImage</c>. Этот сервис лишь кэширует результат
    /// по URL обложки (повторный трек — мгновенная палитра без повторного анализа)
    /// и предоставляет общий хелпер анимации цветов.
    /// </para>
    /// </summary>
    public static class CoverPaletteService
    {
        // Небольшой LRU-кэш: палитра одного трека — 8 байт * 8 цветов, ограничение по памяти не критично.
        private const int MaxCachedPalettes = 48;

        private static readonly Dictionary<string, CoverPalette> PaletteCache = new();
        private static readonly List<string> Order = new();

        /// <summary>Последняя применённая палитра (для новых элементов окна).</summary>
        public static CoverPalette Current { get; private set; } = CoverPalette.Default;

        /// <summary>Палитра изменилась (подписка для меню/страницы текста).</summary>
        public static event EventHandler<CoverPalette> PaletteChanged;

        /// <summary>Возвращает закэшированную палитру по URL обложки (или null).</summary>
        public static CoverPalette GetCached(string coverUrl)
        {
            if (string.IsNullOrEmpty(coverUrl))
                return null;

            return PaletteCache.TryGetValue(coverUrl, out var palette) ? palette : null;
        }

        /// <summary>Кэширует палитру для URL обложки.</summary>
        public static void Cache(string coverUrl, CoverPalette palette)
        {
            if (string.IsNullOrEmpty(coverUrl) || palette == null)
                return;

            if (!PaletteCache.ContainsKey(coverUrl))
            {
                Order.Add(coverUrl);
                if (Order.Count > MaxCachedPalettes)
                {
                    var oldest = Order[0];
                    Order.RemoveAt(0);
                    PaletteCache.Remove(oldest);
                }
            }

            PaletteCache[coverUrl] = palette;
        }

        /// <summary>Публикует палитру как текущую и уведомляет подписчиков.</summary>
        public static void Publish(CoverPalette palette, string coverUrl = null)
        {
            if (palette == null)
                return;

            Cache(coverUrl, palette);

            if (palette.Equals(Current))
                return;

            Current = palette;
            PaletteChanged?.Invoke(null, palette);
        }

        /// <summary>Сброс к палитре по умолчанию (окно закрыто, обложки нет).</summary>
        public static void Reset()
        {
            Current = CoverPalette.Default;
        }

        #region Application helpers

        /// <summary>
        /// Плавно перекрашивает <see cref="SolidColorBrush"/> в новый цвет.
        /// <para>
        /// <c>SolidColorBrush.Color</c> не анимируется Composition-ом напрямую, а Storyboard
        /// в коде без TargetName не работает — поэтому интерполируем вручную коротким циклом
        /// (тот же приём, что у <c>FullScreenTabHost.AnimateTabsMargin</c>).
        /// </para>
        /// </summary>
        public static async Task AnimateColorAsync(SolidColorBrush brush, Color to,
            TimeSpan duration, uint generation, Func<uint, bool> isCurrent)
        {
            if (brush == null)
                return;

            var from = brush.Color;

            if (duration <= TimeSpan.Zero || from == to)
            {
                brush.Color = to;
                return;
            }

            await AnimateOnRenderingAsync(duration, generation, isCurrent,
                progress => TrySetColor(brush, CoverPaletteFactory.Mix(from, to, progress)));

            // Финальный цвет выставляем точно (без накопленной ошибки интерполяции).
            if (isCurrent == null || isCurrent(generation))
                TrySetColor(brush, to);
        }

        /// <summary>
        /// Прогоняет анимацию по кадрам <see cref="CompositionTarget.Rendering"/>
        /// вместо цикла с <c>Task.Delay(16)</c>.
        /// <para>
        /// Раньше на одну смену трека приходилось 6 кистей × 26 шагов = 156
        /// <c>await Task.Delay(16)</c> в UI-контексте, и шаги не совпадали с
        /// частотой монитора (16 мс ≠ 1/60 с) — цвета «подёргивались». Теперь
        /// все кисти обновляются ровно раз в кадр, синхронно с отрисовкой.
        /// </para>
        /// </summary>
        /// <param name="apply">Получает прогресс 0..1 и применяет цвет к своей кисти.</param>
        private static Task AnimateOnRenderingAsync(TimeSpan duration, uint generation,
            Func<uint, bool> isCurrent, Action<double> apply)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var totalMs = duration.TotalMilliseconds;
            var stopwatch = Stopwatch.StartNew();

            EventHandler<object>? handler = null;
            handler = (_, _) =>
            {
                // Более новая анимация отменила эту — прекращаем, ничего не трогая.
                if (isCurrent != null && !isCurrent(generation))
                {
                    Detach();
                    tcs.TrySetResult(false);
                    return;
                }

                var progress = Math.Clamp(stopwatch.Elapsed.TotalMilliseconds / totalMs, 0d, 1d);
                apply(EaseOut(progress));

                if (progress >= 1d)
                {
                    Detach();
                    tcs.TrySetResult(true);
                }
            };

            void Detach()
            {
                CompositionTarget.Rendering -= handler;
            }

            CompositionTarget.Rendering += handler;
            return tcs.Task;
        }

        /// <summary>Плавное замедление к концу анимации (ease-out cubic).</summary>
        private static double EaseOut(double t) => 1 - Math.Pow(1 - t, 3);

        /// <summary>
        /// Устанавливает цвет кисти. Кисть может оказаться недоступной для записи
        /// (например, объявлена в XAML-ресурсе и уже используется как Frozen/системная) —
        /// тогда изменение пропускается вместо падения приложения.
        /// </summary>
        public static bool TrySetColor(SolidColorBrush brush, Color color)
        {
            if (brush == null)
                return false;

            try
            {
                brush.Color = color;
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[CoverPaletteService] Цвет кисти не применён: {ex.Message}");
                return false;
            }
        }

        /// <summary>Создаёт кисть и сразу выставляет цвет (без анимации).</summary>
        public static SolidColorBrush CreateBrush(Color color) => new SolidColorBrush(color);

        /// <summary>
        /// Обновляет градиент фона окна: те же точки остановки, новые цвета.
        /// </summary>
        public static void ApplyGradient(LinearGradientBrush brush, Color top, Color bottom)
        {
            if (brush == null || brush.GradientStops.Count < 2)
                return;

            brush.GradientStops[0].Color = top;
            brush.GradientStops[brush.GradientStops.Count - 1].Color = bottom;
        }

        /// <summary>
        /// Плавно переводит градиент фона окна к новым цветам (интерполяция крайних точек).
        /// </summary>
        public static async Task AnimateGradientAsync(LinearGradientBrush brush, Color top, Color bottom,
            TimeSpan duration, uint generation, Func<uint, bool> isCurrent)
        {
            if (brush == null || brush.GradientStops.Count < 2)
                return;

            var topStop = brush.GradientStops[0];
            var bottomStop = brush.GradientStops[brush.GradientStops.Count - 1];

            var fromTop = topStop.Color;
            var fromBottom = bottomStop.Color;

            if (duration <= TimeSpan.Zero || (fromTop == top && fromBottom == bottom))
            {
                topStop.Color = top;
                bottomStop.Color = bottom;
                return;
            }

            await AnimateOnRenderingAsync(duration, generation, isCurrent, progress =>
            {
                topStop.Color = CoverPaletteFactory.Mix(fromTop, top, progress);
                bottomStop.Color = CoverPaletteFactory.Mix(fromBottom, bottom, progress);
            });

            if (isCurrent == null || isCurrent(generation))
            {
                topStop.Color = top;
                bottomStop.Color = bottom;
            }
        }

        #endregion
    }
}

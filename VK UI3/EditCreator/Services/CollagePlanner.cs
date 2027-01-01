using System;
using System.Collections.Generic;
using VK_UI3.EditCreator.Models;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Одна карточка коллажа на таймлайне: какой элемент показывать,
    /// с какого момента и как долго.
    /// </summary>
    public sealed class CollageCard
    {
        /// <summary>Индекс элемента в списке <see cref="CollageItem"/>.</summary>
        public int ItemIndex { get; init; }

        /// <summary>Начало показа (секунды от начала фрагмента).</summary>
        public double StartSeconds { get; init; }

        /// <summary>Длительность показа (секунды).</summary>
        public double DurationSeconds { get; init; }

        public double EndSeconds => StartSeconds + DurationSeconds;

        /// <summary>
        /// Дополнительное время жизни карточки в дожде: она не исчезает в конце
        /// слота, а падает, пока полностью не уйдёт за нижний край кадра.
        /// </summary>
        public const double RainTailSeconds = 1.2;

        /// <summary>Сколько карточка ещё видна после конца слота (секунды).</summary>
        public double TailSeconds { get; init; }

        /// <summary>Момент, когда карточка окончательно пропадает с экрана.</summary>
        public double VisibleEndSeconds => EndSeconds + TailSeconds;

        /// <summary>Стиль появления карточки.</summary>
        public CollageEnterStyle EnterStyle { get; init; }

        /// <summary>Визуальный стиль оформления этой карточки.</summary>
        public CollageStyle Style { get; init; }

        /// <summary>Порядковый номер карточки — задаёт раскладку и «случайность».</summary>
        public int Slot { get; init; }

        /// <summary>Средняя энергия музыки на отрезке карточки (0..1).</summary>
        public float Energy { get; init; }
    }

    /// <summary>
    /// Таймлайн коллажа: последовательность карточек, привязанная к музыке.
    /// </summary>
    public sealed class CollageTimeline
    {
        public List<CollageCard> Cards { get; } = new();

        /// <summary>Музыкальные акценты (секунды от начала фрагмента) — для вспышек.</summary>
        public List<double> Beats { get; } = new();

        public double DurationSeconds { get; set; }

        /// <summary>Карточки, видимые в момент <paramref name="t"/> (секунды от начала фрагмента).</summary>
        public IEnumerable<CollageCard> CardsAt(double t)
        {
            for (int i = 0; i < Cards.Count; i++)
            {
                var c = Cards[i];
                if (t >= c.StartSeconds && t < c.VisibleEndSeconds)
                    yield return c;
            }
        }
    }

    /// <summary>
    /// Планировщик коллажа: разбирает огибающую трека (биты, онсеты, амплитуду)
    /// и выбирает удачные моменты для появления/смены карточек.
    /// </summary>
    public static class CollagePlanner
    {
        public static CollageTimeline Plan(
            IReadOnlyList<CollageItem> items,
            double durationSeconds,
            AudioEnvelope envelope,
            CollageSettings settings)
        {
            var timeline = new CollageTimeline { DurationSeconds = durationSeconds };

            if (items == null || items.Count == 0 || durationSeconds <= 0.1)
                return timeline;

            settings ??= new CollageSettings();

            // Количество слотов определяется ритмом музыки (биты, амплитуда),
            // а не числом добавленных файлов — иначе на больших наборах
            // карточки начинают мелькать слишком быстро.
            var cuts = BuildCutPoints(durationSeconds, envelope, settings);
            if (cuts.Count < 2)
                return timeline;

            // Детерминированный порядок показа, чтобы результат был воспроизводимым.
            var order = BuildOrder(items.Count, settings.RandomSeed);

            // Перекрытие: новая карточка «влетает», пока предыдущая ещё на экране.
            double overlap = settings.MaxConcurrent > 1
                ? Math.Min(Math.Max(0.05, settings.EnterSeconds) * 0.75, 0.6)
                : 0.0;

            int cardIndex = 0;

            for (int i = 0; i < cuts.Count - 1; i++)
            {
                double start = cuts[i];
                double end = cuts[i + 1];
                if (end - start < 0.25)
                    continue;

                double cardStart = i > 0 ? Math.Max(0, start - overlap) : start;
                double cardDuration = Math.Max(0.3, end - cardStart);

                var enterStyle = PickStyle(settings, cardIndex);

                timeline.Cards.Add(new CollageCard
                {
                    ItemIndex = order[cardIndex % order.Length],
                    StartSeconds = cardStart,
                    DurationSeconds = cardDuration,
                    EnterStyle = enterStyle,
                    Style = PickVisualStyle(settings, cardIndex),
                    Slot = cardIndex,
                    Energy = envelope?.AverageEnergy(start, end) ?? 0f,

                    // В дожде карточка не исчезает в конце слота — она падает,
                    // пока полностью не уйдёт за кадр.
                    TailSeconds = enterStyle == CollageEnterStyle.PhotoRain
                        ? CollageCard.RainTailSeconds
                        : 0.0
                });

                cardIndex++;
            }

            // Акценты для вспышек на кадре.
            if (envelope?.Beats != null)
                timeline.Beats.AddRange(envelope.Beats);

            return timeline;
        }

        /// <summary>
        /// Строит точки смены карточек: приоритет у битов, где амплитуда выше порога.
        /// Слишком длинные отрезки дробятся, слишком короткие — склеиваются.
        /// </summary>
        private static List<double> BuildCutPoints(
            double duration,
            AudioEnvelope envelope,
            CollageSettings settings)
        {
            double min = Math.Max(0.5, settings.MinCardSeconds);
            double max = Math.Max(min, settings.MaxCardSeconds);
            float threshold = (float)Math.Clamp(settings.EnergyThreshold, 0.0, 1.0);

            var raw = new List<double> { 0 };

            if (settings.BeatSync && envelope?.Beats != null && envelope.Beats.Count > 0)
            {
                // Сортируем биты по силе онсета — сначала самые сильные акценты,
                // чтобы смена кадра попадала именно на громкие удары.
                var candidates = new List<(double Time, float Strength)>();

                foreach (var beat in envelope.Beats)
                {
                    if (beat < min || beat > duration - 0.3)
                        continue;

                    float strength = envelope.OnsetAt(beat);
                    if (strength < threshold)
                        continue;

                    candidates.Add((beat, strength));
                }

                candidates.Sort((a, b) => b.Strength.CompareTo(a.Strength));

                var chosen = new List<double>();
                foreach (var (time, _) in candidates)
                {
                    bool tooClose = false;
                    foreach (var c in chosen)
                    {
                        if (Math.Abs(c - time) < min)
                        {
                            tooClose = true;
                            break;
                        }
                    }

                    if (tooClose)
                        continue;

                    chosen.Add(time);
                }

                chosen.Sort();
                raw.AddRange(chosen);
            }

            // Если битов не нашлось (тихий трек, нет онсетов) — режем по волнам
            // амплитуды: берём локальные максимумы RMS. Так смена карточек всё
            // равно привязана к музыке, а не к количеству файлов.
            if (raw.Count < 2 && envelope?.Rms != null && envelope.Rms.Length > 0)
            {
                double window = Math.Max(0.02, envelope.WindowMs / 1000.0);
                int step = Math.Max(1, (int)Math.Round(min / window));

                var peaks = new List<(double Time, float Strength)>();
                for (int i = step; i < envelope.Rms.Length - step; i++)
                {
                    float v = envelope.Rms[i];
                    if (v < threshold)
                        continue;

                    bool isPeak = true;
                    for (int k = i - step; k <= i + step; k++)
                    {
                        if (k == i || k < 0 || k >= envelope.Rms.Length)
                            continue;

                        if (envelope.Rms[k] > v)
                        {
                            isPeak = false;
                            break;
                        }
                    }

                    if (!isPeak)
                        continue;

                    double t = i * window;
                    if (t < min || t > duration - 0.3)
                        continue;

                    peaks.Add((t, v));
                }

                peaks.Sort((a, b) => b.Strength.CompareTo(a.Strength));

                var chosenPeaks = new List<double>();
                foreach (var (time, _) in peaks)
                {
                    bool tooClose = false;
                    foreach (var c in chosenPeaks)
                    {
                        if (Math.Abs(c - time) < min)
                        {
                            tooClose = true;
                            break;
                        }
                    }

                    if (tooClose)
                        continue;

                    chosenPeaks.Add(time);
                }

                chosenPeaks.Sort();
                raw.AddRange(chosenPeaks);
            }

            // Дробим слишком длинные отрезки.
            var cuts = new List<double> { 0 };
            for (int i = 1; i < raw.Count; i++)
            {
                double prev = cuts[cuts.Count - 1];
                double next = raw[i];

                while (next - prev > max)
                {
                    prev += max;
                    cuts.Add(prev);
                }

                cuts.Add(next);
            }

            // Хвост.
            while (duration - cuts[cuts.Count - 1] > max)
                cuts.Add(cuts[cuts.Count - 1] + max);

            cuts.Add(duration);

            return cuts;
        }

        /// <summary>Детерминированная перестановка индексов элементов.</summary>
        private static int[] BuildOrder(int count, int seed)
        {
            var order = new int[count];
            for (int i = 0; i < count; i++)
                order[i] = i;

            var random = new Random(seed);
            for (int i = count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }

            return order;
        }

        /// <summary>
        /// Выбирает визуальный стиль для карточки: один на всех, по кругу или случайно.
        /// </summary>
        private static CollageStyle PickVisualStyle(CollageSettings settings, int index)
        {
            if (settings.StyleMode == CollageStyleMode.Fixed)
                return settings.Style;

            var all = (CollageStyle[])Enum.GetValues(typeof(CollageStyle));

            // Фильтр: только разрешённые пользователем стили.
            if (settings.AllowedStyles != null && settings.AllowedStyles.Count > 0)
            {
                var filtered = new List<CollageStyle>();
                foreach (var s in all)
                {
                    if (settings.AllowedStyles.Contains(s))
                        filtered.Add(s);
                }

                if (filtered.Count > 0)
                    all = filtered.ToArray();
            }

            if (settings.StyleMode == CollageStyleMode.Cycle)
            {
                // Начинаем с выбранного стиля и идём по кругу.
                int start = Array.IndexOf(all, settings.Style);
                if (start < 0) start = 0;
                return all[(start + index) % all.Length];
            }

            // Random: детерминированный выбор по индексу карточки.
            int hash = settings.RandomSeed * 31 + index * 17;
            return all[Math.Abs(hash) % all.Length];
        }

        private static CollageEnterStyle PickStyle(CollageSettings settings, int index)
        {
            // Режимы «дождь из фотографий» и «куча» включаются отдельными
            // переключателями и полностью заменяют обычные анимации появления.
            if (settings.PileEnabled)
                return CollageEnterStyle.Pile;

            if (settings.RainEnabled)
                return CollageEnterStyle.PhotoRain;

            if (settings.EnterStyle != CollageEnterStyle.Random)
                return settings.EnterStyle;

            var variants = new List<CollageEnterStyle>
            {
                CollageEnterStyle.Drop,
                CollageEnterStyle.Slide,
                CollageEnterStyle.Pop,
                CollageEnterStyle.Flip,
                CollageEnterStyle.Zoom,
                CollageEnterStyle.Spin,
                CollageEnterStyle.Rise,
                CollageEnterStyle.Swing,
                CollageEnterStyle.Toss,
            };

            // Фильтр: только разрешённые пользователем анимации.
            if (settings.AllowedEnterStyles != null && settings.AllowedEnterStyles.Count > 0)
            {
                var filtered = new List<CollageEnterStyle>();
                foreach (var v in variants)
                {
                    if (settings.AllowedEnterStyles.Contains(v))
                        filtered.Add(v);
                }

                if (filtered.Count > 0)
                    variants = filtered;
            }

            // Детерминированный «случайный» выбор по индексу карточки.
            int hash = settings.RandomSeed * 31 + index * 17;
            return variants[Math.Abs(hash) % variants.Count];
        }
    }
}

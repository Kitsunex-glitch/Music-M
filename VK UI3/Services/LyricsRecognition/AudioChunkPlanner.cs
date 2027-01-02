using System;
using System.Collections.Generic;
using VK_UI3.EditCreator.Services;

namespace VK_UI3.Services.LyricsRecognition
{
    /// <summary>Фрагмент трека для распознавания.</summary>
    public sealed class AudioChunk
    {
        public double StartSeconds { get; init; }

        public double EndSeconds { get; init; }

        /// <summary>Средняя энергия фрагмента (0..1) — для диагностики.</summary>
        public float Energy { get; init; }

        public double DurationSeconds => EndSeconds - StartSeconds;
    }

    /// <summary>
    /// Разбивает трек на фрагменты для распознавания, опираясь на огибающую амплитуд.
    /// <para>
    /// Ключевое свойство: фрагменты <b>плотно покрывают весь трек</b> — конец одного
    /// совпадает с началом следующего, ни один участок не выбрасывается. Границы
    /// выбираются в самых тихих местах (паузы/проигрыши), чтобы не разрезать слова.
    /// </para>
    /// </summary>
    public static class AudioChunkPlanner
    {
        /// <summary>Максимальная длина одного фрагмента (Whisper работает окнами по 30 с).</summary>
        public const double MaxChunkSeconds = 28.0;

        /// <summary>Минимальная длина фрагмента — мельче резать смысла нет.</summary>
        public const double MinChunkSeconds = 6.0;

        /// <summary>
        /// Планирует фрагменты. Возвращает список, покрывающий [0, duration] без пропусков.
        /// </summary>
        public static List<AudioChunk> Plan(
            AudioEnvelope envelope,
            double durationSeconds,
            double maxChunkSeconds = MaxChunkSeconds,
            double minChunkSeconds = MinChunkSeconds)
        {
            var chunks = new List<AudioChunk>();

            if (durationSeconds <= 0)
                return chunks;

            if (maxChunkSeconds <= 0)
                maxChunkSeconds = MaxChunkSeconds;

            if (minChunkSeconds <= 0 || minChunkSeconds >= maxChunkSeconds)
                minChunkSeconds = Math.Min(MinChunkSeconds, maxChunkSeconds / 2);

            // Короткий трек — один фрагмент.
            if (durationSeconds <= maxChunkSeconds)
            {
                chunks.Add(new AudioChunk
                {
                    StartSeconds = 0,
                    EndSeconds = durationSeconds,
                    Energy = envelope?.AverageEnergy(0, durationSeconds) ?? 0f
                });
                return chunks;
            }

            double cursor = 0;

            while (cursor < durationSeconds - 1e-6)
            {
                double remaining = durationSeconds - cursor;

                // Остаток уже не превышает максимум — забираем его целиком.
                if (remaining <= maxChunkSeconds)
                {
                    chunks.Add(new AudioChunk
                    {
                        StartSeconds = cursor,
                        EndSeconds = durationSeconds,
                        Energy = envelope?.AverageEnergy(cursor, durationSeconds) ?? 0f
                    });
                    break;
                }

                double idealEnd = cursor + maxChunkSeconds;
                double searchFrom = cursor + minChunkSeconds;
                double searchTo = idealEnd;

                double splitAt = FindQuietestPoint(envelope, searchFrom, searchTo, idealEnd);

                // Страховка: граница обязана быть строго внутри и не создавать «огрызок».
                if (splitAt <= cursor + 0.5)
                    splitAt = idealEnd;

                if (splitAt > durationSeconds)
                    splitAt = durationSeconds;

                chunks.Add(new AudioChunk
                {
                    StartSeconds = cursor,
                    EndSeconds = splitAt,
                    Energy = envelope?.AverageEnergy(cursor, splitAt) ?? 0f
                });

                cursor = splitAt;
            }

            return NormalizeCoverage(chunks, durationSeconds);
        }

        /// <summary>
        /// Гарантирует, что фрагменты плотно покрывают весь трек: первый начинается с 0,
        /// последний заканчивается на длительности, а конец каждого совпадает с началом
        /// следующего. Любой разрыв/нахлёст исправляется — ни один участок не теряется.
        /// </summary>
        private static List<AudioChunk> NormalizeCoverage(List<AudioChunk> chunks, double durationSeconds)
        {
            if (chunks == null || chunks.Count == 0)
                return chunks ?? new List<AudioChunk>();

            var result = new List<AudioChunk>(chunks.Count);

            double cursor = 0;

            for (int i = 0; i < chunks.Count; i++)
            {
                var chunk = chunks[i];

                double start = cursor;
                double end = i == chunks.Count - 1 ? durationSeconds : chunk.EndSeconds;

                // Конец не может быть раньше начала и не должен выходить за трек.
                if (end <= start)
                    end = Math.Min(durationSeconds, start + 0.5);

                if (end > durationSeconds)
                    end = durationSeconds;

                if (end <= start)
                    break;

                result.Add(new AudioChunk
                {
                    StartSeconds = start,
                    EndSeconds = end,
                    Energy = chunk.Energy
                });

                cursor = end;
            }

            // Если из-за округлений хвост трека остался непокрытым — добавляем его.
            if (cursor < durationSeconds - 1e-6)
            {
                result.Add(new AudioChunk
                {
                    StartSeconds = cursor,
                    EndSeconds = durationSeconds,
                    Energy = 0f
                });
            }

            return result;
        }

        /// <summary>
        /// Ищет самое тихое место в окне [from, to]. Если тишины нет — возвращает
        /// <paramref name="fallback"/> (жёсткая граница по максимальной длине).
        /// </summary>
        private static double FindQuietestPoint(AudioEnvelope envelope, double from, double to, double fallback)
        {
            if (envelope == null || envelope.Rms.Length == 0 || to <= from)
                return fallback;

            int windowMs = envelope.WindowMs > 0 ? envelope.WindowMs : 20;
            int a = Math.Clamp((int)(from * 1000.0 / windowMs), 0, envelope.Rms.Length - 1);
            int b = Math.Clamp((int)(to * 1000.0 / windowMs), a, envelope.Rms.Length - 1);

            if (b <= a)
                return fallback;

            // Сглаживаем энергию по 5 окнам (~100 мс), чтобы не привязаться к случайному
            // нулю внутри слова. Ищем минимум сглаженной энергии.
            const int smoothRadius = 2;
            float bestEnergy = float.MaxValue;
            int bestIndex = -1;

            for (int i = a; i <= b; i++)
            {
                float sum = 0;
                int count = 0;

                for (int k = i - smoothRadius; k <= i + smoothRadius; k++)
                {
                    if (k < 0 || k >= envelope.Rms.Length)
                        continue;

                    sum += envelope.Rms[k];
                    count++;
                }

                if (count == 0)
                    continue;

                float energy = sum / count;

                // Небольшой штраф за удалённость от идеальной границы: при равной
                // тишине предпочитаем резать ближе к maxChunkSeconds.
                double t = i * windowMs / 1000.0;
                float distancePenalty = (float)(Math.Abs(t - fallback) * 0.002);

                float score = energy + distancePenalty;

                if (score < bestEnergy)
                {
                    bestEnergy = score;
                    bestIndex = i;
                }
            }

            if (bestIndex < 0)
                return fallback;

            return bestIndex * windowMs / 1000.0;
        }

        /// <summary>
        /// Находит участки, где реально есть звук (выше адаптивного порога).
        /// Используется для выравнивания строк текста по музыке.
        /// </summary>
        public static List<(double Start, double End)> FindActiveRegions(
            AudioEnvelope envelope,
            double durationSeconds,
            float threshold = 0.12f,
            double minGapSeconds = 0.35)
        {
            var regions = new List<(double Start, double End)>();

            if (envelope == null || envelope.Rms.Length == 0 || durationSeconds <= 0)
                return regions;

            int windowMs = envelope.WindowMs > 0 ? envelope.WindowMs : 20;
            int total = Math.Min(envelope.Rms.Length, (int)(durationSeconds * 1000.0 / windowMs));

            bool inRegion = false;
            double regionStart = 0;
            double lastLoud = 0;

            for (int i = 0; i < total; i++)
            {
                double t = i * windowMs / 1000.0;
                bool loud = envelope.Rms[i] >= threshold;

                if (loud)
                {
                    if (!inRegion)
                    {
                        inRegion = true;
                        regionStart = t;
                    }

                    lastLoud = t;
                }
                else if (inRegion && t - lastLoud >= minGapSeconds)
                {
                    regions.Add((regionStart, lastLoud));
                    inRegion = false;
                }
            }

            if (inRegion)
                regions.Add((regionStart, lastLoud));

            return regions;
        }
    }
}

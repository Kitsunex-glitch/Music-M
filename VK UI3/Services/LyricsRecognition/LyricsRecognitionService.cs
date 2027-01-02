using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VK_UI3.Controls.BetterLyric;
using VK_UI3.EditCreator.Services;

namespace VK_UI3.Services.LyricsRecognition
{
    /// <summary>Этап распознавания — для отображения в UI.</summary>
    public enum RecognitionStage
    {
        Preparing,
        DownloadingAudio,
        AnalyzingAmplitude,
        Transcribing,
        Aligning,
        Done
    }

    /// <summary>Прогресс распознавания.</summary>
    public sealed class RecognitionProgress
    {
        public RecognitionStage Stage { get; init; }

        /// <summary>0..1.</summary>
        public double Fraction { get; init; }

        /// <summary>Текст для UI.</summary>
        public string Message { get; init; } = string.Empty;
    }

    /// <summary>Исключение с понятным пользователю текстом.</summary>
    public sealed class LyricsRecognitionException : Exception
    {
        public LyricsRecognitionException(string message) : base(message) { }

        public LyricsRecognitionException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Распознавание текста песни из аудио через Whisper.
    /// <para>
    /// Пайплайн: декодирование всего трека → огибающая амплитуд → разбиение на
    /// фрагменты по тихим местам (покрывается ВЕСЬ трек) → распознавание каждого
    /// фрагмента → склейка строк → выравнивание строк по амплитудам/онсетам →
    /// сборка <see cref="LyricData"/> с посимвольными слогами.
    /// </para>
    /// </summary>
    public static class LyricsRecognitionService
    {
        /// <summary>Минимальная длительность строки, мс.</summary>
        private const int MinLineDurationMs = 400;

        /// <summary>Максимальная длительность строки, мс (дальше режем).</summary>
        private const int MaxLineDurationMs = 9000;

        /// <summary>Максимальная длина строки в символах (дальше режем по словам).</summary>
        private const int MaxLineChars = 64;

        /// <summary>
        /// Распознаёт текст трека. Результат кэшируется по ключу трека.
        /// </summary>
        public static async Task<LyricData> RecognizeAsync(
            string audioUrl,
            string trackKey,
            double durationSeconds,
            IProgress<RecognitionProgress> progress,
            CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(audioUrl))
                throw new LyricsRecognitionException("Не удалось получить ссылку на аудио трека.");

            // ---- 1. Модель ----
            var modelId = WhisperModelManager.ResolveUsableModelId();
            if (modelId == null)
                throw new LyricsRecognitionException(
                    "Модель распознавания не скачана. Откройте настройки текста → «ИИ-распознавание» и скачайте модель.");

            var modelPath = WhisperModelManager.GetModelPath(modelId);
            if (string.IsNullOrEmpty(modelPath) || !System.IO.File.Exists(modelPath))
                throw new LyricsRecognitionException("Файл модели распознавания не найден. Скачайте модель заново.");

            // ---- 2. Кэш ----
            var cached = await LyricsRecognitionCache.TryReadAsync(trackKey, CancellationToken.None).ConfigureAwait(false);
            if (cached != null && cached.Lines.Count > 0)
            {
                progress?.Report(new RecognitionProgress
                {
                    Stage = RecognitionStage.Done,
                    Fraction = 1,
                    Message = "Текст взят из кэша"
                });

                return BuildLyricData(cached.Lines);
            }

            // ---- 3. Декодирование всего трека ----
            progress?.Report(new RecognitionProgress
            {
                Stage = RecognitionStage.DownloadingAudio,
                Fraction = 0,
                Message = "Декодирование аудио…"
            });

            var decodeProgress = new Progress<double>(p =>
            {
                progress?.Report(new RecognitionProgress
                {
                    Stage = RecognitionStage.DownloadingAudio,
                    Fraction = Math.Clamp(p, 0, 1) * 0.25,
                    Message = $"Декодирование аудио… {p * 100:0}%"
                });
            });

            DecodedAudio decoded;
            try
            {
                decoded = await WhisperAudioDecoder.DecodeAsync(audioUrl, decodeProgress, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new LyricsRecognitionException("Не удалось декодировать аудио трека: " + ex.Message, ex);
            }

            if (decoded.Samples.Length == 0)
                throw new LyricsRecognitionException("Аудио трека пустое — распознавать нечего.");

            double totalDuration = decoded.DurationSeconds;
            if (durationSeconds > 0 && Math.Abs(durationSeconds - totalDuration) > 1.0)
            {
                // Длительность из метаданных может отличаться — доверяем декодированному аудио.
                durationSeconds = totalDuration;
            }

            // ---- 4. Огибающая амплитуд ----
            progress?.Report(new RecognitionProgress
            {
                Stage = RecognitionStage.AnalyzingAmplitude,
                Fraction = 0.25,
                Message = "Анализ амплитуд…"
            });

            var envelope = await Task.Run(
                () => AudioEnvelope.Build(decoded.Samples, decoded.SampleRate, 1, 20)).ConfigureAwait(false);

            // ---- 5. Распознавание: весь трек целиком, одним проходом ----
            // Whisper сам режет аудио на 30-секундные окна, поэтому отдаём ему
            // полный PCM — так ни один участок трека не теряется.
            if (token.IsCancellationRequested)
                return null;

            progress?.Report(new RecognitionProgress
            {
                Stage = RecognitionStage.Transcribing,
                Fraction = 0.25,
                Message = "Распознавание…"
            });

            var transcribeProgress = new Progress<double>(p =>
            {
                progress?.Report(new RecognitionProgress
                {
                    Stage = RecognitionStage.Transcribing,
                    Fraction = 0.25 + Math.Clamp(p, 0, 1) * 0.65,
                    Message = $"Распознавание… {p * 100:0}%"
                });
            });

            List<WhisperSegment> segments = null;

            // До двух попыток: сбой не должен оставлять трек без текста.
            for (int attempt = 0; attempt < 2 && segments == null; attempt++)
            {
                try
                {
                    segments = await WhisperTranscriber
                        .TranscribeAsync(
                            modelPath,
                            decoded.Samples,
                            decoded.SampleRate,
                            0,
                            token,
                            transcribeProgress)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[LyricsRecognition] Попытка {attempt + 1} не удалась: {ex.Message}");
                }
            }

            if (segments == null)
                throw new LyricsRecognitionException("Не удалось распознать речь в треке.");

            System.Diagnostics.Debug.WriteLine(
                $"[LyricsRecognition] Распознан весь трек ({totalDuration:0.0} с), сегментов: {segments.Count}");

            if (segments.Count == 0)
                throw new LyricsRecognitionException("Речь в треке не распознана.");

            // ---- 7. Склейка и выравнивание ----
            progress?.Report(new RecognitionProgress
            {
                Stage = RecognitionStage.Aligning,
                Fraction = 0.92,
                Message = "Выравнивание строк по музыке…"
            });

            var lines = await Task.Run(
                () => BuildAlignedLines(segments, envelope, totalDuration)).ConfigureAwait(false);

            if (lines.Count == 0)
                throw new LyricsRecognitionException("Не удалось собрать строки текста.");

            // ---- 8. Кэш ----
            var cacheData = new CachedRecognition
            {
                ModelId = modelId,
                DurationSeconds = totalDuration,
                CreatedUtc = DateTime.UtcNow,
                Lines = lines.Select(l => new CachedLyricLine
                {
                    StartMs = l.StartMs,
                    EndMs = l.EndMs ?? l.StartMs + MinLineDurationMs,
                    Text = l.PrimaryText
                }).ToList()
            };

            await LyricsRecognitionCache.WriteAsync(trackKey, cacheData, CancellationToken.None).ConfigureAwait(false);

            progress?.Report(new RecognitionProgress
            {
                Stage = RecognitionStage.Done,
                Fraction = 1,
                Message = "Готово"
            });

            return new LyricData(lines);
        }

        /// <summary>
        /// Превращает сегменты Whisper в строки: режет слишком длинные сегменты,
        /// затем «примагничивает» начала строк к ближайшим музыкальным акцентам.
        /// </summary>
        private static List<LyricLine> BuildAlignedLines(
            List<WhisperSegment> segments,
            AudioEnvelope envelope,
            double totalDuration)
        {
            // 1. Нормализуем сегменты: сортировка, чистка, разбиение длинных.
            var raw = new List<(double Start, double End, string Text)>();

            foreach (var segment in segments.OrderBy(s => s.StartSeconds))
            {
                var text = CleanText(segment.Text);
                if (text.Length == 0)
                    continue;

                double start = Math.Max(0, segment.StartSeconds);
                double end = Math.Max(segment.EndSeconds, start + MinLineDurationMs / 1000.0);

                if (totalDuration > 0)
                    end = Math.Min(end, totalDuration);

                foreach (var part in SplitLongSegment(start, end, text))
                    raw.Add(part);
            }

            if (raw.Count == 0)
                return new List<LyricLine>();

            // 2. Убираем наложения и пустые строки.
            raw = RemoveOverlaps(raw);

            // 3. Выравнивание по амплитудам.
            var aligned = AlignToAmplitude(raw, envelope, totalDuration);

            // 4. Сборка LyricLine с посимвольными слогами.
            var result = new List<LyricLine>(aligned.Count);

            for (int i = 0; i < aligned.Count; i++)
            {
                var item = aligned[i];

                int startMs = (int)Math.Round(item.Start * 1000.0);
                int endMs = (int)Math.Round(item.End * 1000.0);

                if (endMs <= startMs)
                    endMs = startMs + MinLineDurationMs;

                var syllables = BuildWordSyllables(item.Text, startMs, endMs);

                result.Add(new LyricLine
                {
                    StartMs = startMs,
                    EndMs = endMs,
                    PrimaryText = item.Text,
                    PrimarySyllables = syllables,
                    IsPrimaryHasRealSyllableInfo = syllables.Count > 0
                });
            }

            return result;
        }

        /// <summary>Чистит текст сегмента от мусора распознавания.</summary>
        private static string CleanText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            var sb = new StringBuilder(text.Length);

            foreach (var ch in text)
            {
                if (ch == '\r' || ch == '\n' || ch == '\t')
                {
                    sb.Append(' ');
                    continue;
                }

                sb.Append(ch);
            }

            var result = sb.ToString().Trim();

            // Схлопываем повторяющиеся пробелы.
            while (result.Contains("  "))
                result = result.Replace("  ", " ");

            return result;
        }

        /// <summary>
        /// Режет слишком длинный сегмент на несколько строк по знакам препинания
        /// и словам, распределяя время пропорционально длине текста.
        /// </summary>
        private static List<(double Start, double End, string Text)> SplitLongSegment(
            double start, double end, string text)
        {
            var result = new List<(double, double, string)>();

            double duration = end - start;

            bool tooLong = text.Length > MaxLineChars || duration * 1000.0 > MaxLineDurationMs;

            if (!tooLong)
            {
                result.Add((start, end, text));
                return result;
            }

            var pieces = SplitByPunctuation(text);
            if (pieces.Count <= 1)
                pieces = SplitByWords(text, MaxLineChars);

            if (pieces.Count <= 1)
            {
                result.Add((start, end, text));
                return result;
            }

            int totalChars = pieces.Sum(p => p.Length);
            if (totalChars <= 0)
                totalChars = 1;

            double cursor = start;

            foreach (var piece in pieces)
            {
                double pieceDuration = duration * ((double)piece.Length / totalChars);
                double pieceStart = cursor;
                double pieceEnd = cursor + pieceDuration;
                cursor = pieceEnd;

                if (pieceEnd - pieceStart < MinLineDurationMs / 1000.0)
                    pieceEnd = pieceStart + MinLineDurationMs / 1000.0;

                result.Add((pieceStart, pieceEnd, piece));
            }

            return result;
        }

        private static List<string> SplitByPunctuation(string text)
        {
            var result = new List<string>();
            var sb = new StringBuilder();

            foreach (var ch in text)
            {
                sb.Append(ch);

                if (ch == '.' || ch == '!' || ch == '?' || ch == ';' || ch == '…' || ch == ',')
                {
                    var piece = sb.ToString().Trim();
                    if (piece.Length > 0)
                        result.Add(piece);

                    sb.Clear();
                }
            }

            var tail = sb.ToString().Trim();
            if (tail.Length > 0)
                result.Add(tail);

            return result;
        }

        private static List<string> SplitByWords(string text, int maxChars)
        {
            var result = new List<string>();
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var sb = new StringBuilder();

            foreach (var word in words)
            {
                if (sb.Length > 0 && sb.Length + word.Length + 1 > maxChars)
                {
                    result.Add(sb.ToString().Trim());
                    sb.Clear();
                }

                if (sb.Length > 0)
                    sb.Append(' ');

                sb.Append(word);
            }

            if (sb.Length > 0)
                result.Add(sb.ToString().Trim());

            return result;
        }

        /// <summary>Убирает наложения строк: начало следующей не раньше конца предыдущей.</summary>
        private static List<(double Start, double End, string Text)> RemoveOverlaps(
            List<(double Start, double End, string Text)> items)
        {
            var result = new List<(double, double, string)>(items.Count);

            double lastEnd = 0;

            foreach (var item in items)
            {
                double start = Math.Max(item.Start, lastEnd);
                double end = Math.Max(item.End, start + MinLineDurationMs / 1000.0);

                if (end <= start)
                    continue;

                result.Add((start, end, item.Text));
                lastEnd = end;
            }

            return result;
        }

        /// <summary>
        /// «Примагничивает» начало каждой строки к ближайшему музыкальному акценту
        /// (онсету/росту энергии) в окне ±0.45 с. Так строки попадают на реальные
        /// моменты, когда вокал вступает, а не на середину паузы.
        /// </summary>
        private static List<(double Start, double End, string Text)> AlignToAmplitude(
            List<(double Start, double End, string Text)> items,
            AudioEnvelope envelope,
            double totalDuration)
        {
            if (envelope == null || envelope.Rms.Length == 0)
                return items;

            const double searchRadius = 0.45;
            const double step = 0.02;

            var result = new List<(double, double, string)>(items.Count);

            double previousEnd = 0;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];

                double originalStart = item.Start;
                double bestStart = originalStart;
                float bestScore = float.MinValue;

                for (double t = originalStart - searchRadius; t <= originalStart + searchRadius; t += step)
                {
                    if (t < 0)
                        continue;

                    if (t < previousEnd)
                        continue;

                    if (totalDuration > 0 && t >= totalDuration)
                        break;

                    // Акцент = сила онсета + текущая энергия; штраф за удалённость
                    // от исходной оценки Whisper.
                    float score = envelope.OnsetAt(t) * 1.0f
                                  + envelope.EnergyAt(t) * 0.35f
                                  - (float)(Math.Abs(t - originalStart) * 0.25);

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestStart = t;
                    }
                }

                // Если рядом вообще тишина — оставляем оценку Whisper.
                if (envelope.EnergyAt(bestStart) < 0.02f)
                    bestStart = originalStart;

                if (bestStart < previousEnd)
                    bestStart = previousEnd;

                double end = item.End;

                // Конец строки — начало следующей (если следующая есть и она рядом).
                if (i + 1 < items.Count)
                {
                    double nextStart = items[i + 1].Start;
                    if (nextStart > bestStart && nextStart - bestStart <= MaxLineDurationMs / 1000.0)
                        end = nextStart;
                }

                if (end <= bestStart)
                    end = bestStart + MinLineDurationMs / 1000.0;

                if (totalDuration > 0 && end > totalDuration)
                    end = totalDuration;

                result.Add((bestStart, end, item.Text));
                previousEnd = end;
            }

            return result;
        }

        /// <summary>Строит посимвольные слоги (слова + пробелы) с распределением времени.</summary>
        private static List<BaseLyric> BuildWordSyllables(string text, int startMs, int endMs)
        {
            var result = new List<BaseLyric>();

            if (string.IsNullOrEmpty(text))
            {
                result.Add(new BaseLyric { Text = " ", StartMs = startMs, EndMs = endMs, StartIndex = 0 });
                return result;
            }

            var segments = new List<string>();
            var sb = new StringBuilder();

            foreach (var ch in text)
            {
                sb.Append(ch);

                if (char.IsWhiteSpace(ch))
                {
                    segments.Add(sb.ToString());
                    sb.Clear();
                }
            }

            if (sb.Length > 0)
                segments.Add(sb.ToString());

            if (segments.Count == 0)
                return result;

            int totalChars = segments.Sum(s => s.Length);
            if (totalChars <= 0)
                totalChars = 1;

            int duration = Math.Max(endMs - startMs, MinLineDurationMs);
            double cursor = startMs;
            int charIndex = 0;

            foreach (var segment in segments)
            {
                double segDuration = duration * ((double)segment.Length / totalChars);
                int segStart = (int)Math.Round(cursor);
                cursor += segDuration;
                int segEnd = (int)Math.Round(cursor);

                if (segEnd <= segStart)
                    segEnd = segStart + 60;

                result.Add(new BaseLyric
                {
                    Text = segment,
                    StartMs = segStart,
                    EndMs = segEnd,
                    StartIndex = charIndex
                });

                charIndex += segment.Length;
            }

            return result;
        }

        /// <summary>Собирает <see cref="LyricData"/> из кэшированных строк.</summary>
        private static LyricData BuildLyricData(List<CachedLyricLine> cachedLines)
        {
            var lines = new List<LyricLine>(cachedLines.Count);

            foreach (var cached in cachedLines)
            {
                int startMs = Math.Max(0, cached.StartMs);
                int endMs = Math.Max(cached.EndMs, startMs + MinLineDurationMs);

                var syllables = BuildWordSyllables(cached.Text ?? string.Empty, startMs, endMs);

                lines.Add(new LyricLine
                {
                    StartMs = startMs,
                    EndMs = endMs,
                    PrimaryText = cached.Text ?? string.Empty,
                    PrimarySyllables = syllables,
                    IsPrimaryHasRealSyllableInfo = syllables.Count > 0
                });
            }

            return new LyricData(lines);
        }
    }
}

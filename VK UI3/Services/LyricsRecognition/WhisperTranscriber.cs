using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Whisper.net;

namespace VK_UI3.Services.LyricsRecognition
{
    /// <summary>Распознанный фрагмент речи с таймингами (секунды от начала трека).</summary>
    public sealed class WhisperSegment
    {
        public double StartSeconds { get; init; }

        public double EndSeconds { get; init; }

        public string Text { get; init; } = string.Empty;
    }

    /// <summary>
    /// Обёртка над Whisper.net: распознаёт речь в массиве моно-PCM 16 кГц.
    /// Работает синхронно внутри <see cref="Task.Run"/>, чтобы не блокировать UI-поток.
    /// <para>
    /// Поддерживает GPU-ускорение (Vulkan): если оно включено в настройках и доступно,
    /// распознавание идёт на видеокарте; при любой ошибке инициализации GPU
    /// автоматически выполняется откат на CPU.
    /// </para>
    /// </summary>
    public static class WhisperTranscriber
    {
        /// <summary>
        /// Транскрибирует фрагмент. <paramref name="offsetSeconds"/> — смещение фрагмента
        /// в треке: к таймингам Whisper прибавляется это значение.
        /// </summary>
        public static Task<List<WhisperSegment>> TranscribeAsync(
            string modelPath,
            float[] samples,
            int sampleRate,
            double offsetSeconds,
            CancellationToken token,
            IProgress<double> progress = null)
        {
            if (string.IsNullOrWhiteSpace(modelPath))
                throw new ArgumentException("Не задан путь к модели.", nameof(modelPath));

            if (samples == null || samples.Length == 0)
                return Task.FromResult(new List<WhisperSegment>());

            // Токен НЕ передаётся в Task.Run: иначе при уже отменённом токене
            // Task.Run бросит TaskCanceledException. Отмену обрабатываем внутри.
            return Task.Run(() => Transcribe(modelPath, samples, sampleRate, offsetSeconds, token, progress));
        }

        private static List<WhisperSegment> Transcribe(
            string modelPath,
            float[] samples,
            int sampleRate,
            double offsetSeconds,
            CancellationToken token,
            IProgress<double> progress)
        {
            // Сначала пробуем GPU (если включён), при ошибке — CPU.
            if (WhisperModelManager.UseGpu)
            {
                try
                {
                    return TranscribeCore(modelPath, samples, sampleRate, offsetSeconds, token, useGpu: true, progress);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[Whisper] GPU-распознавание недоступно ({ex.GetType().Name}: {ex.Message}) — откат на CPU");
                }
            }

            return TranscribeCore(modelPath, samples, sampleRate, offsetSeconds, token, useGpu: false, progress);
        }

        private static List<WhisperSegment> TranscribeCore(
            string modelPath,
            float[] samples,
            int sampleRate,
            double offsetSeconds,
            CancellationToken token,
            bool useGpu,
            IProgress<double> progress)
        {
            var result = new List<WhisperSegment>();

            double totalSeconds = sampleRate > 0 ? samples.Length / (double)sampleRate : 0;

            using var wav = BuildWavStream(samples, sampleRate);

            // GPU (Vulkan) или CPU — выбирается при создании фабрики.
            using var factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions { UseGpu = useGpu });

            using var processor = factory.CreateBuilder()
                .WithLanguage("auto")
                // Фрагменты независимы: не тащим текст предыдущего фрагмента как
                // контекст, иначе Whisper может «пропустить» начало следующего.
                .WithNoContext()
                .WithThreads(Math.Max(2, Environment.ProcessorCount / 2))
                .Build();

            var enumerator = processor.ProcessAsync(wav, token).GetAsyncEnumerator(token);

            try
            {
                while (enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult())
                {
                    // Отмена — штатная ситуация: просто прекращаем обработку
                    // (без исключения, чтобы отладчик не ловил «ошибку»).
                    if (token.IsCancellationRequested)
                        break;

                    var segment = enumerator.Current;
                    if (segment == null)
                        continue;

                    var text = (segment.Text ?? string.Empty).Trim();
                    if (text.Length == 0)
                        continue;

                    // Whisper иногда выдаёт служебные «[музыка]», «(аплодисменты)» и т.п.
                    if (IsNonSpeechMarker(text))
                        continue;

                    result.Add(new WhisperSegment
                    {
                        StartSeconds = offsetSeconds + segment.Start.TotalSeconds,
                        EndSeconds = offsetSeconds + segment.End.TotalSeconds,
                        Text = text
                    });

                    // Прогресс по времени: Whisper отдаёт сегменты по мере обработки,
                    // поэтому позиция конца сегмента ≈ пройденная часть трека.
                    if (progress != null && totalSeconds > 0)
                    {
                        var fraction = Math.Clamp(segment.End.TotalSeconds / totalSeconds, 0.0, 1.0);
                        progress.Report(fraction);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Whisper.net бросает TaskCanceledException при отмене токена —
                // это штатное завершение, возвращаем то, что успели распознать.
            }
            finally
            {
                try
                {
                    enumerator.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    // ignore
                }
            }

            return result;
        }

        /// <summary>Служебные пометки Whisper, которые не являются текстом песни.</summary>
        private static bool IsNonSpeechMarker(string text)
        {
            if (text.Length == 0)
                return true;

            char first = text[0];
            char last = text[text.Length - 1];

            bool wrapped = (first == '[' && last == ']') ||
                           (first == '(' && last == ')') ||
                           (first == '*' && last == '*');

            if (!wrapped)
                return false;

            // Внутри — только «музыкальные» пометки.
            var inner = text.Substring(1, text.Length - 2).ToLowerInvariant();
            return inner.Contains("music") || inner.Contains("музык") ||
                   inner.Contains("applause") || inner.Contains("аплодис") ||
                   inner.Contains("silence") || inner.Contains("тишин") ||
                   inner.Contains("singing") || inner.Contains("пени") ||
                   inner.Contains("instrumental") || inner.Contains("инструмент");
        }

        /// <summary>Собирает WAV (16-бит PCM) в памяти — его ожидает Whisper.net.</summary>
        private static MemoryStream BuildWavStream(float[] samples, int sampleRate)
        {
            const int bitsPerSample = 16;
            int channels = 1;
            int dataLength = samples.Length * (bitsPerSample / 8);

            var stream = new MemoryStream(44 + dataLength);
            using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + dataLength);
                writer.Write(Encoding.ASCII.GetBytes("WAVE"));

                writer.Write(Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16);
                writer.Write((short)1); // PCM
                writer.Write((short)channels);
                writer.Write(sampleRate);
                writer.Write(sampleRate * channels * (bitsPerSample / 8));
                writer.Write((short)(channels * (bitsPerSample / 8)));
                writer.Write((short)bitsPerSample);

                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(dataLength);

                for (int i = 0; i < samples.Length; i++)
                {
                    float v = samples[i];
                    if (v > 1f) v = 1f;
                    else if (v < -1f) v = -1f;

                    writer.Write((short)(v * short.MaxValue));
                }
            }

            stream.Position = 0;
            return stream;
        }
    }
}

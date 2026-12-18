using System;
using System.Collections.Concurrent;

namespace VK_UI3.Visualization
{
    /// <summary>
    /// Хранилище «пиков» громкости с привязкой к таймкоду воспроизведения.
    ///
    /// ПОЧЕМУ ТАК: MediaPlayer буферизует <c>MediaStreamSource</c> на несколько
    /// секунд вперёд, поэтому если считать пики просто в порядке декодирования,
    /// волна опережала бы звук. Мы сохраняем пару (позиция, пик) и при отрисовке
    /// отдаём тот пик, который соответствует <c>PlaybackSession.Position</c>.
    ///
    /// Данные приходят из <see cref="MusicX.Services.Player.Sources.MediaSourceBase"/>
    /// (путь FFMediaToolkit — <c>ProcessSample</c>), где 16-bit PCM уже доступен
    /// в managed-памяти. Это не требует никаких WinRT-эффектов и манифеста и
    /// работает как в упакованном (MSIX), так и в Unpacked режиме.
    ///
    /// Дополнительно есть фолбэк-режим (см. <see cref="FallbackPulse"/>): если
    /// воспроизведение идёт через FFmpegInteropX (PCM в C# не попадает), панель
    /// всё равно что-то показывает, чтобы вёрстка была видна.
    /// </summary>
    public static class AudioWaveformTracker
    {
        public readonly record struct PeakPoint(TimeSpan Position, float Peak);

        // Ограничиваем очередь: на паузе/перемотке старые точки отбрасываем.
        private const int MaxPoints = 800;

        private static readonly ConcurrentQueue<PeakPoint> _peaks = new();

        // Последний пик, отданный в UI (для плавного удержания между кадрами).
        private static float _lastPeak;

        // Отметка времени последнего поступления данных (для детекта «данных нет»).
        private static long _lastPushTicks;

        /// <summary>
        /// Вызывается из ProcessSample при декодировании кадра.
        /// </summary>
        /// <param name="position">Таймкод кадра (file.Audio.Position).</param>
        /// <param name="samples">16-bit PCM семплы.</param>
        public static void PushSamples(TimeSpan position, ReadOnlySpan<short> samples)
        {
            if (samples.IsEmpty)
                return;

            int maxAbs = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                int val = samples[i];
                if (val < 0) val = -val;
                if (val > maxAbs) maxAbs = val;
            }

            // Нормализуем 16-bit PCM (0..32768 -> 0.0..1.0).
            float normalized = Math.Min(1f, maxAbs / 32768f);

            // Ограничиваем размер очереди (перемотка/пауза).
            while (_peaks.Count > MaxPoints)
                _peaks.TryDequeue(out _);

            _peaks.Enqueue(new PeakPoint(position, normalized));
            System.Threading.Interlocked.Exchange(ref _lastPushTicks, DateTime.UtcNow.Ticks);
        }

        /// <summary>Сбрасывает буфер (старт трека, перемотка).</summary>
        public static void Clear()
        {
            while (_peaks.TryDequeue(out _)) { }
            _lastPeak = 0f;
        }

        /// <summary>
        /// Возвращает пик, соответствующий текущей позиции воспроизведения.
        /// Если реальных данных давно нет (например, играет FFmpegInteropX-путь),
        /// возвращает 0 — UI-контрол сам подставит фолбэк.
        /// </summary>
        public static float GetPeakAt(TimeSpan playbackPosition)
        {
            // Перемотка назад: будущие точки стали «мусором» — сбрасываем.
            if (_peaks.TryPeek(out var first) && first.Position > playbackPosition + TimeSpan.FromSeconds(2))
            {
                Clear();
                return 0f;
            }

            // Отдаём последнюю точку, чей таймкод уже пройден.
            while (_peaks.TryPeek(out var point))
            {
                if (point.Position <= playbackPosition)
                {
                    _peaks.TryDequeue(out _);
                    _lastPeak = point.Peak;
                }
                else
                {
                    break;
                }
            }

            return _lastPeak;
        }

        /// <summary>
        /// true, если реальные пики поступали недавно (менее <paramref name="staleSeconds"/> назад).
        /// Иначе контрол использует фолбэк-визуализацию.
        /// </summary>
        public static bool HasFreshData(double staleSeconds = 1.0)
        {
            long ticks = System.Threading.Interlocked.Read(ref _lastPushTicks);
            if (ticks == 0)
                return false;

            return (DateTime.UtcNow - new DateTime(ticks)).TotalSeconds < staleSeconds;
        }
    }
}

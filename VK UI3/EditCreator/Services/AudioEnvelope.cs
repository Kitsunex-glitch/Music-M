using System;
using System.Collections.Generic;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Огибающая амплитуд трека: RMS по окнам, сила онсетов и найденные биты.
    /// Используется авто-планировщиком для нарезки сцен «по музыке».
    /// </summary>
    public sealed class AudioEnvelope
    {
        /// <summary>Нормализованный RMS по окнам (0..1).</summary>
        public float[] Rms { get; init; } = Array.Empty<float>();

        /// <summary>Сила онсета (прирост энергии) по окнам (0..1).</summary>
        public float[] Onset { get; init; } = Array.Empty<float>();

        /// <summary>Найденные биты/акценты (секунды от начала фрагмента).</summary>
        public List<double> Beats { get; init; } = new();

        /// <summary>Размер окна в миллисекундах.</summary>
        public int WindowMs { get; init; } = 20;

        /// <summary>Длительность фрагмента (секунды).</summary>
        public double DurationSeconds { get; init; }

        /// <summary>Мгновенная энергия в момент <paramref name="seconds"/>.</summary>
        public float EnergyAt(double seconds)
        {
            if (Rms.Length == 0)
                return 0f;

            int idx = (int)(seconds * 1000.0 / WindowMs);
            if (idx < 0) idx = 0;
            if (idx >= Rms.Length) idx = Rms.Length - 1;
            return Rms[idx];
        }

        /// <summary>Сила онсета (прирост энергии) в момент <paramref name="seconds"/>.</summary>
        public float OnsetAt(double seconds)
        {
            if (Onset.Length == 0)
                return 0f;

            int idx = (int)(seconds * 1000.0 / WindowMs);
            if (idx < 0) idx = 0;
            if (idx >= Onset.Length) idx = Onset.Length - 1;
            return Onset[idx];
        }

        /// <summary>Средняя энергия на отрезке [startSeconds, endSeconds].</summary>
        public float AverageEnergy(double startSeconds, double endSeconds)
        {
            if (Rms.Length == 0 || endSeconds <= startSeconds)
                return 0f;

            int a = Math.Clamp((int)(startSeconds * 1000.0 / WindowMs), 0, Rms.Length - 1);
            int b = Math.Clamp((int)(endSeconds * 1000.0 / WindowMs), a, Rms.Length - 1);

            double sum = 0;
            int n = 0;
            for (int i = a; i <= b; i++)
            {
                sum += Rms[i];
                n++;
            }

            return n > 0 ? (float)(sum / n) : 0f;
        }

        /// <summary>Строит огибающую из чередующихся сэмплов (L,R,L,R...).</summary>
        public static AudioEnvelope Build(float[] interleaved, int sampleRate, int channels, int windowMs = 20)
        {
            if (interleaved == null || interleaved.Length == 0 || sampleRate <= 0 || channels <= 0)
                return new AudioEnvelope { WindowMs = windowMs };

            int windowSamples = Math.Max(1, sampleRate * windowMs / 1000);
            int frameCount = interleaved.Length / (channels * windowSamples);
            if (frameCount <= 0)
                return new AudioEnvelope { WindowMs = windowMs };

            var rms = new float[frameCount];
            for (int i = 0; i < frameCount; i++)
            {
                double sum = 0;
                int baseIdx = i * windowSamples * channels;
                for (int s = 0; s < windowSamples; s++)
                {
                    float mono = 0f;
                    int idx = baseIdx + s * channels;
                    for (int c = 0; c < channels; c++)
                        mono += interleaved[idx + c];
                    mono /= channels;
                    sum += mono * mono;
                }

                rms[i] = (float)Math.Sqrt(sum / windowSamples);
            }

            // Нормализация по максимуму (с защитой от тишины).
            float max = 0f;
            for (int i = 0; i < rms.Length; i++)
                if (rms[i] > max) max = rms[i];

            if (max > 1e-6f)
            {
                for (int i = 0; i < rms.Length; i++)
                    rms[i] = Math.Min(1f, rms[i] / max);
            }

            // Онсеты — положительный прирост энергии.
            var onset = new float[frameCount];
            for (int i = 1; i < frameCount; i++)
            {
                float d = rms[i] - rms[i - 1];
                onset[i] = d > 0 ? d : 0f;
            }

            // Биты — локальные максимумы онсетов с минимальным интервалом.
            var beats = new List<double>();
            const double minSpacingSeconds = 0.25;
            const float onsetThreshold = 0.12f;
            double lastBeat = -10.0;

            for (int i = 1; i < frameCount - 1; i++)
            {
                if (onset[i] < onsetThreshold)
                    continue;

                if (onset[i] >= onset[i - 1] && onset[i] >= onset[i + 1])
                {
                    double t = i * windowMs / 1000.0;
                    if (t - lastBeat >= minSpacingSeconds)
                    {
                        beats.Add(t);
                        lastBeat = t;
                    }
                }
            }

            return new AudioEnvelope
            {
                Rms = rms,
                Onset = onset,
                Beats = beats,
                WindowMs = windowMs,
                DurationSeconds = frameCount * windowMs / 1000.0
            };
        }
    }
}

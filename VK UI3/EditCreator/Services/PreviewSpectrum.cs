using System;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Считает спектр (16 полос) из декодированных сэмплов для превью Antigravity,
    /// чтобы линия-осциллограмма была не плоской, а по реальным частотам.
    /// </summary>
    public static class PreviewSpectrum
    {
        public const int BandCount = 16;
        private const int FftSize = 1024;
        private const double MinFreq = 30.0;
        private const double MaxFreq = 16000.0;

        public static void Compute(float[] interleaved, int channels, int sampleRate, double timeSeconds, float[] bands)
        {
            if (bands == null)
                return;

            for (int i = 0; i < bands.Length; i++)
                bands[i] = 0f;

            if (interleaved == null || interleaved.Length == 0 || channels < 1 || sampleRate <= 0)
                return;

            int startSample = (int)(timeSeconds * sampleRate);
            if (startSample < 0)
                startSample = 0;

            int totalFrames = interleaved.Length / channels;
            if (startSample >= totalFrames)
                return;

            int n = Math.Min(FftSize, totalFrames - startSample);
            if (n < 64)
                return;

            // Моно-сигнал с окном Ханна.
            var real = new double[FftSize];
            var imag = new double[FftSize];
            for (int i = 0; i < n; i++)
            {
                int idx = (startSample + i) * channels;
                double s = 0;
                for (int c = 0; c < channels; c++)
                    s += interleaved[idx + c];
                s /= channels;

                double w = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (n - 1)));
                real[i] = s * w;
            }

            Fft(real, imag);

            int half = FftSize / 2;
            double binHz = (double)sampleRate / FftSize;

            double logMin = Math.Log10(MinFreq);
            double logMax = Math.Log10(MaxFreq);

            for (int b = 0; b < bands.Length; b++)
            {
                double t0 = (double)b / bands.Length;
                double t1 = (double)(b + 1) / bands.Length;
                double f0 = Math.Pow(10, logMin + (logMax - logMin) * t0);
                double f1 = Math.Pow(10, logMin + (logMax - logMin) * t1);

                int i0 = Math.Max(1, (int)(f0 / binHz));
                int i1 = Math.Min(half - 1, (int)(f1 / binHz));
                if (i1 < i0)
                    i1 = i0;

                double sum = 0;
                int count = 0;
                for (int i = i0; i <= i1; i++)
                {
                    double mag = Math.Sqrt(real[i] * real[i] + imag[i] * imag[i]);
                    sum += mag;
                    count++;
                }

                double avg = count > 0 ? sum / count : 0;
                bands[b] = (float)Math.Clamp(avg / (FftSize * 0.5) * 4.0, 0.0, 1.0);
            }
        }

        private static void Fft(double[] real, double[] imag)
        {
            int n = real.Length;
            int j = 0;
            for (int i = 0; i < n; i++)
            {
                if (i < j)
                {
                    (real[i], real[j]) = (real[j], real[i]);
                    (imag[i], imag[j]) = (imag[j], imag[i]);
                }

                int m = n >> 1;
                while (m >= 1 && j >= m)
                {
                    j -= m;
                    m >>= 1;
                }
                j += m;
            }

            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2.0 * Math.PI / len;
                double wReal = Math.Cos(ang);
                double wImag = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double curReal = 1.0, curImag = 0.0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int u = i + k;
                        int v = i + k + len / 2;
                        double tReal = real[v] * curReal - imag[v] * curImag;
                        double tImag = real[v] * curImag + imag[v] * curReal;
                        real[v] = real[u] - tReal;
                        imag[v] = imag[u] - tImag;
                        real[u] += tReal;
                        imag[u] += tImag;
                        double nextReal = curReal * wReal - curImag * wImag;
                        curImag = curReal * wImag + curImag * wReal;
                        curReal = nextReal;
                    }
                }
            }
        }
    }
}

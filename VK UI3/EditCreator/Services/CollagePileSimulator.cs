using System;
using VK_UI3.EditCreator.Models;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Положение одной фотографии в куче: нормализованные координаты (0..1),
    /// угол поворота в плоскости и 3D-наклон вокруг вертикальной оси.
    /// </summary>
    public readonly struct PileSlot
    {
        public float X { get; init; }

        public float Y { get; init; }

        /// <summary>Поворот в плоскости кадра (радианы).</summary>
        public float Angle { get; init; }

        /// <summary>3D-наклон вокруг вертикальной оси (радианы).</summary>
        public float AngleY { get; init; }
    }

    /// <summary>
    /// Записанная траектория падения фотографий в кучу. Позволяет получить
    /// положение всех снимков в любой момент времени — так куча «падает сверху»
    /// в начале эдита, а не появляется сразу готовой.
    /// </summary>
    public sealed class PileTrajectory
    {
        private readonly int _count;
        private readonly int _steps;
        private readonly float _dt;
        private readonly float[] _x;
        private readonly float[] _y;
        private readonly float[] _angle;
        private readonly float[] _angleY;

        public PileTrajectory(
            int count,
            int steps,
            float dt,
            float[] x,
            float[] y,
            float[] angle,
            float[] angleY)
        {
            _count = count;
            _steps = steps;
            _dt = dt;
            _x = x;
            _y = y;
            _angle = angle;
            _angleY = angleY;
        }

        /// <summary>Длительность записанной анимации падения (секунды).</summary>
        public double DurationSeconds => _steps * _dt;

        /// <summary>Количество фотографий в куче.</summary>
        public int Count => _count;

        /// <summary>Возвращает положения всех фотографий в момент <paramref name="t"/>.</summary>
        public PileSlot[] Sample(double t)
        {
            var result = new PileSlot[_count];
            if (_count == 0 || _steps <= 0)
                return result;

            double clamped = Math.Clamp(t, 0.0, DurationSeconds);
            int step = (int)Math.Round(clamped / _dt);
            step = Math.Clamp(step, 0, _steps);

            int offset = step * _count;
            for (int i = 0; i < _count; i++)
            {
                result[i] = new PileSlot
                {
                    X = _x[offset + i],
                    Y = _y[offset + i],
                    Angle = _angle[offset + i],
                    AngleY = _angleY[offset + i]
                };
            }

            return result;
        }
    }

    /// <summary>
    /// Простая 2D-физика «кучи»: фотографии падают под гравитацией, сталкиваются
    /// друг с другом (с упругостью и трением), ложатся под разными углами и катятся.
    /// Симуляция детерминирована (зависит только от настроек и количества),
    /// поэтому результат одинаков в превью и в итоговом видео.
    /// </summary>
    public static class CollagePileSimulator
    {
        /// <summary>Частота записи траектории (кадров в секунду).</summary>
        private const int RecordFps = 60;

        /// <summary>
        /// Считает траекторию падения <paramref name="count"/> фотографий в кучу.
        /// </summary>
        public static PileTrajectory SimulateTrajectory(
            int count,
            float width,
            float height,
            float cardW,
            float cardH,
            CollageSettings settings)
        {
            settings ??= new CollageSettings();

            int n = Math.Max(1, count);

            if (width <= 1f || height <= 1f)
            {
                var empty = new float[n];
                for (int i = 0; i < n; i++)
                {
                    empty[i] = 0.5f;
                }

                return new PileTrajectory(n, 1, 1f, empty, empty, new float[n], new float[n]);
            }

            var rnd = new Random(settings.RandomSeed * 7919 + n * 31 + 17);

            var px = new float[n];
            var py = new float[n];
            var vx = new float[n];
            var vy = new float[n];
            var ang = new float[n];
            var av = new float[n];
            var angleY = new float[n];

            // Радиус столкновения: фотография считается «кругом» — так куча
            // получается устойчивой и не «взрывается» при большом числе карточек.
            float radius = Math.Max(6f, Math.Min(cardW, cardH) * 0.42f);

            float spread = (float)Math.Clamp(settings.PileSpread, 0.2, 1.0);
            float floorY = height - radius * 0.9f;
            float g = 7000f * (float)Math.Clamp(settings.PileGravity, 0.05, 4.0) * (height / 1920f);
            float restitution = (float)Math.Clamp(settings.PileBounciness, 0.0, 0.9);
            float friction = (float)Math.Clamp(settings.PileFriction, 0.0, 1.0);
            float flip = (float)Math.Clamp(settings.PileFlip, 0.0, 1.0);

            // Стартовые позиции: высоко над кадром, разброс по ширине кучи.
            for (int i = 0; i < n; i++)
            {
                float t = n == 1 ? 0.5f : i / (float)(n - 1);
                float x = width * (0.5f + (t - 0.5f) * spread)
                          + (float)(rnd.NextDouble() - 0.5) * width * 0.08f;

                px[i] = Math.Clamp(x, radius, Math.Max(radius, width - radius));
                py[i] = -radius - (float)rnd.NextDouble() * height * 0.6f - i * radius * 0.8f;
                vx[i] = (float)(rnd.NextDouble() - 0.5) * width * 0.15f;
                vy[i] = (float)rnd.NextDouble() * height * 0.2f;
                ang[i] = (float)(rnd.NextDouble() - 0.5) * 1.2f;
                av[i] = (float)(rnd.NextDouble() - 0.5) * 4f;
                angleY[i] = (float)(rnd.NextDouble() - 0.5) * flip * 1.4f;
            }

            const float dt = 1f / 120f;
            int steps = (int)(Math.Clamp(settings.PileSettleSeconds, 0.5, 6.0) * 120f);

            int recordEvery = Math.Max(1, 120 / RecordFps);
            int recordSteps = steps / recordEvery + 1;

            var xs = new float[recordSteps * n];
            var ys = new float[recordSteps * n];
            var angs = new float[recordSteps * n];
            var angYs = new float[recordSteps * n];

            void Record(int recordIndex)
            {
                int offset = recordIndex * n;
                for (int i = 0; i < n; i++)
                {
                    xs[offset + i] = Math.Clamp(px[i] / width, 0f, 1f);
                    ys[offset + i] = Math.Clamp(py[i] / height, 0f, 1f);
                    angs[offset + i] = ang[i];
                    angYs[offset + i] = angleY[i];
                }
            }

            Record(0);

            for (int s = 0; s < steps; s++)
            {
                // Интеграция.
                for (int i = 0; i < n; i++)
                {
                    vy[i] += g * dt;
                    px[i] += vx[i] * dt;
                    py[i] += vy[i] * dt;
                    ang[i] += av[i] * dt;
                    av[i] *= 1f - 0.6f * dt;
                }

                // Столкновения фотографий друг с другом.
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        float dx = px[j] - px[i];
                        float dy = py[j] - py[i];
                        float d2 = dx * dx + dy * dy;
                        float minD = radius * 2f;

                        if (d2 >= minD * minD || d2 < 1e-6f)
                            continue;

                        float d = MathF.Sqrt(d2);
                        float nx = dx / d;
                        float ny = dy / d;
                        float overlap = minD - d;

                        // Разводим перекрывающиеся фотографии.
                        px[i] -= nx * overlap * 0.5f;
                        py[i] -= ny * overlap * 0.5f;
                        px[j] += nx * overlap * 0.5f;
                        py[j] += ny * overlap * 0.5f;

                        float rvx = vx[j] - vx[i];
                        float rvy = vy[j] - vy[i];
                        float vn = rvx * nx + rvy * ny;

                        if (vn > 0f)
                            continue;

                        // Импульс отскока.
                        float jimp = -(1f + restitution) * vn * 0.5f;
                        vx[i] -= jimp * nx;
                        vy[i] -= jimp * ny;
                        vx[j] += jimp * nx;
                        vy[j] += jimp * ny;

                        // Трение по касательной + передача вращения.
                        float tx = -ny;
                        float ty = nx;
                        float vt = rvx * tx + rvy * ty;
                        float jt = -vt * friction * 0.5f;

                        vx[i] -= jt * tx;
                        vy[i] -= jt * ty;
                        vx[j] += jt * tx;
                        vy[j] += jt * ty;

                        av[i] += vt * friction * 0.02f;
                        av[j] -= vt * friction * 0.02f;
                    }
                }

                // Пол и стены.
                for (int i = 0; i < n; i++)
                {
                    if (py[i] + radius > floorY)
                    {
                        py[i] = floorY - radius;
                        if (vy[i] > 0f)
                            vy[i] = -vy[i] * restitution;

                        // Качение: горизонтальная скорость подкручивает фотографию,
                        // поэтому снимки скатываются по куче и по «полу».
                        av[i] += vx[i] / Math.Max(1f, radius) * 0.8f;

                        vx[i] *= 1f - friction * 0.5f;
                        av[i] *= 1f - friction * 0.3f;
                    }

                    if (px[i] - radius < 0f)
                    {
                        px[i] = radius;
                        vx[i] = MathF.Abs(vx[i]) * restitution;
                    }

                    if (px[i] + radius > width)
                    {
                        px[i] = width - radius;
                        vx[i] = -MathF.Abs(vx[i]) * restitution;
                    }
                }

                if ((s + 1) % recordEvery == 0)
                    Record((s + 1) / recordEvery);
            }

            return new PileTrajectory(n, recordSteps - 1, recordEvery * dt, xs, ys, angs, angYs);
        }
    }
}

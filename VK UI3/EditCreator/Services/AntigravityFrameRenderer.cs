using System;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using VK_UI3.Visualization.Antigravity;
using Windows.UI;
using AntigravitySettings = VK_UI3.EditCreator.Models.AntigravitySettings;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Рисует фон Antigravity в кадре эдита. Логика симуляции и отрисовки
    /// повторяет <see cref="Antigravity"/>, но без привязки к XAML-контролу.
    /// </summary>
    public sealed class AntigravityFrameRenderer
    {
        private const int LutSize = 256;
        private const int MaxParticles = 5000;

        private static readonly Vector2[] TriangleVertices =
        {
            new(0f, -1f),
            new(0.866f, 0.5f),
            new(-0.866f, 0.5f),
        };

        private readonly AntigravitySettings _settings;
        private readonly Random _random = new();

        private AntigravityParticle[] _particles = Array.Empty<AntigravityParticle>();
        private CanvasGeometry[] _triangleFaces;
        private CanvasStrokeStyle _capStyle;

        private Color[] _lutLinear = Array.Empty<Color>();
        private Color[] _lutCyclic = Array.Empty<Color>();

        private Vector2 _mouse;
        private double _time;
        private float _sinceBuild;
        private float _ringMix;
        private float _press;
        private float _orbit;
        private float _colorPhase;
        private float _audioPeakSmooth;
        private float _lineMix;
        private float[] _bands;
        private bool _built;

        public AntigravityFrameRenderer(AntigravitySettings settings)
        {
            _settings = settings ?? new AntigravitySettings();
            BuildLuts();
        }

        public bool Enabled => _settings.Enabled;

        /// <summary>Задаёт спектр (полосы) для линии-осциллограммы на текущий кадр.</summary>
        public void SetBands(float[] bands)
        {
            _bands = bands;
        }

        public void Draw(CanvasDrawingSession ds, float width, float height, float dt, float energy)
        {
            if (!_settings.Enabled || width <= 1f || height <= 1f)
                return;

            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
                dt = 1f / 30f;

            EnsureResources(ds);

            if (!_built)
            {
                Build(width, height);
                _built = true;
            }

            UpdateFrame(dt, width, height, energy);
            DrawParticles(ds, width, height);
        }

        private void EnsureResources(CanvasDrawingSession ds)
        {
            if (_capStyle == null)
            {
                _capStyle = new CanvasStrokeStyle
                {
                    StartCap = CanvasCapStyle.Round,
                    EndCap = CanvasCapStyle.Round,
                };
            }

            if (_triangleFaces == null)
            {
                _triangleFaces = new CanvasGeometry[3];
                for (int i = 0; i < 3; i++)
                {
                    using var builder = new CanvasPathBuilder(ds);
                    builder.BeginFigure(TriangleVertices[i]);
                    builder.AddLine(TriangleVertices[(i + 1) % 3]);
                    builder.AddLine(TriangleVertices[(i + 2) % 3]);
                    builder.EndFigure(CanvasFigureLoop.Closed);
                    _triangleFaces[i] = CanvasGeometry.CreatePath(builder);
                }
            }
        }

        private void BuildLuts()
        {
            // Палитра по умолчанию: белый -> голубой -> фиолетовый.
            var colors = new[]
            {
                Color.FromArgb(255, 255, 255, 255),
                Color.FromArgb(255, 120, 200, 255),
                Color.FromArgb(255, 180, 120, 255),
            };

            _lutLinear = BuildLut(colors, cyclic: false);
            _lutCyclic = BuildLut(colors, cyclic: true);
        }

        private static Color[] BuildLut(Color[] colors, bool cyclic)
        {
            var lut = new Color[LutSize];
            int count = colors.Length;
            if (count == 1)
            {
                Array.Fill(lut, colors[0]);
                return lut;
            }

            int total = cyclic ? count + 1 : count;
            var pos = new float[total];
            var col = new Color[total];
            float scale = cyclic ? (count - 1f) / count : 1f;

            for (int i = 0; i < count; i++)
            {
                pos[i] = i / (count - 1f) * scale;
                col[i] = colors[i];
            }

            if (cyclic)
            {
                pos[count] = 1f;
                col[count] = colors[0];
            }

            int segment = 0;
            for (int i = 0; i < LutSize; i++)
            {
                float t = i / (LutSize - 1f);
                while (segment < total - 2 && t > pos[segment + 1]) segment++;

                float a = pos[segment];
                float b = pos[segment + 1];
                float f = b - a > 1e-6f ? Math.Clamp((t - a) / (b - a), 0f, 1f) : 1f;
                lut[i] = InterpolateColor(f, col[segment], col[segment + 1]);
            }

            return lut;
        }

        private void Build(float w, float h)
        {
            _sinceBuild = 0f;
            _ringMix = 0f;
            _press = 0f;
            _mouse = new Vector2(w * 0.5f, h * 0.5f);

            int count = Math.Clamp(_settings.ParticleCount, 0, MaxParticles);
            var particles = new AntigravityParticle[count];
            for (int i = 0; i < particles.Length; i++)
                particles[i] = CreateParticle(w, h);

            _particles = particles;
        }

        private AntigravityParticle CreateParticle(float w, float h)
        {
            var home = new Vector2(Rnd(), Rnd());
            return new AntigravityParticle
            {
                Home = home,
                Pos = new Vector2(home.X * w, home.Y * h),
                Size = 0.6f + Rnd(),
                Phase = Rnd() * MathF.Tau,
                Depth = Rnd() * 2f - 1f,
                ColorT = Rnd(),
                RadiusOffset = Rnd() * 2f - 1f,
                Rot = Rnd() * MathF.Tau,
                Spin = (Rnd() - 0.5f) * 4f,
                Age = 10f,
            };
        }

        private void UpdateFrame(float dt, float w, float h, float energy)
        {
            var s = _settings;
            _time += dt;
            float time = (float)_time;
            _sinceBuild += dt;
            _colorPhase += (float)s.ColorSpeed * dt;
            _colorPhase -= MathF.Floor(_colorPhase);

            bool autoReady = s.AutoAnimate && _sinceBuild > 0.5f;

            Vector2 target;
            bool ringWanted;
            if (autoReady)
            {
                target = new Vector2(
                    w * (0.5f + 0.28f * MathF.Sin(time * 0.45f)),
                    h * (0.5f + 0.22f * MathF.Sin(time * 0.31f + 1.3f)));
                ringWanted = true;
            }
            else
            {
                target = _mouse;
                ringWanted = false;
            }

            _mouse = Vector2.Lerp(_mouse, target, 1f - MathF.Pow(1f - (float)s.LerpSpeed, dt * 60f));
            _ringMix += ((ringWanted ? 1f : 0f) - _ringMix) * MathF.Min(1f, dt * 3f);

            _orbit += (float)s.RotationSpeed * dt;

            float audioAlpha = 1f - Math.Clamp((float)s.AudioSmoothness, 0f, 0.99f);
            if (s.AudioReactive)
                _audioPeakSmooth += (energy - _audioPeakSmooth) * audioAlpha;
            else
                _audioPeakSmooth *= 1f - audioAlpha;

            bool lineMode = s.LineMode && s.AudioReactive;
            _lineMix += ((lineMode ? 1f : 0f) - _lineMix) * MathF.Min(1f, dt * 2.5f);

            var mouse = _mouse;
            float audioBoost = s.AudioReactive ? 1f + _audioPeakSmooth * 0.9f * (float)s.AudioAmount : 1f;
            float effMagnet = (float)s.MagnetRadius * _ringMix * audioBoost;
            float stiffness = 1800f * MathF.Min((float)s.LerpSpeed, 0.5f);
            float fieldDeviation = 50f / ((float)s.FieldStrength + 0.1f);
            float waveBase = (float)s.WaveAmplitude * (float)s.RingRadius * 0.07f;
            float waveTime = time * (float)s.WaveSpeed * 4f;
            bool isCapsule = s.Shape == AntigravityParticleShape.Capsule;

            var particles = _particles;
            for (int i = 0; i < particles.Length; i++)
            {
                ref var p = ref particles[i];
                p.Age += dt;
                if (p.Age < 0f) continue;

                var home = new Vector2(p.Home.X * w, p.Home.Y * h);
                home += new Vector2(MathF.Sin(time * 0.6f + p.Phase), MathF.Cos(time * 0.5f + p.Phase * 1.3f)) * 5f;

                var tgt = home;
                bool inside = false;
                var rel = home - mouse;

                if (_lineMix > 0.001f && s.AudioReactive && (i % 3 == 0))
                {
                    int lineCount = (particles.Length + 2) / 3;
                    int lineIndex = i / 3;
                    float u = lineCount <= 1 ? 0.5f : (float)lineIndex / (lineCount - 1);
                    float uu = 0.2f + u * 0.6f;
                    float lineY = h * 0.72f;
                    float lineX = uu * w;

                    float level = energy;
                    if (_bands != null && _bands.Length > 0)
                    {
                        float bandIdx = u * (_bands.Length - 1);
                        int b0 = Math.Clamp((int)bandIdx, 0, _bands.Length - 1);
                        int b1 = Math.Min(b0 + 1, _bands.Length - 1);
                        float bf = bandIdx - b0;
                        level = _bands[b0] + (_bands[b1] - _bands[b0]) * bf;
                    }

                    float amp = MathF.Pow(Math.Clamp(level * (float)s.AudioAmount, 0f, 1f), 0.6f) * h * 0.45f;
                    var lineTarget = new Vector2(lineX, lineY - amp);
                    tgt = Vector2.Lerp(tgt, lineTarget, _lineMix);
                }

                if (effMagnet > 1f && rel.LengthSquared() < effMagnet * effMagnet)
                {
                    inside = true;
                    var angle = MathF.Atan2(rel.Y, rel.X) + _orbit;
                    var wave = MathF.Sin(waveTime + angle * s.WaveCount) * waveBase;
                    var r = (float)s.RingRadius + wave + p.RadiusOffset * fieldDeviation;
                    tgt = mouse + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
                    tgt = Vector2.Lerp(tgt, home, _lineMix);
                }

                var m = Math.Clamp(p.Age / 2f, 0f, 1f);
                m = m * m * (3f - 2f * m);
                var kk = Lerp(MathF.Min(18f, stiffness), stiffness, m);
                var damp = 2f * MathF.Sqrt(kk) * Lerp(1f, 0.55f, m);
                p.Vel += ((tgt - p.Pos) * kk - p.Vel * damp) * dt;
                p.Pos += p.Vel * dt;
                p.Speed = p.Vel.Length();

                p.Glow += ((inside ? 1f : 0f) - p.Glow) * MathF.Min(1f, dt * 6f);

                if (isCapsule)
                {
                    float desired;
                    if (p.Glow > 0.3f) desired = MathF.Atan2(mouse.Y - p.Pos.Y, mouse.X - p.Pos.X);
                    else if (p.Speed > 20f) desired = MathF.Atan2(p.Vel.Y, p.Vel.X);
                    else desired = p.Rot;
                    p.Rot = LerpAngle(p.Rot, desired, MathF.Min(1f, dt * 10f));
                }
                else
                {
                    p.Rot += p.Spin * dt * (1f + p.Glow * 2f + p.Speed * 0.004f);
                }
            }
        }

        private void DrawParticles(CanvasDrawingSession session, float w, float h)
        {
            var s = _settings;
            var shape = s.Shape;
            var mouse = _mouse;
            float time = (float)_time;

            session.Transform = Matrix3x2.Identity;

            for (int i = 0; i < _particles.Length; i++)
            {
                ref var p = ref _particles[i];
                if (p.Age < 0f) continue;

                float pulse = 1f + (float)s.Variance * 0.35f * MathF.Sin(time * (float)s.PulseSpeed + p.Phase);
                float depthScale = MathF.Max(0.2f, 1f + (float)s.DepthFactor * 0.45f * p.Depth);
                float radius = 2.1f * (float)s.ParticleSize * (float)s.AntigravityScale * p.Size * pulse * depthScale;
                float alpha = ((float)s.Ambient + (1f - (float)s.Ambient) * p.Glow)
                    * Math.Clamp(1f + (float)s.DepthFactor * 0.4f * p.Depth, 0.25f, 1f)
                    * (float)s.Opacity;
                var baseColor = ColorFor(in p, s, mouse);

                switch (shape)
                {
                    case AntigravityParticleShape.Capsule:
                        {
                            var dir = new Vector2(MathF.Cos(p.Rot), MathF.Sin(p.Rot));
                            float len = radius * 1.6f + MathF.Min(p.Speed * 0.03f, radius * 6f);
                            session.DrawLine(p.Pos - dir * (len * 0.5f), p.Pos + dir * (len * 0.5f),
                                Tint(baseColor, alpha), radius * 1.4f, _capStyle);
                            break;
                        }
                    case AntigravityParticleShape.Sphere:
                        {
                            session.FillCircle(p.Pos, radius, Tint(baseColor, alpha));
                            session.FillCircle(p.Pos + new Vector2(-0.28f, -0.28f) * radius, radius * 0.45f,
                                Tint(InterpolateColor(0.75, baseColor, Microsoft.UI.Colors.White), alpha * 0.6f));
                            break;
                        }
                    case AntigravityParticleShape.Box:
                        {
                            float half = radius * 0.8f;
                            session.Transform = Matrix3x2.CreateRotation(p.Rot) * Matrix3x2.CreateTranslation(p.Pos);
                            session.FillRectangle(-half, -half, half * 2f, half * 2f, Tint(baseColor, alpha));
                            session.Transform = Matrix3x2.Identity;
                            break;
                        }
                    case AntigravityParticleShape.Tetrahedron:
                        {
                            if (_triangleFaces == null) break;
                            session.Transform = Matrix3x2.CreateScale(radius * 1.4f) *
                                                Matrix3x2.CreateRotation(p.Rot) *
                                                Matrix3x2.CreateTranslation(p.Pos);
                            session.FillGeometry(_triangleFaces[0], Tint(baseColor, alpha, 1.0f));
                            session.FillGeometry(_triangleFaces[1], Tint(baseColor, alpha, 0.78f));
                            session.FillGeometry(_triangleFaces[2], Tint(baseColor, alpha, 0.58f));
                            session.Transform = Matrix3x2.Identity;
                            break;
                        }
                    default:
                        {
                            session.FillCircle(p.Pos, radius, Tint(baseColor, alpha));
                            break;
                        }
                }
            }
        }

        private Color ColorFor(in AntigravityParticle p, AntigravitySettings s, Vector2 mouse)
        {
            float t;
            Color[] lut;
            switch (s.ColorMode)
            {
                case AntigravityColorMode.Conic:
                    {
                        var d = p.Pos - mouse;
                        t = MathF.Atan2(d.Y, d.X) / MathF.Tau + 0.5f + _colorPhase;
                        t -= MathF.Floor(t);
                        lut = _lutCyclic;
                        break;
                    }
                case AntigravityColorMode.Radial:
                    {
                        var d = (p.Pos - mouse).Length();
                        t = Math.Clamp(MathF.Abs(d - (float)s.RingRadius) / (float)s.MagnetRadius, 0f, 1f);
                        lut = _lutLinear;
                        break;
                    }
                default:
                    t = p.ColorT;
                    lut = _lutLinear;
                    break;
            }

            if (lut.Length == 0)
                return Microsoft.UI.Colors.White;

            return lut[(int)(Math.Clamp(t, 0f, 1f) * (LutSize - 1))];
        }

        private float Rnd() => _random.NextSingle();

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        private static float LerpAngle(float a, float b, float t)
        {
            var d = (b - a) % MathF.Tau;
            if (d > MathF.PI) d -= MathF.Tau;
            else if (d < -MathF.PI) d += MathF.Tau;
            return a + d * t;
        }

        private static Color Tint(Color c, float alpha, float shade = 1f) =>
            Color.FromArgb(
                (byte)Math.Clamp(alpha * 255f, 0f, 255f),
                (byte)(c.R * shade), (byte)(c.G * shade), (byte)(c.B * shade));

        private static Color InterpolateColor(double progress, Color startColor, Color targetColor)
        {
            progress = Math.Clamp(progress, 0.0, 1.0);
            return Color.FromArgb(
                (byte)(startColor.A + (targetColor.A - startColor.A) * progress),
                (byte)(startColor.R + (targetColor.R - startColor.R) * progress),
                (byte)(startColor.G + (targetColor.G - startColor.G) * progress),
                (byte)(startColor.B + (targetColor.B - startColor.B) * progress));
        }
    }
}

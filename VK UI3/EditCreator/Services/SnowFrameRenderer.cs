using System;
using System.Collections.Generic;
using Microsoft.Graphics.Canvas;
using VK_UI3.Confetti;
using VK_UI3.EditCreator.Models;
using VK_UI3.Services;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Рисует снежинки в кадре эдита тем же движком <see cref="ConfettiEngine"/>,
    /// что и в приложении. Настройки повторяют настройки снега из SettingsTable.
    /// </summary>
    public sealed class SnowFrameRenderer
    {
        private static readonly Color[] RainbowColors = new[]
        {
            Color.FromArgb(255, 255, 0, 0),
            Color.FromArgb(255, 255, 165, 0),
            Color.FromArgb(255, 255, 255, 0),
            Color.FromArgb(255, 0, 128, 0),
            Color.FromArgb(255, 0, 191, 255),
            Color.FromArgb(255, 0, 0, 255),
            Color.FromArgb(255, 128, 0, 128),
            Color.FromArgb(255, 255, 192, 203),
            Color.FromArgb(255, 0, 255, 255),
            Color.FromArgb(255, 255, 215, 0),
            Color.FromArgb(255, 138, 43, 226),
            Color.FromArgb(255, 50, 205, 50),
        };

        private readonly ConfettiEngine _engine = new();
        private readonly SnowSettings _settings;
        private readonly Random _random = new();

        private double _particleBudget;
        private double _windCurrent;
        private double _windTarget;
        private double _windAngleCurrent;
        private double _windAngleTarget;
        private int _windTicksLeft;
        private int _gustTicksLeft;
        private double _gustStrength;

        public SnowFrameRenderer(SnowSettings settings)
        {
            _settings = settings ?? new SnowSettings();
        }

        public bool Enabled => _settings.Enabled;

        public void Draw(CanvasDrawingSession ds, float width, float height, float dt)
        {
            if (!_settings.Enabled || width <= 0 || height <= 0)
                return;

            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
                dt = 1f / 30f;

            var size = new Size(width, height);

            // Эмиссия частиц ровным потоком.
            double emissionsPerSecond = Math.Clamp(_settings.Count * 1.2, 10, 1200);
            _particleBudget += emissionsPerSecond * dt;
            int count = (int)_particleBudget;
            if (count > 0)
            {
                _particleBudget -= count;
                Emit(count, dt);
            }

            _engine.Update(dt, size);
            _engine.Draw(ds);
        }

        private void Emit(int count, double dt)
        {
            if (count < 1) count = 1;

            UpdateWind(dt);

            double baseDrift = (_random.NextDouble() * 2 - 1) * 0.8;
            double drift = baseDrift;
            double angle = 90 + (_random.NextDouble() * 2 - 1) * 4;
            double spread = 22;

            if (_settings.WindVariable)
            {
                double wind = _windCurrent + _gustStrength;
                drift = baseDrift + wind;
                angle = 90 + _windAngleCurrent + (_random.NextDouble() * 2 - 1) * 4;
                spread = 22 + Math.Min(Math.Abs(wind) * 3, 25);
            }

            var shapes = _settings.Shapes is { Length: > 0 } ? _settings.Shapes : new[] { "circle" };
            string shape = shapes[_random.Next(shapes.Length)];
            double? ovalScalar = shape == "circle" ? 0.5 : null;

            double sizeJitter = 0.75 + _random.NextDouble() * 0.6;

            var options = new ConfettiCannonOptions
            {
                ParticleCount = count,
                Angle = angle,
                Spread = spread,
                StartVelocity = 4,
                Gravity = 0.35,
                Drift = drift,
                Ticks = Math.Max(20, _settings.Lifetime),
                Scalar = 0.6 * sizeJitter * Math.Clamp(_settings.SnowScale, 0.1, 4.0),
                Shapes = new List<string> { shape },
                OvalScalar = ovalScalar,
                Origin = new Point(_random.NextDouble(), -0.05),
                Colors = BuildColors(),
            };

            _engine.Enqueue(options);
        }

        private List<Color> BuildColors()
        {
            IReadOnlyList<Color> palette;

            if (!string.IsNullOrEmpty(_settings.ColorPreset) &&
                ConfettiService.ColorPresets.TryGetValue(_settings.ColorPreset, out var preset))
            {
                palette = preset;
            }
            else if (_settings.UseRainbowColors)
            {
                palette = RainbowColors;
            }
            else
            {
                palette = new[] { _settings.Color };
            }

            double opacity = Math.Clamp(_settings.Opacity, 0, 100) / 100.0;
            var colors = new List<Color>(palette.Count);
            int offset = palette.Count > 0 ? _random.Next(palette.Count) : 0;

            for (int i = 0; i < palette.Count; i++)
            {
                var c = palette[(i + offset) % palette.Count];
                colors.Add(Color.FromArgb((byte)(c.A * opacity), c.R, c.G, c.B));
            }

            return colors;
        }

        private void UpdateWind(double dt)
        {
            if (!_settings.WindVariable)
                return;

            if (_windTicksLeft <= 0)
            {
                _windTarget = (_random.NextDouble() * 2 - 1) * 2.5;
                _windAngleTarget = (_random.NextDouble() * 2 - 1) * 12;
                _windTicksLeft = 60 + _random.Next(120);
            }

            if (_gustTicksLeft <= 0 && _random.NextDouble() < 0.01)
            {
                _gustStrength = (_random.NextDouble() * 2 - 1) * 3.0;
                _gustTicksLeft = 20 + _random.Next(40);
            }

            _windCurrent += (_windTarget - _windCurrent) * Math.Min(1.0, dt * 0.5);
            _windAngleCurrent += (_windAngleTarget - _windAngleCurrent) * Math.Min(1.0, dt * 0.5);

            _windTicksLeft--;
            if (_gustTicksLeft > 0)
            {
                _gustTicksLeft--;
                _gustStrength *= Math.Pow(0.9, dt);
            }
        }
    }
}

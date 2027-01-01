using System;
using VK_UI3.DB;

namespace VK_UI3.Visualization.Antigravity
{
    /// <summary>
    /// Читает настройки Antigravity из <see cref="SettingsTable"/> и уведомляет
    /// подписчиков (контролы Antigravity, полноэкранный плеер) об их изменении.
    /// Благодаря этому параметры применяются сразу, без переоткрытия окна.
    /// </summary>
    public static class AntigravitySettingsStore
    {
        /// <summary>Настройки изменились; аргумент — свежий снимок значений.</summary>
        public static event EventHandler<AntigravitySettingsSnapshot>? Changed;

        /// <summary>Читает текущие настройки Antigravity из базы.</summary>
        public static AntigravitySettingsSnapshot Read()
        {
            bool GetBool(string key, bool def)
            {
                var s = SettingsTable.GetSetting(key);
                return s != null ? s.settingValue.Equals("1") : def;
            }

            int GetInt(string key, int def)
            {
                var s = SettingsTable.GetSetting(key);
                return s != null && int.TryParse(s.settingValue, out var v) ? v : def;
            }

            return new AntigravitySettingsSnapshot
            {
                Enabled = GetBool("antigravityEnabled", true),
                AudioReactive = GetBool("antigravityAudioReactive", true),
                LineMode = GetBool("antigravityLineMode", true),
                Interactive = GetBool("antigravityInteractive", true),
                ClickBurst = GetBool("antigravityClickBurst", true),
                AutoAnimate = GetBool("antigravityAutoAnimate", true),
                ParticleCount = GetInt("antigravityParticleCount", 1200),
                Opacity = GetInt("antigravityOpacity", 60) / 100.0,
                ColorMode = ClampEnum(
                    (AntigravityColorMode)GetInt("antigravityColorMode", 0),
                    AntigravityColorMode.Conic),
                Shape = ClampEnum(
                    (AntigravityParticleShape)GetInt("antigravityShape", 0),
                    AntigravityParticleShape.Capsule),
                MagnetRadius = GetInt("antigravityMagnetRadius", 170),
                RingRadius = GetInt("antigravityRingRadius", 120),
                WaveSpeed = GetInt("antigravityWaveSpeed", 40) / 100.0,
                WaveAmplitude = GetInt("antigravityWaveAmplitude", 100) / 100.0,
                WaveCount = GetInt("antigravityWaveCount", 3),
                ParticleSize = GetInt("antigravityParticleSize", 90) / 100.0,
                ColorSpeed = GetInt("antigravityColorSpeed", 5) / 100.0,
                RotationSpeed = GetInt("antigravityRotationSpeed", 0) / 100.0,
                DepthFactor = GetInt("antigravityDepthFactor", 100) / 100.0,
                PulseSpeed = GetInt("antigravityPulseSpeed", 300) / 100.0,
                FieldStrength = GetInt("antigravityFieldStrength", 10),
                Ambient = GetInt("antigravityAmbient", 25) / 100.0,
                Variance = GetInt("antigravityVariance", 100) / 100.0,
                LerpSpeed = GetInt("antigravityLerpSpeed", 5) / 100.0,
            };
        }

        /// <summary>Перечитывает настройки и уведомляет подписчиков.</summary>
        public static void NotifyChanged()
        {
            Changed?.Invoke(null, Read());
        }

        private static T ClampEnum<T>(T value, T fallback) where T : struct, Enum
            => Enum.IsDefined(value) ? value : fallback;
    }

    /// <summary>Снимок настроек Antigravity (значения из <see cref="SettingsTable"/>).</summary>
    public sealed class AntigravitySettingsSnapshot
    {
        public bool Enabled { get; init; }
        public bool AudioReactive { get; init; }
        public double AudioSmoothness { get; init; } = 0.6;
        public double AudioAmount { get; init; } = 1.0;
        public bool LineMode { get; init; }
        public bool Interactive { get; init; }
        public bool ClickBurst { get; init; }
        public bool AutoAnimate { get; init; }
        public int ParticleCount { get; init; }
        public double Opacity { get; init; }
        public AntigravityColorMode ColorMode { get; init; }
        public AntigravityParticleShape Shape { get; init; }
        public double MagnetRadius { get; init; }
        public double RingRadius { get; init; }
        public double WaveSpeed { get; init; }
        public double WaveAmplitude { get; init; }
        public int WaveCount { get; init; }
        public double ParticleSize { get; init; }
        public double ColorSpeed { get; init; }
        public double RotationSpeed { get; init; }
        public double DepthFactor { get; init; }
        public double PulseSpeed { get; init; }
        public double FieldStrength { get; init; }
        public double Ambient { get; init; }
        public double Variance { get; init; }
        public double LerpSpeed { get; init; }
    }
}

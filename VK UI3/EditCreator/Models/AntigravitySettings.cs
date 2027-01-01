using System;
using VK_UI3.Visualization.Antigravity;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Настройки фона Antigravity в эдите. Повторяют настройки из
    /// <see cref="AntigravitySettingsSnapshot"/> (раздел настроек приложения).
    /// </summary>
    public sealed class AntigravitySettings
    {
        /// <summary>Включить Antigravity в эдите.</summary>
        public bool Enabled { get; set; } = false;

        /// <summary>Общий масштаб частиц Antigravity (множитель размера).</summary>
        public double AntigravityScale { get; set; } = 1.0;

        /// <summary>Количество частиц.</summary>
        public int ParticleCount { get; set; } = 1200;

        /// <summary>Прозрачность (0..1).</summary>
        public double Opacity { get; set; } = 0.6;

        /// <summary>Режим окрашивания частиц.</summary>
        public AntigravityColorMode ColorMode { get; set; } = AntigravityColorMode.Conic;

        /// <summary>Форма частиц.</summary>
        public AntigravityParticleShape Shape { get; set; } = AntigravityParticleShape.Capsule;

        /// <summary>Радиус притяжения частиц к курсору.</summary>
        public double MagnetRadius { get; set; } = 170;

        /// <summary>Радиус кольца частиц.</summary>
        public double RingRadius { get; set; } = 120;

        /// <summary>Скорость волны по кольцу.</summary>
        public double WaveSpeed { get; set; } = 0.4;

        /// <summary>Амплитуда волны по кольцу.</summary>
        public double WaveAmplitude { get; set; } = 1.0;

        /// <summary>Число волн по кольцу.</summary>
        public int WaveCount { get; set; } = 3;

        /// <summary>Размер частиц.</summary>
        public double ParticleSize { get; set; } = 0.9;

        /// <summary>Скорость смены цвета.</summary>
        public double ColorSpeed { get; set; } = 0.05;

        /// <summary>Скорость вращения кольца.</summary>
        public double RotationSpeed { get; set; } = 0.0;

        /// <summary>Глубина сцены.</summary>
        public double DepthFactor { get; set; } = 1.0;

        /// <summary>Скорость пульсации частиц.</summary>
        public double PulseSpeed { get; set; } = 3.0;

        /// <summary>Сила поля.</summary>
        public double FieldStrength { get; set; } = 10.0;

        /// <summary>Базовая яркость частиц вне «магнита».</summary>
        public double Ambient { get; set; } = 0.25;

        /// <summary>Разброс пульсации частиц.</summary>
        public double Variance { get; set; } = 1.0;

        /// <summary>Скорость отклика частиц.</summary>
        public double LerpSpeed { get; set; } = 0.05;

        /// <summary>Автоанимация без курсора.</summary>
        public bool AutoAnimate { get; set; } = true;

        /// <summary>Реакция на музыку.</summary>
        public bool AudioReactive { get; set; } = true;

        /// <summary>Плавность реакции на музыку (0..1, больше — плавнее).</summary>
        public double AudioSmoothness { get; set; } = 0.6;

        /// <summary>Множитель силы реакции на музыку.</summary>
        public double AudioAmount { get; set; } = 1.0;

        /// <summary>Режим линии-осциллограммы.</summary>
        public bool LineMode { get; set; } = true;

        /// <summary>Реакция на курсор.</summary>
        public bool Interactive { get; set; } = true;

        /// <summary>Взрыв частиц по клику.</summary>
        public bool ClickBurst { get; set; } = true;
    }
}

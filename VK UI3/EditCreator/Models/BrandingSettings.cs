using System;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>Положение брендинга (иконка + название приложения) на кадре.</summary>
    public enum BrandingPosition
    {
        BottomLeft,
        BottomRight,
        TopLeft,
        TopRight,
    }

    /// <summary>
    /// Настройки брендинга эдита: иконка приложения, его название и
    /// полупрозрачная подложка с закруглёнными краями под ними.
    /// </summary>
    public sealed class BrandingSettings
    {
        /// <summary>Показывать брендинг на видео.</summary>
        public bool Enabled { get; set; } = false;

        /// <summary>Прозрачность подложки (0..1).</summary>
        public double Opacity { get; set; } = 0.6;

        /// <summary>Общий масштаб брендинга.</summary>
        public double Scale { get; set; } = 1.0;

        /// <summary>Угол кадра, в котором размещается брендинг.</summary>
        public BrandingPosition Position { get; set; } = BrandingPosition.BottomLeft;

        /// <summary>Название приложения.</summary>
        public string AppName { get; set; } = "Music M";
    }
}

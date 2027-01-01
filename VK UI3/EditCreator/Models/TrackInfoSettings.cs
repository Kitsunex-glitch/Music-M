using System;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>Положение плашки с информацией о треке на кадре.</summary>
    public enum TrackInfoPosition
    {
        BottomLeft,
        BottomCenter,
        BottomRight,
        TopLeft,
        TopCenter,
        TopRight,
    }

    /// <summary>
    /// Настройки слоя «Информация о треке»: картинка трека (обложка),
    /// его название и исполнитель на полупрозрачной подложке.
    /// </summary>
    public sealed class TrackInfoSettings
    {
        /// <summary>Показывать плашку на видео.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Общий масштаб плашки.</summary>
        public double Scale { get; set; } = 1.0;

        /// <summary>Прозрачность подложки (0..1).</summary>
        public double Opacity { get; set; } = 0.55;

        /// <summary>Угол/сторона кадра, в которой размещается плашка.</summary>
        public TrackInfoPosition Position { get; set; } = TrackInfoPosition.BottomLeft;

        /// <summary>Показывать картинку трека.</summary>
        public bool ShowCover { get; set; } = true;

        /// <summary>Показывать название трека.</summary>
        public bool ShowTitle { get; set; } = true;

        /// <summary>Показывать исполнителя.</summary>
        public bool ShowArtist { get; set; } = true;

        /// <summary>Базовый размер картинки трека в пикселях (до масштаба).</summary>
        public double CoverSize { get; set; } = 64;

        /// <summary>Базовый размер шрифта названия в пикселях (до масштаба).</summary>
        public double TitleFontSize { get; set; } = 26;

        /// <summary>Базовый размер шрифта исполнителя в пикселях (до масштаба).</summary>
        public double ArtistFontSize { get; set; } = 20;

        /// <summary>Скругление углов подложки и картинки.</summary>
        public double CornerRadius { get; set; } = 12;

        /// <summary>Отступ от края кадра.</summary>
        public double Margin { get; set; } = 24;
    }
}

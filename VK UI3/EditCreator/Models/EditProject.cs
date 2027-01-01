using System;
using System.Collections.ObjectModel;
using System.IO;
using VK_UI3.Controls.BetterLyric;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Пользовательский видеоклип, добавленный в эдит.
    /// </summary>
    public sealed class EditClip
    {
        public string Path { get; set; } = string.Empty;

        public string DisplayName => string.IsNullOrEmpty(Path) ? "Видео" : System.IO.Path.GetFileName(Path);

        /// <summary>Длительность клипа в секундах (0 — неизвестна).</summary>
        public double DurationSeconds { get; set; }

        public override string ToString() => DisplayName;
    }

    /// <summary>
    /// Проект эдита: трек, текст, обложка, клипы, тайминг и формат.
    /// </summary>
    public sealed class EditProject
    {
        /// <summary>Исходный трек VK (может быть null, если эдит строится по локальному файлу).</summary>
        public VkNet.Model.Attachments.Audio Track { get; set; }

        /// <summary>URL аудиопотока для декодирования.</summary>
        public string AudioUrl { get; set; } = string.Empty;

        /// <summary>Локальный путь к обложке (если уже скачана).</summary>
        public string CoverPath { get; set; }

        /// <summary>Байты обложки (если загружена в память).</summary>
        public byte[] CoverBytes { get; set; }

        /// <summary>Текст трека с таймингами (может быть null).</summary>
        public LyricData Lyrics { get; set; }

        /// <summary>Настройки отображения текста (как в BetterLyric).</summary>
        public LyricsSettings LyricsSettings { get; set; } = new();

        /// <summary>Настройки снежинок (как в настройках приложения).</summary>
        public SnowSettings SnowSettings { get; set; } = new();

        /// <summary>Настройки фона Antigravity (как в настройках приложения).</summary>
        public AntigravitySettings AntigravitySettings { get; set; } = new();

        /// <summary>Настройки брендинга (иконка + название приложения на видео).</summary>
        public BrandingSettings BrandingSettings { get; set; } = new();

        /// <summary>Настройки анимированного коллажа (фото/видео с «физикой»).</summary>
        public CollageSettings CollageSettings { get; set; } = new();

        /// <summary>
        /// Плавность «дёргания» обложки по амплитуде (0..1).
        /// Чем больше — тем сильнее сглаживается энергия.
        /// </summary>
        public double CoverPulseSmoothness { get; set; } = 0.5;

        /// <summary>
        /// Максимальное увеличение обложки от амплитуды (например, 0.06 = +6%).
        /// </summary>
        public double CoverPulseAmount { get; set; } = 0.06;

        /// <summary>Сила размытия фона обложки (0 — без размытия).</summary>
        public double CoverBlurAmount { get; set; } = 12.0;

        /// <summary>
        /// Порядок отрисовки слоёв (снизу вверх): "Cover", "Antigravity", "Lyrics", "Snow", "Branding", "Collage".
        /// </summary>
        public System.Collections.Generic.List<string> LayerOrder { get; set; } = new()
        {
            "Cover", "Antigravity", "Lyrics", "Snow", "Branding", "Collage"
        };

        /// <summary>Добавленные пользователем видео.</summary>
        public ObservableCollection<EditClip> Clips { get; } = new();

        /// <summary>Фото и видео для анимированного коллажа.</summary>
        public ObservableCollection<CollageItem> CollageItems { get; } = new();

        /// <summary>Начало фрагмента (секунды от начала трека).</summary>
        public double StartSeconds { get; set; }

        /// <summary>Конец фрагмента (секунды от начала трека).</summary>
        public double EndSeconds { get; set; }

        /// <summary>Выбранный формат/разрешение.</summary>
        public StoryFormat Format { get; set; } = StoryFormat.Story9x16;

        /// <summary>Длительность выбранного фрагмента.</summary>
        public double DurationSeconds => Math.Max(0, EndSeconds - StartSeconds);

        /// <summary>Полная длительность трека (секунды), если известна.</summary>
        public double TrackDurationSeconds { get; set; }

        public string TrackTitle => Track?.Title ?? "Трек";

        public string TrackArtist => Track?.Artist ?? string.Empty;

        public string OutputFileName
        {
            get
            {
                var baseName = string.IsNullOrWhiteSpace(TrackTitle) ? "edit" : TrackTitle;
                foreach (var c in System.IO.Path.GetInvalidFileNameChars())
                    baseName = baseName.Replace(c, '_');
                return $"{baseName}_{DateTime.Now:yyyyMMdd_HHmmss}.mp4";
            }
        }
    }
}

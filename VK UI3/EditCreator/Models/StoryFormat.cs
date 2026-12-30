using System.Collections.Generic;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Пресет формата/разрешения итогового видео (сторис).
    /// </summary>
    public sealed class StoryFormat
    {
        public string Id { get; init; } = string.Empty;

        /// <summary>Человекочитаемое название для UI.</summary>
        public string Label { get; init; } = string.Empty;

        public int Width { get; init; }

        public int Height { get; init; }

        public int Fps { get; init; } = 30;

        /// <summary>Короткая подпись с разрешением.</summary>
        public string ResolutionLabel => $"{Width}×{Height}";

        public override string ToString() => Label;

        public static readonly StoryFormat Story9x16 = new()
        {
            Id = "9x16",
            Label = "Сторис 9:16 — 1080×1920",
            Width = 1080,
            Height = 1920,
            Fps = 30
        };

        public static readonly StoryFormat Story9x16Hd = new()
        {
            Id = "9x16-hd",
            Label = "Сторис 9:16 — 720×1280",
            Width = 720,
            Height = 1280,
            Fps = 30
        };

        public static readonly StoryFormat Square1x1 = new()
        {
            Id = "1x1",
            Label = "Квадрат 1:1 — 1080×1080",
            Width = 1080,
            Height = 1080,
            Fps = 30
        };

        public static readonly StoryFormat Portrait4x5 = new()
        {
            Id = "4x5",
            Label = "Портрет 4:5 — 1080×1350",
            Width = 1080,
            Height = 1350,
            Fps = 30
        };

        public static readonly StoryFormat Landscape16x9 = new()
        {
            Id = "16x9",
            Label = "Горизонтальное 16:9 — 1920×1080",
            Width = 1920,
            Height = 1080,
            Fps = 30
        };

        public static readonly StoryFormat Landscape16x9Hd = new()
        {
            Id = "16x9-hd",
            Label = "Горизонтальное 16:9 — 1280×720",
            Width = 1280,
            Height = 720,
            Fps = 30
        };

        public static IReadOnlyList<StoryFormat> All { get; } = new[]
        {
            Story9x16,
            Story9x16Hd,
            Square1x1,
            Portrait4x5,
            Landscape16x9,
            Landscape16x9Hd
        };
    }
}

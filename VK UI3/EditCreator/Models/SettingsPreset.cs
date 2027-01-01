using System;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Именованный пресет настроек эдита: текст, снежинки, Antigravity и пульсация обложки.
    /// </summary>
    public sealed class SettingsPreset
    {
        public string Name { get; set; } = "Пресет";

        public LyricsSettings LyricsSettings { get; set; } = new();

        public SnowSettings SnowSettings { get; set; } = new();

        public AntigravitySettings AntigravitySettings { get; set; } = new();

        public BrandingSettings BrandingSettings { get; set; } = new();

        public CollageSettings CollageSettings { get; set; } = new();

        public double CoverPulseSmoothness { get; set; } = 0.5;

        public double CoverPulseAmount { get; set; } = 0.06;

        public double CoverBlurAmount { get; set; } = 12.0;

        public System.Collections.Generic.List<string> LayerOrder { get; set; } = new()
        {
            "Cover", "Antigravity", "Lyrics", "Snow", "Branding", "Collage"
        };

        public override string ToString() => Name;
    }
}

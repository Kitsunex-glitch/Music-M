using VK_UI3.Controls.BetterLyric;

namespace VK_UI3.Views.ModalsPages
{
    /// <summary>
    /// Единственный источник дефолтов для настроек текста песни.
    /// Используется и при первом запуске (нет записей в БД), и при сбросе.
    /// </summary>
    public static class LyricSettingsDefaults
    {
        public const LyricsTextAlignmentType Alignment = LyricsTextAlignmentType.Center;

        public const string FontFamily = "Segoe UI";

        public static readonly Windows.UI.Color TextColor = Microsoft.UI.Colors.White;
        public static readonly Windows.UI.Color StrokeColor = Microsoft.UI.Colors.White;
        public static readonly Windows.UI.Color GlowColor = Microsoft.UI.Colors.White;

        public const LyricsContentOrientation Orientation = LyricsContentOrientation.Vertical;
        public const bool AutoWrap = true;
        public const double TopOffset = 45;
        public const double OverallSpacing = 0.6;
        public const double InnerSpacing = 0.1;

        public const LyricFontWeight FontWeight = LyricFontWeight.SemiBold;
        public const double FontSize = 24;
        public const double TranslatedFontSize = 12;
        public const bool DynamicFontSize = true;
        public const double StrokeWidth = 0;
        public const bool Rtl = false;

        public const double PlayedOpacity = 100;
        public const double UnplayedOpacity = 35;
        public const double TranslatedOpacity = 70;

        public const AnimationEasingType EasingType = AnimationEasingType.Quad;
        public const AnimationEaseMode EasingMode = AnimationEaseMode.Out;
        public const double ScrollDuration = 500;
        public const double SyncThreshold = 150;

        public const bool Shadow = false;
        public const double PositionOffset = 0;
        public const bool ScrollViewer = true;

        public const LyricsWordByWordEffectMode WordByWord = LyricsWordByWordEffectMode.Auto;
        public const bool Blur = true;
        public const bool FadeOut = true;
        public const bool OutOfSight = true;

        public const bool Glow = true;
        public const LyricEffectScope GlowScope = LyricEffectScope.LongDurationSyllable;
        public const double GlowLongSyllable = 700;
        public const bool GlowAutoAmount = true;
        public const double GlowAmount = 8;

        public const bool Scale = true;
        public const double ScaleLongSyllable = 700;
        public const bool ScaleAutoAmount = true;
        public const double ScaleAmount = 115;

        public const bool Float = true;
        public const bool FloatAutoAmount = true;
        public const double FloatAmount = 8;
        public const double FloatDuration = 450;

        public const bool Fan = false;
        public const double FanAngle = 30;

        public const bool ThreeD = false;
        public const double ThreeDX = 30;
        public const double ThreeDY = 0;
        public const double ThreeDZ = 0;
        public const double ThreeDDepth = 1000;
        public const bool ThreeDAutoFit = false;

        public const bool Breathing = false;
        public const double BreathingIntensity = 80;

        // ---- Новые эффекты ----
        public const LyricsDistortionMode DistortionMode = LyricsDistortionMode.None;
        public const double WaveAmplitude = 12;
        public const double WaveLength = 220;
        public const double WaveSpeed = 60;
        public const double CurveAmount = 30;
        public const double CurveRadius = 600;
        public const bool Mirror = false;

        public const bool Trail = false;
        public const double TrailLength = 3;
        public const double TrailOffset = 6;
        public const double TrailOpacity = 30;

        public const bool KaraokeWave = false;
        public const double KaraokeWaveWidth = 0.35;
        public const double KaraokeWaveBoost = 1.35;

        public const bool ShadowEffect = false;
        public const double ShadowBlur = 4;
        public const double ShadowOffsetX = 0;
        public const double ShadowOffsetY = 2;
        public static readonly Windows.UI.Color ShadowColor = Windows.UI.Color.FromArgb(160, 0, 0, 0);

        // ---- Оптимизация ----
        public const bool MotionBlur = false;
        public const double MotionBlurAmount = 6;
        public const bool ThreeDSupersampling = false;
        public const double ThreeDSupersamplingScale = 2;
        public const bool MouseHitCache = true;
    }
}

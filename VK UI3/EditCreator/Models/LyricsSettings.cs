using System;
using Microsoft.UI;
using VK_UI3.Controls.BetterLyric;
using Windows.UI;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Настройки отображения текста в эдите. Повторяют свойства <see cref="BetterLyric"/>,
    /// чтобы текст в видео выглядел так же, как на экране.
    /// </summary>
    public sealed class LyricsSettings
    {
        // ---- Шрифт и раскладка ----
        /// <summary>Общий масштаб текста (множитель размера шрифта).</summary>
        public double LyricsScale { get; set; } = 1.0;
        public bool IsDynamicLyricsFontSize { get; set; } = true;
        public int OriginalLyricsFontSize { get; set; } = 24;
        public int TranslatedLyricsFontSize { get; set; } = 12;
        public int PhoneticLyricsFontSize { get; set; } = 12;
        public string LyricsWesternFontFamily { get; set; } = "Arial";
        public string LyricsCJKFontFamily { get; set; } = "Arial";
        public LyricFontWeight LyricsFontWeight { get; set; } = LyricFontWeight.SemiBold;
        public LyricsTextAlignmentType LyricsAlignmentType { get; set; } = LyricsTextAlignmentType.Center;
        public LyricsContentOrientation LyricsLineContentOrientation { get; set; } = LyricsContentOrientation.Vertical;
        public bool AutoWrap { get; set; } = true;
        public double LyricsLineOverallSpacingFactor { get; set; } = 0.6;
        public double LyricsLineInnerSpacingFactor { get; set; } = 0.1;
        public bool IsRightToLeftLyric { get; set; } = false;
        public int PlayingLineTopOffset { get; set; } = 45;

        // ---- Цвета и прозрачность ----
        public int PlayedOriginalLyricsOpacity { get; set; } = 100;
        public int UnplayedOriginalLyricsOpacity { get; set; } = 35;
        public int TranslatedLyricsOpacity { get; set; } = 70;
        public int PhoneticLyricsOpacity { get; set; } = 60;
        public Color NonCurrentLineFillColor { get; set; } = Colors.White;
        public Color PlayedCurrentLineFillColor { get; set; } = Colors.White;
        public Color UnplayedCurrentLineFillColor { get; set; } = Colors.White;
        public Color PlayedTextStrokeColor { get; set; } = Colors.White;
        public Color UnplayedTextStrokeColor { get; set; } = Colors.White;
        public Color LyricsTextColor { get; set; } = Colors.White;
        public Color LyricsStrokeColor { get; set; } = Colors.White;
        public Color LyricsGlowColor { get; set; } = Colors.White;
        public int LyricsFontStrokeWidth { get; set; } = 0;

        // ---- Эффекты ----
        public LyricsWordByWordEffectMode WordByWordEffectMode { get; set; } = LyricsWordByWordEffectMode.Auto;
        public bool IsLyricsBlurEffectEnabled { get; set; } = true;
        public bool IsLyricsFadeOutEffectEnabled { get; set; } = true;
        public bool IsLyricsOutOfSightEffectEnabled { get; set; } = true;
        public bool IsLyricsGlowEffectEnabled { get; set; } = true;
        public LyricEffectScope LyricsGlowEffectScope { get; set; } = LyricEffectScope.LongDurationSyllable;
        public int LyricsGlowEffectLongSyllableDuration { get; set; } = 700;
        public bool IsLyricsGlowEffectAmountAutoAdjust { get; set; } = true;
        public int LyricsGlowEffectAmount { get; set; } = 8;
        public bool IsLyricsShadowEffectEnabled { get; set; } = false;
        public bool IsLyricsScaleEffectEnabled { get; set; } = true;
        public int LyricsScaleEffectLongSyllableDuration { get; set; } = 700;
        public bool IsLyricsScaleEffectAmountAutoAdjust { get; set; } = true;
        public int LyricsScaleEffectAmount { get; set; } = 115;
        public bool IsLyricsFloatAnimationEnabled { get; set; } = true;
        public bool IsLyricsFloatAnimationAmountAutoAdjust { get; set; } = true;
        public int LyricsFloatAnimationAmount { get; set; } = 8;
        public int LyricsFloatAnimationDuration { get; set; } = 450;

        // ---- Скролл ----
        public AnimationEasingType LyricsScrollEasingType { get; set; } = AnimationEasingType.Quad;
        public AnimationEaseMode LyricsScrollEasingMode { get; set; } = AnimationEaseMode.Out;
        public int LyricsScrollDuration { get; set; } = 500;
        public int LyricsScrollTopDuration { get; set; } = 500;
        public int LyricsScrollBottomDuration { get; set; } = 500;
        public int LyricsScrollTopDelay { get; set; } = 0;
        public int LyricsScrollBottomDelay { get; set; } = 0;

        // ---- 3D / веер ----
        public bool IsFanLyricsEnabled { get; set; } = false;
        public int FanLyricsAngle { get; set; } = 30;
        public bool Is3DLyricsEnabled { get; set; } = false;
        public int Lyrics3DXAngle { get; set; } = 30;
        public int Lyrics3DYAngle { get; set; } = 0;
        public int Lyrics3DZAngle { get; set; } = 0;
        public bool Lyrics3DAutoFitLayout { get; set; } = false;
        public int Lyrics3DDepth { get; set; } = 1000;
        public bool Is3DSupersamplingEnabled { get; set; } = false;
        public int Lyrics3DSupersamplingScale { get; set; } = 2;

        // ---- Дыхание ----
        public bool IsLyricsBrethingEffectEnabled { get; set; } = false;
        public int LyricsBreathingIntensity { get; set; } = 80;

        // ---- Искажения ----
        public LyricsDistortionMode LyricsDistortionMode { get; set; } = LyricsDistortionMode.None;
        public double LyricsWaveAmplitude { get; set; } = 12;
        public double LyricsWaveLength { get; set; } = 220;
        public double LyricsWaveSpeed { get; set; } = 60;
        public double LyricsCurveAmount { get; set; } = 30;
        public double LyricsCurveRadius { get; set; } = 600;

        // ---- Доп. эффекты ----
        public bool IsLyricsMirrorEnabled { get; set; } = false;
        public bool IsLyricsTrailEffectEnabled { get; set; } = false;
        public int LyricsTrailLength { get; set; } = 3;
        public double LyricsTrailOffset { get; set; } = 6;
        public double LyricsTrailOpacity { get; set; } = 30;
        public bool IsLyricsKaraokeWaveEnabled { get; set; } = false;
        public double LyricsKaraokeWaveWidth { get; set; } = 0.35;
        public double LyricsKaraokeWaveBoost { get; set; } = 1.35;
        public double LyricsShadowBlur { get; set; } = 4;
        public double LyricsShadowOffsetX { get; set; } = 0;
        public double LyricsShadowOffsetY { get; set; } = 2;
        public Color LyricsShadowColor { get; set; } = Color.FromArgb(160, 0, 0, 0);
        public bool IsMotionBlurEnabled { get; set; } = false;
        public double MotionBlurAmount { get; set; } = 6;
        public bool IsMouseHitCacheEnabled { get; set; } = true;

        // ---- Перевод/фонетика ----
        public bool IsTranslationEnabled { get; set; } = true;
        public bool IsPhoneticEnabled { get; set; } = false;
    }
}

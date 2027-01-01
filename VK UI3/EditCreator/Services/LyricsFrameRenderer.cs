using System;
using System.Collections.Generic;
using Microsoft.Graphics.Canvas;
using Microsoft.UI;
using VK_UI3.Controls.BetterLyric;
using VK_UI3.EditCreator.Models;
using Windows.UI;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Рисует текст трека на кадре эдита тем же кодом, что и экранный <see cref="BetterLyric"/>:
    /// те же шрифты, цвета, свечение, масштаб, размытие и посимвольный прогресс.
    /// </summary>
    public sealed class LyricsFrameRenderer
    {
        private readonly BetterLyric _control;
        private readonly List<RenderLyricsLine> _lines;
        private readonly ValueTransition<double> _scrollTransition;
        private LyricsRenderConfig _config;
        private int _lastLineIndex = -1;
        private bool _isLayoutChanged = true;

        public LyricsFrameRenderer(LyricData data, float canvasWidth, float canvasHeight, LyricsSettings settings = null)
        {
            _control = new BetterLyric();
            settings ??= new LyricsSettings();

            ApplySettings(settings);

            _lines = BetterLyric.BuildRenderLines(data);
            _scrollTransition = new ValueTransition<double>(
                0,
                ValueTransition<double>.GetInterpolatorByEasingType(AnimationEasingType.Sine, AnimationEaseMode.Out),
                0.3);
            _config = BuildConfig(settings);
        }

        private void ApplySettings(LyricsSettings s)
        {
            _control.LyricsFontSizeScale = s.LyricsScale;
            _control.IsDynamicLyricsFontSize = s.IsDynamicLyricsFontSize;
            _control.OriginalLyricsFontSize = s.OriginalLyricsFontSize;
            _control.TranslatedLyricsFontSize = s.TranslatedLyricsFontSize;
            _control.PhoneticLyricsFontSize = s.PhoneticLyricsFontSize;
            _control.LyricsWesternFontFamily = s.LyricsWesternFontFamily;
            _control.LyricsCJKFontFamily = s.LyricsCJKFontFamily;
            _control.LyricsFontWeight = s.LyricsFontWeight;
            _control.LyricsAlignmentType = s.LyricsAlignmentType;
            _control.LyricsLineContentOrientation = s.LyricsLineContentOrientation;
            _control.AutoWrap = s.AutoWrap;
            _control.LyricsLineOverallSpacingFactor = s.LyricsLineOverallSpacingFactor;
            _control.LyricsLineInnerSpacingFactor = s.LyricsLineInnerSpacingFactor;
            _control.IsRightToLeftLyric = s.IsRightToLeftLyric;
            _control.PlayingLineTopOffset = s.PlayingLineTopOffset;

            _control.PlayedOriginalLyricsOpacity = s.PlayedOriginalLyricsOpacity;
            _control.UnplayedOriginalLyricsOpacity = s.UnplayedOriginalLyricsOpacity;
            _control.TranslatedLyricsOpacity = s.TranslatedLyricsOpacity;
            _control.PhoneticLyricsOpacity = s.PhoneticLyricsOpacity;
            _control.NonCurrentLineFillColor = s.NonCurrentLineFillColor;
            _control.PlayedCurrentLineFillColor = s.PlayedCurrentLineFillColor;
            _control.UnplayedCurrentLineFillColor = s.UnplayedCurrentLineFillColor;
            _control.PlayedTextStrokeColor = s.PlayedTextStrokeColor;
            _control.UnplayedTextStrokeColor = s.UnplayedTextStrokeColor;
            _control.LyricsTextColor = s.LyricsTextColor;
            _control.LyricsStrokeColor = s.LyricsStrokeColor;
            _control.LyricsGlowColor = s.LyricsGlowColor;
            _control.LyricsFontStrokeWidth = s.LyricsFontStrokeWidth;

            _control.WordByWordEffectMode = s.WordByWordEffectMode;
            _control.IsLyricsBlurEffectEnabled = s.IsLyricsBlurEffectEnabled;
            _control.IsLyricsFadeOutEffectEnabled = s.IsLyricsFadeOutEffectEnabled;
            _control.IsLyricsOutOfSightEffectEnabled = s.IsLyricsOutOfSightEffectEnabled;
            _control.IsLyricsGlowEffectEnabled = s.IsLyricsGlowEffectEnabled;
            _control.LyricsGlowEffectScope = s.LyricsGlowEffectScope;
            _control.LyricsGlowEffectLongSyllableDuration = s.LyricsGlowEffectLongSyllableDuration;
            _control.IsLyricsGlowEffectAmountAutoAdjust = s.IsLyricsGlowEffectAmountAutoAdjust;
            _control.LyricsGlowEffectAmount = s.LyricsGlowEffectAmount;
            _control.IsLyricsShadowEffectEnabled = s.IsLyricsShadowEffectEnabled;
            _control.IsLyricsScaleEffectEnabled = s.IsLyricsScaleEffectEnabled;
            _control.LyricsScaleEffectLongSyllableDuration = s.LyricsScaleEffectLongSyllableDuration;
            _control.IsLyricsScaleEffectAmountAutoAdjust = s.IsLyricsScaleEffectAmountAutoAdjust;
            _control.LyricsScaleEffectAmount = s.LyricsScaleEffectAmount;
            _control.IsLyricsFloatAnimationEnabled = s.IsLyricsFloatAnimationEnabled;
            _control.IsLyricsFloatAnimationAmountAutoAdjust = s.IsLyricsFloatAnimationAmountAutoAdjust;
            _control.LyricsFloatAnimationAmount = s.LyricsFloatAnimationAmount;
            _control.LyricsFloatAnimationDuration = s.LyricsFloatAnimationDuration;

            _control.LyricsScrollEasingType = s.LyricsScrollEasingType;
            _control.LyricsScrollEasingMode = s.LyricsScrollEasingMode;
            _control.LyricsScrollDuration = s.LyricsScrollDuration;
            _control.LyricsScrollTopDuration = s.LyricsScrollTopDuration;
            _control.LyricsScrollBottomDuration = s.LyricsScrollBottomDuration;
            _control.LyricsScrollTopDelay = s.LyricsScrollTopDelay;
            _control.LyricsScrollBottomDelay = s.LyricsScrollBottomDelay;

            _control.IsFanLyricsEnabled = s.IsFanLyricsEnabled;
            _control.FanLyricsAngle = s.FanLyricsAngle;
            _control.Is3DLyricsEnabled = s.Is3DLyricsEnabled;
            _control.Lyrics3DXAngle = s.Lyrics3DXAngle;
            _control.Lyrics3DYAngle = s.Lyrics3DYAngle;
            _control.Lyrics3DZAngle = s.Lyrics3DZAngle;
            _control.Lyrics3DAutoFitLayout = s.Lyrics3DAutoFitLayout;
            _control.Lyrics3DDepth = s.Lyrics3DDepth;
            _control.Is3DSupersamplingEnabled = s.Is3DSupersamplingEnabled;
            _control.Lyrics3DSupersamplingScale = s.Lyrics3DSupersamplingScale;

            _control.IsLyricsBrethingEffectEnabled = s.IsLyricsBrethingEffectEnabled;
            _control.LyricsBreathingIntensity = s.LyricsBreathingIntensity;

            _control.LyricsDistortionMode = s.LyricsDistortionMode;
            _control.LyricsWaveAmplitude = s.LyricsWaveAmplitude;
            _control.LyricsWaveLength = s.LyricsWaveLength;
            _control.LyricsWaveSpeed = s.LyricsWaveSpeed;
            _control.LyricsCurveAmount = s.LyricsCurveAmount;
            _control.LyricsCurveRadius = s.LyricsCurveRadius;

            _control.IsLyricsMirrorEnabled = s.IsLyricsMirrorEnabled;
            _control.IsLyricsTrailEffectEnabled = s.IsLyricsTrailEffectEnabled;
            _control.LyricsTrailLength = s.LyricsTrailLength;
            _control.LyricsTrailOffset = s.LyricsTrailOffset;
            _control.LyricsTrailOpacity = s.LyricsTrailOpacity;
            _control.IsLyricsKaraokeWaveEnabled = s.IsLyricsKaraokeWaveEnabled;
            _control.LyricsKaraokeWaveWidth = s.LyricsKaraokeWaveWidth;
            _control.LyricsKaraokeWaveBoost = s.LyricsKaraokeWaveBoost;
            _control.LyricsShadowBlur = s.LyricsShadowBlur;
            _control.LyricsShadowOffsetX = s.LyricsShadowOffsetX;
            _control.LyricsShadowOffsetY = s.LyricsShadowOffsetY;
            _control.LyricsShadowColor = s.LyricsShadowColor;
            _control.IsMotionBlurEnabled = s.IsMotionBlurEnabled;
            _control.MotionBlurAmount = s.MotionBlurAmount;
            _control.IsMouseHitCacheEnabled = s.IsMouseHitCacheEnabled;

            _control.IsTranslationEnabled = s.IsTranslationEnabled;
            _control.IsPhoneticEnabled = s.IsPhoneticEnabled;
        }

        private static LyricsRenderConfig BuildConfig(LyricsSettings s)
        {
            return new LyricsRenderConfig(
                s.WordByWordEffectMode,
                s.LyricsLineContentOrientation,
                s.Is3DLyricsEnabled,
                s.AutoWrap,
                s.IsLyricsBrethingEffectEnabled,
                s.IsLyricsFloatAnimationEnabled,
                s.IsLyricsGlowEffectEnabled,
                s.IsLyricsScaleEffectEnabled,
                s.IsRightToLeftLyric,
                s.IsFanLyricsEnabled,
                s.FanLyricsAngle,
                s.LyricsFontStrokeWidth,
                s.PlayingLineTopOffset,
                s.Lyrics3DXAngle,
                s.Lyrics3DYAngle,
                s.Lyrics3DZAngle,
                s.Lyrics3DDepth,
                s.LyricsGlowColor,
                s.LyricsDistortionMode,
                s.LyricsWaveAmplitude,
                s.LyricsWaveLength,
                s.LyricsWaveSpeed,
                s.LyricsCurveAmount,
                s.LyricsCurveRadius,
                s.IsLyricsMirrorEnabled,
                s.IsLyricsTrailEffectEnabled,
                s.LyricsTrailLength,
                s.LyricsTrailOffset,
                s.LyricsTrailOpacity,
                s.IsLyricsKaraokeWaveEnabled,
                s.LyricsKaraokeWaveWidth,
                s.LyricsKaraokeWaveBoost,
                s.IsLyricsShadowEffectEnabled,
                s.LyricsShadowBlur,
                s.LyricsShadowOffsetX,
                s.LyricsShadowOffsetY,
                s.LyricsShadowColor,
                s.Is3DSupersamplingEnabled,
                s.Lyrics3DSupersamplingScale);
        }

        public bool HasLyrics => _lines.Count > 0;

        /// <summary>Рисует текст на кадре. <paramref name="absoluteTimeMs"/> — время от начала трека.</summary>
        public void Draw(CanvasDrawingSession ds, double absoluteTimeMs, float canvasWidth, float canvasHeight, float energy)
        {
            if (_lines.Count == 0)
                return;

            int lineIndex = FindLineIndex(_lines, absoluteTimeMs);
            if (lineIndex < 0)
                return;

            if (_isLayoutChanged)
            {
                _control.MeasureAndArrange(ds, _lines, canvasWidth, canvasHeight, canvasWidth, canvasHeight);
                _isLayoutChanged = false;
            }

            var elapsed = TimeSpan.FromMilliseconds(33);
            bool lineChanged = lineIndex != _lastLineIndex;
            _lastLineIndex = lineIndex;

            // Смещаем полотно так, чтобы текущая строка оказалась на playingLineTopOffsetFactor.
            double targetScroll = BetterLyric.CalculateTargetScrollOffset(_lines, lineIndex) ?? 0;
            _scrollTransition.JumpTo(targetScroll);

            _control.UpdateLines(
                _lines,
                0,
                _lines.Count - 1,
                lineIndex,
                canvasWidth,
                canvasHeight,
                targetScroll,
                0.45,
                _scrollTransition,
                elapsed,
                false,
                _isLayoutChanged,
                lineChanged,
                false,
                false,
                absoluteTimeMs,
                false,
                false);

            var renderer = _control.Renderer;
            renderer.LyricsX = 0;
            renderer.LyricsY = 0;
            renderer.LyricsWidth = canvasWidth;
            renderer.LyricsHeight = canvasHeight;
            renderer.IsLyricsVisible = true;
            renderer.PlayingLineTopOffsetFactor = 0.45;
            renderer.CurrentProgressMs = absoluteTimeMs;
            renderer.PendingLineIndex = -1;
            renderer.StartVisibleLineIndex = 0;
            renderer.EndVisibleLineIndex = _lines.Count - 1;
            renderer.RenderConfig = _config;
            renderer.RenderLyricsLines = _lines;
            renderer.Update(ds, 0, 0);

            renderer.Draw(ds, ds);
        }

        /// <summary>
        /// Подбирает цвет текста под цвет обложки, чтобы текст не сливался с фоном.
        /// </summary>
        public void SetCoverColor(Color coverColor)
        {
            var textColor = ChooseTextColor(coverColor);

            _control.NonCurrentLineFillColor = textColor;
            _control.PlayedCurrentLineFillColor = textColor;
            _control.UnplayedCurrentLineFillColor = textColor;
            _control.LyricsGlowColor = textColor;

            _config = _config with { LyricsGlowColor = textColor };
        }

        private static Color ChooseTextColor(Color background)
        {
            // Яркость фона (0..1). На светлом фоне — тёмный текст, на тёмном — светлый.
            double luminance = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255.0;
            return luminance > 0.55
                ? Color.FromArgb(255, 20, 20, 20)
                : Color.FromArgb(255, 255, 255, 255);
        }

        private static int FindLineIndex(List<RenderLyricsLine> lines, double timeMs)
        {
            int result = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                double start = lines[i].StartMs;
                if (start <= timeMs)
                    result = i;
                else
                    break;
            }

            return result;
        }
    }
}

using System;
using System.Collections.Generic;
using Microsoft.Graphics.Canvas;
using Microsoft.UI;
using VK_UI3.Controls.BetterLyric;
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
        private readonly LyricsRenderConfig _config;
        private int _lastLineIndex = -1;
        private bool _isLayoutChanged = true;

        public LyricsFrameRenderer(LyricData data, float canvasWidth, float canvasHeight)
        {
            _control = new BetterLyric();

            // Настройки как в LyricsPage.xaml.
            _control.IsDynamicLyricsFontSize = true;
            _control.OriginalLyricsFontSize = 24;
            _control.LyricsFontWeight = LyricFontWeight.SemiBold;
            _control.LyricsWesternFontFamily = "Arial";
            _control.LyricsCJKFontFamily = "Arial";
            _control.LyricsAlignmentType = LyricsTextAlignmentType.Center;
            _control.AutoWrap = true;
            _control.IsLyricsGlowEffectEnabled = true;
            _control.IsLyricsBlurEffectEnabled = true;
            _control.IsLyricsScaleEffectEnabled = true;
            _control.IsLyricsFloatAnimationEnabled = true;
            _control.IsLyricsFadeOutEffectEnabled = true;
            _control.IsLyricsOutOfSightEffectEnabled = true;
            _control.WordByWordEffectMode = LyricsWordByWordEffectMode.Auto;
            _control.PlayedOriginalLyricsOpacity = 100;
            _control.UnplayedOriginalLyricsOpacity = 35;
            _control.NonCurrentLineFillColor = Colors.White;
            _control.PlayedCurrentLineFillColor = Colors.White;
            _control.UnplayedCurrentLineFillColor = Colors.White;
            _control.LyricsGlowColor = Colors.White;
            _control.LyricsFontStrokeWidth = 0;
            _control.PlayingLineTopOffset = 45;
            _control.LyricsLineOverallSpacingFactor = 0.6;
            _control.IsTranslationEnabled = true;
            _control.IsPhoneticEnabled = false;

            _lines = BetterLyric.BuildRenderLines(data);
            _scrollTransition = new ValueTransition<double>(0, null, 0.3);

            _config = new LyricsRenderConfig(
                LyricsWordByWordEffectMode.Auto,
                LyricsContentOrientation.Vertical,
                false,
                true,
                false,
                true,
                true,
                true,
                false,
                false,
                0,
                0,
                45,
                0,
                0,
                0,
                0,
                Colors.White,
                LyricsDistortionMode.None,
                0,
                220,
                0,
                0,
                600,
                false,
                false,
                3,
                6,
                0.3,
                false,
                0.35,
                1.35,
                false,
                4,
                0,
                2,
                Color.FromArgb(160, 0, 0, 0),
                false,
                2);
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

            _control.UpdateLines(
                _lines,
                0,
                _lines.Count - 1,
                lineIndex,
                canvasWidth,
                canvasHeight,
                0,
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
            renderer.RenderConfig = _config;
            renderer.RenderLyricsLines = _lines;
            renderer.Update(ds, 0, 0);

            renderer.Draw(ds, ds);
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

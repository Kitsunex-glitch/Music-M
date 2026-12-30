using System;
using System.Collections.Generic;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using VK_UI3.Controls.BetterLyric;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Рисует текущую строку текста трека на кадре эдита в стиле <see cref="BetterLyric"/>:
    /// белый SemiBold-текст (Arial), проигранная часть — 100%, непроигранная — 35%,
    /// белое свечение, без обводки, неактивные строки размыты.
    /// </summary>
    public sealed class LyricsFrameRenderer
    {
        private readonly LyricData _data;
        private readonly Color _playedColor;
        private readonly Color _unplayedColor;
        private readonly Color _glowColor;
        private readonly string _fontFamily;
        private readonly float _baseFontSize;

        public LyricsFrameRenderer(
            LyricData data,
            Color playedColor,
            Color unplayedColor,
            Color strokeColor,
            Color glowColor,
            string fontFamily = "Arial",
            float baseFontSize = 64f)
        {
            _data = data;
            _playedColor = playedColor;
            _unplayedColor = unplayedColor;
            _glowColor = glowColor;
            _fontFamily = string.IsNullOrWhiteSpace(fontFamily) ? "Arial" : fontFamily;
            _baseFontSize = baseFontSize;
        }

        public bool HasLyrics => _data?.LyricsLines != null && _data.LyricsLines.Count > 0;

        /// <summary>Рисует текст на кадре. <paramref name="absoluteTimeMs"/> — время от начала трека.</summary>
        public void Draw(CanvasDrawingSession ds, double absoluteTimeMs, float canvasWidth, float canvasHeight, float energy)
        {
            if (!HasLyrics)
                return;

            var lines = _data.LyricsLines;
            int index = FindLineIndex(lines, absoluteTimeMs);
            if (index < 0)
                return;

            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line.PrimaryText))
                return;

            float centerY = canvasHeight * 0.55f;
            float maxWidth = canvasWidth * 0.88f;

            DrawLine(ds, line, absoluteTimeMs, canvasWidth, centerY, maxWidth, energy, isCurrent: true);

            // Следующая строка — размытая и приглушённая, как в BetterLyric.
            if (index + 1 < lines.Count)
            {
                var next = lines[index + 1];
                if (!string.IsNullOrWhiteSpace(next.PrimaryText))
                {
                    float nextY = centerY + _baseFontSize * 1.9f;
                    DrawLine(ds, next, absoluteTimeMs, canvasWidth, nextY, maxWidth, energy, isCurrent: false);
                }
            }
        }

        private void DrawLine(
            CanvasDrawingSession ds,
            LyricLine line,
            double timeMs,
            float canvasWidth,
            float centerY,
            float maxWidth,
            float energy,
            bool isCurrent)
        {
            float fontSize = _baseFontSize;
            CanvasTextFormat format = CreateFormat(fontSize);
            CanvasTextLayout layout = new CanvasTextLayout(ds, line.PrimaryText, format, maxWidth, fontSize * 2.2f);

            // Авто-уменьшение шрифта, если строка не помещается.
            int guard = 0;
            while (layout.LayoutBounds.Width > maxWidth && fontSize > 18f && guard++ < 12)
            {
                layout.Dispose();
                format.Dispose();
                fontSize *= 0.88f;
                format = CreateFormat(fontSize);
                layout = new CanvasTextLayout(ds, line.PrimaryText, format, maxWidth, fontSize * 2.2f);
            }

            float textWidth = (float)layout.LayoutBounds.Width;
            float textHeight = (float)layout.LayoutBounds.Height;
            float originX = (canvasWidth - textWidth) / 2f;
            float originY = centerY - textHeight / 2f;

            using (var geometry = CanvasGeometry.CreateText(layout))
            {
                if (isCurrent)
                {
                    // Непроигранная часть — белая с прозрачностью 35%.
                    var unplayed = Color.FromArgb((byte)(_unplayedColor.A * 0.35f), _unplayedColor.R, _unplayedColor.G, _unplayedColor.B);
                    ds.FillGeometry(geometry, originX, originY, unplayed);

                    // Проигранная часть — белая, 100%, с белым свечением.
                    float progress = ComputeLineProgress(line, timeMs);
                    if (progress > 0f)
                    {
                        float progressX = originX + textWidth * Math.Clamp(progress, 0f, 1f);
                        var clip = new Rect(originX - 4, originY - 4, Math.Max(0, progressX - originX + 4), textHeight + 8);

                        // Свечение (белое, как в BetterLyric).
                        float glowStrength = 0.35f + 0.35f * Math.Clamp(energy, 0f, 1f);
                        for (int i = 3; i >= 1; i--)
                        {
                            var glow = Color.FromArgb((byte)(40 * glowStrength), _glowColor.R, _glowColor.G, _glowColor.B);
                            ds.DrawGeometry(geometry, originX, originY, glow, i * 6f);
                        }

                        using (ds.CreateLayer(1f, clip))
                        {
                            ds.FillGeometry(geometry, originX, originY, _playedColor);
                        }
                    }
                }
                else
                {
                    // Неактивная строка — размытая и полупрозрачная.
                    var unplayed = Color.FromArgb((byte)(_unplayedColor.A * 0.35f), _unplayedColor.R, _unplayedColor.G, _unplayedColor.B);
                    ds.FillGeometry(geometry, originX, originY, unplayed);
                }
            }

            layout.Dispose();
            format.Dispose();
        }

        private CanvasTextFormat CreateFormat(float fontSize)
        {
            return new CanvasTextFormat
            {
                FontFamily = _fontFamily,
                FontSize = fontSize,
                FontWeight = new Windows.UI.Text.FontWeight { Weight = 600 }, // SemiBold
                WordWrapping = CanvasWordWrapping.NoWrap,
                HorizontalAlignment = CanvasHorizontalAlignment.Center,
                VerticalAlignment = CanvasVerticalAlignment.Center,
                TrimmingGranularity = CanvasTextTrimmingGranularity.Character
            };
        }

        private static int FindLineIndex(List<LyricLine> lines, double timeMs)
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

        private static float ComputeLineProgress(LyricLine line, double timeMs)
        {
            double start = line.StartMs;
            double end = line.EndMs ?? start;
            double duration = end - start;
            if (duration <= 0)
                return 1f;

            double p = (timeMs - start) / duration;
            return (float)Math.Clamp(p, 0.0, 1.0);
        }
    }
}

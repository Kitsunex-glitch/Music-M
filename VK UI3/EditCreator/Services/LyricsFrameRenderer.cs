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
    /// Рисует текущую строку текста трека (с караоке-прогрессом) на кадре эдита.
    /// Использует те же данные <see cref="LyricData"/>, что и красивый просмотр текста,
    /// и повторяет его визуальный стиль (заливка, обводка, свечение, подсветка).
    /// </summary>
    public sealed class LyricsFrameRenderer
    {
        private readonly LyricData _data;
        private readonly Color _playedColor;
        private readonly Color _unplayedColor;
        private readonly Color _strokeColor;
        private readonly Color _glowColor;
        private readonly string _fontFamily;
        private readonly float _baseFontSize;

        public LyricsFrameRenderer(
            LyricData data,
            Color playedColor,
            Color unplayedColor,
            Color strokeColor,
            Color glowColor,
            string fontFamily = "Segoe UI",
            float baseFontSize = 64f)
        {
            _data = data;
            _playedColor = playedColor;
            _unplayedColor = unplayedColor;
            _strokeColor = strokeColor;
            _glowColor = glowColor;
            _fontFamily = string.IsNullOrWhiteSpace(fontFamily) ? "Segoe UI" : fontFamily;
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

            float progress = ComputeProgress(line, absoluteTimeMs);

            // Затемняющая подложка в нижней части кадра для читаемости.
            DrawReadabilityGradient(ds, canvasWidth, canvasHeight);

            float centerY = canvasHeight * 0.62f;
            float maxWidth = canvasWidth * 0.88f;

            DrawLine(ds, line.PrimaryText, progress, canvasWidth, centerY, maxWidth, energy, isCurrent: true);

            // Следующая строка — приглушённо, для контекста.
            if (index + 1 < lines.Count)
            {
                var next = lines[index + 1];
                if (!string.IsNullOrWhiteSpace(next.PrimaryText))
                {
                    float nextY = centerY + _baseFontSize * 1.9f;
                    DrawLine(ds, next.PrimaryText, 0f, canvasWidth, nextY, maxWidth, energy, isCurrent: false);
                }
            }
        }

        private void DrawLine(
            CanvasDrawingSession ds,
            string text,
            float progress,
            float canvasWidth,
            float centerY,
            float maxWidth,
            float energy,
            bool isCurrent)
        {
            float fontSize = _baseFontSize;
            CanvasTextFormat format = CreateFormat(fontSize);
            CanvasTextLayout layout = new CanvasTextLayout(ds, text, format, maxWidth, fontSize * 2.2f);

            // Авто-уменьшение шрифта, если строка не помещается.
            int guard = 0;
            while (layout.LayoutBounds.Width > maxWidth && fontSize > 18f && guard++ < 12)
            {
                layout.Dispose();
                format.Dispose();
                fontSize *= 0.88f;
                format = CreateFormat(fontSize);
                layout = new CanvasTextLayout(ds, text, format, maxWidth, fontSize * 2.2f);
            }

            float textWidth = (float)layout.LayoutBounds.Width;
            float textHeight = (float)layout.LayoutBounds.Height;
            float originX = (canvasWidth - textWidth) / 2f;
            float originY = centerY - textHeight / 2f;

            using (var geometry = CanvasGeometry.CreateText(layout))
            {
                // Свечение (несколько полупрозрачных обводок).
                if (isCurrent)
                {
                    float glowStrength = 0.35f + 0.35f * Math.Clamp(energy, 0f, 1f);
                    for (int i = 3; i >= 1; i--)
                    {
                        var glow = Color.FromArgb((byte)(40 * glowStrength), _glowColor.R, _glowColor.G, _glowColor.B);
                        ds.DrawGeometry(geometry, originX, originY, glow, i * 6f);
                    }
                }

                // Обводка.
                ds.DrawGeometry(geometry, originX, originY, _strokeColor, isCurrent ? 4f : 2.5f);

                // Непроигранная часть.
                var unplayed = isCurrent
                    ? _unplayedColor
                    : Color.FromArgb((byte)(_unplayedColor.A * 0.55f), _unplayedColor.R, _unplayedColor.G, _unplayedColor.B);
                ds.FillGeometry(geometry, originX, originY, unplayed);

                // Проигранная часть (караоке-заливка с обрезкой по прогрессу).
                if (isCurrent && progress > 0f)
                {
                    float progressX = originX + textWidth * Math.Clamp(progress, 0f, 1f);
                    var clip = new Rect(originX - 4, originY - 4, Math.Max(0, progressX - originX + 4), textHeight + 8);
                    using (ds.CreateLayer(1f, clip))
                    {
                        ds.FillGeometry(geometry, originX, originY, _playedColor);
                    }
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
                FontWeight = new Windows.UI.Text.FontWeight { Weight = 700 },
                WordWrapping = CanvasWordWrapping.NoWrap,
                HorizontalAlignment = CanvasHorizontalAlignment.Center,
                VerticalAlignment = CanvasVerticalAlignment.Center,
                TrimmingGranularity = CanvasTextTrimmingGranularity.Character
            };
        }

        private static void DrawReadabilityGradient(CanvasDrawingSession ds, float width, float height)
        {
            var rect = new Rect(0, height * 0.35f, width, height * 0.65f);
            using var brush = new Microsoft.Graphics.Canvas.Brushes.CanvasLinearGradientBrush(
                ds,
                Color.FromArgb(0, 0, 0, 0),
                Color.FromArgb(190, 0, 0, 0));
            ds.FillRectangle(rect, brush);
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

        private static float ComputeProgress(LyricLine line, double timeMs)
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

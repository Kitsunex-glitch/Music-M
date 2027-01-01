using System;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using VK_UI3.EditCreator.Models;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Рисует слой «Информация о треке»: картинку трека (обложку), его название
    /// и исполнителя на полупрозрачной подложке с закруглёнными краями.
    /// </summary>
    public sealed class TrackInfoFrameRenderer
    {
        private readonly TrackInfoSettings _settings;
        private CanvasTextFormat _titleFormat;
        private CanvasTextFormat _artistFormat;

        public TrackInfoFrameRenderer(TrackInfoSettings settings)
        {
            _settings = settings ?? new TrackInfoSettings();
        }

        public void Draw(
            CanvasDrawingSession ds,
            float width,
            float height,
            CanvasBitmap cover,
            string title,
            string artist)
        {
            if (!_settings.Enabled)
                return;

            float scale = (float)Math.Clamp(_settings.Scale, 0.2, 4.0);
            float coverSize = (float)Math.Clamp(_settings.CoverSize, 16, 512) * scale;
            float titleFont = (float)Math.Clamp(_settings.TitleFontSize, 8, 200) * scale;
            float artistFont = (float)Math.Clamp(_settings.ArtistFontSize, 8, 200) * scale;
            float padding = 12f * scale;
            float gap = 12f * scale;
            float margin = (float)Math.Clamp(_settings.Margin, 0, 400) * scale;
            float radius = (float)Math.Clamp(_settings.CornerRadius, 0, 200) * scale;

            bool showCover = _settings.ShowCover && cover != null;
            bool showTitle = _settings.ShowTitle && !string.IsNullOrWhiteSpace(title);
            bool showArtist = _settings.ShowArtist && !string.IsNullOrWhiteSpace(artist);

            if (!showCover && !showTitle && !showArtist)
                return;

            _titleFormat ??= new CanvasTextFormat
            {
                FontFamily = "Segoe UI",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                WordWrapping = CanvasWordWrapping.NoWrap,
                TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
                TrimmingSign = CanvasTrimmingSign.Ellipsis,
                VerticalAlignment = CanvasVerticalAlignment.Top,
                HorizontalAlignment = CanvasHorizontalAlignment.Left,
            };
            _titleFormat.FontSize = titleFont;

            _artistFormat ??= new CanvasTextFormat
            {
                FontFamily = "Segoe UI",
                FontWeight = Microsoft.UI.Text.FontWeights.Normal,
                WordWrapping = CanvasWordWrapping.NoWrap,
                TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
                TrimmingSign = CanvasTrimmingSign.Ellipsis,
                VerticalAlignment = CanvasVerticalAlignment.Top,
                HorizontalAlignment = CanvasHorizontalAlignment.Left,
            };
            _artistFormat.FontSize = artistFont;

            float maxTextWidth = Math.Max(
                40f,
                width - margin * 2f - padding * 2f - (showCover ? coverSize + gap : 0f));

            float titleW = 0f, titleH = 0f, artistW = 0f, artistH = 0f;

            if (showTitle)
            {
                using var layout = new CanvasTextLayout(ds, title, _titleFormat, maxTextWidth, titleFont * 2f);
                titleW = (float)layout.LayoutBounds.Width;
                titleH = (float)layout.LayoutBounds.Height;
            }

            if (showArtist)
            {
                using var layout = new CanvasTextLayout(ds, artist, _artistFormat, maxTextWidth, artistFont * 2f);
                artistW = (float)layout.LayoutBounds.Width;
                artistH = (float)layout.LayoutBounds.Height;
            }

            float textW = Math.Max(titleW, artistW);
            float lineGap = showTitle && showArtist ? 4f * scale : 0f;
            float textH = titleH + lineGap + artistH;

            float contentW = (showCover ? coverSize + (textW > 0f ? gap : 0f) : 0f) + textW;
            float contentH = Math.Max(showCover ? coverSize : 0f, textH);

            float boxW = contentW + padding * 2f;
            float boxH = contentH + padding * 2f;

            float x, y;
            switch (_settings.Position)
            {
                case TrackInfoPosition.TopLeft:
                    x = margin;
                    y = margin;
                    break;
                case TrackInfoPosition.TopCenter:
                    x = (width - boxW) / 2f;
                    y = margin;
                    break;
                case TrackInfoPosition.TopRight:
                    x = width - margin - boxW;
                    y = margin;
                    break;
                case TrackInfoPosition.BottomCenter:
                    x = (width - boxW) / 2f;
                    y = height - margin - boxH;
                    break;
                case TrackInfoPosition.BottomRight:
                    x = width - margin - boxW;
                    y = height - margin - boxH;
                    break;
                default:
                    x = margin;
                    y = height - margin - boxH;
                    break;
            }

            byte alpha = (byte)Math.Clamp(_settings.Opacity * 255.0, 0, 255);
            ds.FillRoundedRectangle(new Rect(x, y, boxW, boxH), radius, radius, Color.FromArgb(alpha, 0, 0, 0));

            float cursorX = x + padding;

            if (showCover)
            {
                var coverRect = new Rect(cursorX, y + (boxH - coverSize) / 2f, coverSize, coverSize);
                DrawRoundedBitmap(ds, cover, coverRect, radius);
                cursorX += coverSize + (textW > 0f ? gap : 0f);
            }

            if (textW > 0f)
            {
                float textY = y + (boxH - textH) / 2f;

                if (showTitle)
                {
                    ds.DrawText(
                        title,
                        new Rect(cursorX, textY, maxTextWidth, titleH + 2f),
                        Color.FromArgb(255, 255, 255, 255),
                        _titleFormat);
                    textY += titleH + lineGap;
                }

                if (showArtist)
                {
                    ds.DrawText(
                        artist,
                        new Rect(cursorX, textY, maxTextWidth, artistH + 2f),
                        Color.FromArgb(210, 255, 255, 255),
                        _artistFormat);
                }
            }
        }

        /// <summary>Рисует картинку квадратным кропом по центру и со скруглёнными углами.</summary>
        private static void DrawRoundedBitmap(CanvasDrawingSession ds, CanvasBitmap bitmap, Rect dest, float radius)
        {
            try
            {
                float bw = bitmap.SizeInPixels.Width;
                float bh = bitmap.SizeInPixels.Height;
                float side = Math.Min(bw, bh);

                var source = new Rect(
                    (bw - side) / 2.0,
                    (bh - side) / 2.0,
                    side,
                    side);

                using var geometry = CanvasGeometry.CreateRoundedRectangle(ds.Device, dest, radius, radius);
                using (ds.CreateLayer(1f, geometry))
                {
                    ds.DrawImage(bitmap, dest, source, 1f, CanvasImageInterpolation.HighQualityCubic);
                }
            }
            catch
            {
                try { ds.DrawImage(bitmap, dest); } catch { /* ignore */ }
            }
        }
    }
}

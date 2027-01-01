using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using VK_UI3.EditCreator.Models;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Рисует брендинг эдита: иконку приложения, его название и полупрозрачную
    /// подложку с закруглёнными краями под ними.
    /// </summary>
    public sealed class BrandingFrameRenderer
    {
        private readonly BrandingSettings _settings;
        private CanvasBitmap _icon;
        private CanvasTextFormat _textFormat;

        public BrandingFrameRenderer(BrandingSettings settings)
        {
            _settings = settings ?? new BrandingSettings();
        }

        public async Task LoadAsync(CanvasDevice device)
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "Assets", "StoreLogo.scale-400.png");
                if (File.Exists(path))
                    _icon = await CanvasBitmap.LoadAsync(device, path);
            }
            catch
            {
                // иконка необязательна — нарисуем заглушку
            }
        }

        public void Draw(CanvasDrawingSession ds, float width, float height)
        {
            if (!_settings.Enabled)
                return;

            float scale = (float)Math.Clamp(_settings.Scale, 0.2, 4.0);
            float iconSize = 48f * scale;
            float fontSize = 28f * scale;
            float padding = 12f * scale;
            float gap = 10f * scale;
            float margin = 24f * scale;

            _textFormat ??= new CanvasTextFormat
            {
                FontFamily = "Segoe UI",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = CanvasVerticalAlignment.Center,
                HorizontalAlignment = CanvasHorizontalAlignment.Left,
            };
            _textFormat.FontSize = fontSize;

            string text = string.IsNullOrWhiteSpace(_settings.AppName) ? "Music M" : _settings.AppName;
            using var layout = new CanvasTextLayout(ds, text, _textFormat, 2000, 200);
            float textW = (float)layout.LayoutBounds.Width;
            float textH = (float)layout.LayoutBounds.Height;

            float contentW = iconSize + gap + textW;
            float contentH = Math.Max(iconSize, textH);
            float boxW = contentW + padding * 2;
            float boxH = contentH + padding * 2;

            float x, y;
            switch (_settings.Position)
            {
                case BrandingPosition.TopLeft:
                    x = margin;
                    y = margin;
                    break;
                case BrandingPosition.TopRight:
                    x = width - margin - boxW;
                    y = margin;
                    break;
                case BrandingPosition.BottomRight:
                    x = width - margin - boxW;
                    y = height - margin - boxH;
                    break;
                default:
                    x = margin;
                    y = height - margin - boxH;
                    break;
            }

            byte alpha = (byte)Math.Clamp(_settings.Opacity * 255.0, 0, 255);
            ds.FillRoundedRectangle(new Rect(x, y, boxW, boxH), 12f * scale, 12f * scale, Color.FromArgb(alpha, 0, 0, 0));

            float iconX = x + padding;
            float iconY = y + (boxH - iconSize) / 2f;
            if (_icon != null)
            {
                ds.DrawImage(_icon, new Rect(iconX, iconY, iconSize, iconSize));
            }
            else
            {
                ds.FillRoundedRectangle(new Rect(iconX, iconY, iconSize, iconSize), 8f * scale, 8f * scale, Color.FromArgb(255, 120, 80, 255));
            }

            float textX = iconX + iconSize + gap;
            float textY = y + boxH / 2f;
            ds.DrawText(text, new System.Numerics.Vector2(textX, textY), Color.FromArgb(255, 255, 255, 255), _textFormat);
        }
    }
}

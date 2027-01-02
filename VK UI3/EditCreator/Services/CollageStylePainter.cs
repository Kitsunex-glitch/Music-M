using System;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using VK_UI3.EditCreator.Models;
using Windows.Foundation;
using Windows.UI;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>Контекст отрисовки одной карточки коллажа.</summary>
    internal sealed class CollageCardContext
    {
        /// <summary>Исходный битмап (нужен для размеров).</summary>
        public CanvasBitmap Bitmap;

        /// <summary>Изображение с применёнными эффектами стиля (может совпадать с Bitmap).</summary>
        public ICanvasImage Image;

        /// <summary>Исходный прямоугольник картинки в пикселях битмапа.</summary>
        public Rect SourceRect;

        public float Width;
        public float Height;
        public float Alpha;
        public double LocalSeconds;
        public double DurationSeconds;
        public float Energy;
        public int Slot;

        /// <summary>Визуальный стиль именно этой карточки.</summary>
        public CollageStyle Style;

        /// <summary>Показывать «рубашку» карточки (3D-переворот).</summary>
        public bool ShowBack;

        public CollageSettings Settings;
    }

    /// <summary>
    /// Рисует карточку коллажа в выбранном визуальном стиле.
    /// Координаты локальные: картинка занимает прямоугольник (0, 0, Width, Height),
    /// рамки и оверлеи рисуются вокруг и поверх неё.
    /// </summary>
    internal static class CollageStylePainter
    {
        public static void Draw(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            if (ds == null || ctx?.Bitmap == null || ctx.Width <= 1f || ctx.Height <= 1f)
                return;

            if (ctx.Image == null)
                ctx.Image = ctx.Bitmap;

            if (ctx.ShowBack)
            {
                DrawCardBack(ds, ctx);
                return;
            }

            switch (ctx.Style)
            {
                case CollageStyle.Polaroid:
                    DrawPolaroid(ds, ctx);
                    break;
                case CollageStyle.GlossyPolaroid:
                    DrawGlossyPolaroid(ds, ctx);
                    break;
                case CollageStyle.Vintage8mm:
                    DrawVintage8mm(ds, ctx);
                    break;
                case CollageStyle.ContactSheet:
                    DrawContactSheet(ds, ctx);
                    break;
                case CollageStyle.Vhs:
                    DrawVhs(ds, ctx);
                    break;
                case CollageStyle.Scrapbook:
                    DrawScrapbook(ds, ctx);
                    break;
                case CollageStyle.Viewfinder:
                    DrawViewfinder(ds, ctx);
                    break;
                case CollageStyle.PhotoBooth:
                    DrawPhotoBooth(ds, ctx);
                    break;
                case CollageStyle.SlideProjector:
                    DrawSlideProjector(ds, ctx);
                    break;
                case CollageStyle.LightTable:
                    DrawLightTable(ds, ctx);
                    break;
                case CollageStyle.Zine:
                    DrawZine(ds, ctx);
                    break;
                case CollageStyle.RetroDesktop:
                    DrawRetroDesktop(ds, ctx);
                    break;
                case CollageStyle.Vinyl:
                    DrawVinyl(ds, ctx);
                    break;
                case CollageStyle.Postcard:
                    DrawPostcard(ds, ctx);
                    break;
                case CollageStyle.InvestigationBoard:
                    DrawInvestigationBoard(ds, ctx);
                    break;
                case CollageStyle.NeonSign:
                    DrawNeonSign(ds, ctx);
                    break;
                case CollageStyle.Hologram:
                    DrawHologram(ds, ctx);
                    break;
                case CollageStyle.ComicPanel:
                    DrawComicPanel(ds, ctx);
                    break;
                case CollageStyle.Blueprint:
                    DrawBlueprint(ds, ctx);
                    break;
                case CollageStyle.Sticker:
                    DrawSticker(ds, ctx);
                    break;
                default:
                    DrawGravity(ds, ctx);
                    break;
            }
        }

        // ---- Рубашка карточки (для 3D-переворота) ----

        private static void DrawCardBack(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;
            float radius = (float)Math.Clamp(ctx.Settings.CornerRadius, 0.0, Math.Min(w, h) * 0.5);

            DrawShadow(ds, ctx, new Rect(0, 0, w, h), radius);

            // Тёмная «рубашка».
            ds.FillRoundedRectangle(new Rect(0, 0, w, h), radius, radius,
                WithAlpha(Color.FromArgb(255, 30, 36, 52), ctx.Alpha));

            // Диагональный узор.
            var line = Color.FromArgb((byte)(38 * ctx.Alpha), 255, 255, 255);
            float step = Math.Max(14f, w * 0.07f);

            using (var geometry = CanvasGeometry.CreateRoundedRectangle(ds, new Rect(0, 0, w, h), radius, radius))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                for (float i = -h; i < w + h; i += step)
                    ds.DrawLine(i, 0, i + h, h, line, 1.5f);
            }

            // Рамка.
            ds.DrawRoundedRectangle(new Rect(0, 0, w, h), radius, radius,
                WithAlpha(Color.FromArgb(255, 90, 100, 120), ctx.Alpha), Math.Max(2f, w * 0.01f));
        }

        // ---- Базовый стиль ----

        private static void DrawGravity(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;
            float radius = (float)Math.Clamp(ctx.Settings.CornerRadius, 0.0, Math.Min(w, h) * 0.5);

            DrawShadow(ds, ctx, new Rect(0, 0, w, h), radius);

            using (var geometry = CanvasGeometry.CreateRoundedRectangle(ds, new Rect(0, 0, w, h), radius, radius))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            if (ctx.Settings.ShowBorder && ctx.Settings.BorderWidth > 0.1)
            {
                ds.DrawRoundedRectangle(
                    new Rect(0, 0, w, h),
                    radius,
                    radius,
                    WithAlpha(Color.FromArgb(255, 255, 255, 255), ctx.Alpha),
                    (float)ctx.Settings.BorderWidth);
            }
        }

        // ---- 1. Polaroid ----

        private static void DrawPolaroid(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float side = w * 0.055f;
            float top = w * 0.055f;
            float bottom = w * 0.20f;

            var frame = new Rect(-side, -top, w + side * 2, h + top + bottom);
            float radius = 6f;

            DrawShadow(ds, ctx, frame, radius);

            // Белая рамка.
            ds.FillRoundedRectangle(frame, radius, radius, WithAlpha(Color.FromArgb(255, 250, 250, 248), ctx.Alpha));

            // Картинка внутри.
            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Проявление снимка: тёмная пелена, которая постепенно сходит.
            double develop = Math.Clamp(ctx.LocalSeconds / 1.6, 0.0, 1.0);
            if (develop < 1.0)
            {
                byte a = (byte)Math.Clamp(215.0 * (1.0 - develop) * ctx.Alpha, 0.0, 255.0);
                ds.FillRectangle(new Rect(0, 0, w, h), Color.FromArgb(a, 38, 46, 40));
            }

            // Вспышка в момент появления.
            if (ctx.LocalSeconds < 0.14)
            {
                byte a = (byte)Math.Clamp(255.0 * (1.0 - ctx.LocalSeconds / 0.14) * ctx.Alpha, 0.0, 255.0);
                ds.FillRoundedRectangle(frame, radius, radius, Color.FromArgb(a, 255, 255, 255));
            }
        }

        // ---- 1b. Глянцевый Polaroid ----

        private static void DrawGlossyPolaroid(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float side = w * 0.055f;
            float top = w * 0.055f;
            float bottom = w * 0.20f;

            var frame = new Rect(-side, -top, w + side * 2, h + top + bottom);
            float radius = 8f;

            DrawShadow(ds, ctx, frame, radius);

            // Белая глянцевая рамка с лёгким градиентом.
            using (var frameBrush = new CanvasLinearGradientBrush(ds,
                Color.FromArgb(255, 255, 255, 255),
                Color.FromArgb(255, 232, 234, 238))
            {
                StartPoint = new Vector2(0, -top),
                EndPoint = new Vector2(0, h + bottom),
            })
            {
                ds.FillRoundedRectangle(frame, radius, radius, WithAlpha(Color.FromArgb(255, 255, 255, 255), ctx.Alpha));
                ds.FillRoundedRectangle(frame, radius, radius, frameBrush);
            }

            // Картинка внутри.
            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Внутренняя тень по верхнему краю — эффект глубины.
            using (var innerShadow = new CanvasLinearGradientBrush(ds,
                Color.FromArgb((byte)(70 * ctx.Alpha), 0, 0, 0),
                Color.FromArgb(0, 0, 0, 0))
            {
                StartPoint = new Vector2(0, 0),
                EndPoint = new Vector2(0, h * 0.10f),
            })
            {
                ds.FillRectangle(new Rect(0, 0, w, h * 0.10f), innerShadow);
            }

            // Диагональный глянцевый блик.
            float shift = (float)((ctx.LocalSeconds * 0.35) % 1.0);
            float bandCenter = 0.15f + shift * 0.7f;

            using (var sheen = new CanvasLinearGradientBrush(ds, new[]
            {
                new CanvasGradientStop { Position = 0.0f, Color = Color.FromArgb(0, 255, 255, 255) },
                new CanvasGradientStop { Position = Math.Max(0.0f, bandCenter - 0.16f), Color = Color.FromArgb(0, 255, 255, 255) },
                new CanvasGradientStop { Position = bandCenter, Color = Color.FromArgb((byte)(90 * ctx.Alpha), 255, 255, 255) },
                new CanvasGradientStop { Position = Math.Min(1.0f, bandCenter + 0.16f), Color = Color.FromArgb(0, 255, 255, 255) },
                new CanvasGradientStop { Position = 1.0f, Color = Color.FromArgb(0, 255, 255, 255) },
            })
            {
                StartPoint = new Vector2(0, 0),
                EndPoint = new Vector2(w, h),
            })
            {
                ds.FillRectangle(new Rect(0, 0, w, h), sheen);
            }

            // Тонкий блик-полоска у верхнего края.
            using (var topGloss = new CanvasLinearGradientBrush(ds,
                Color.FromArgb((byte)(120 * ctx.Alpha), 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255))
            {
                StartPoint = new Vector2(0, 0),
                EndPoint = new Vector2(0, h * 0.06f),
            })
            {
                ds.FillRectangle(new Rect(0, 0, w, h * 0.06f), topGloss);
            }

            // Отражение внизу рамки.
            using (var reflection = new CanvasLinearGradientBrush(ds,
                Color.FromArgb((byte)(40 * ctx.Alpha), 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255))
            {
                StartPoint = new Vector2(0, h + bottom * 0.15f),
                EndPoint = new Vector2(0, h + bottom),
            })
            {
                ds.FillRectangle(new Rect(0, h + bottom * 0.15f, w, bottom * 0.85f), reflection);
            }

            // Тонкая обводка рамки.
            ds.DrawRoundedRectangle(frame, radius, radius,
                WithAlpha(Color.FromArgb(60, 0, 0, 0), ctx.Alpha), 1.5f);

            // Вспышка в момент появления.
            if (ctx.LocalSeconds < 0.14)
            {
                byte a = (byte)Math.Clamp(255.0 * (1.0 - ctx.LocalSeconds / 0.14) * ctx.Alpha, 0.0, 255.0);
                ds.FillRoundedRectangle(frame, radius, radius, Color.FromArgb(a, 255, 255, 255));
            }
        }

        // ---- 2. Старая киноплёнка 8mm ----

        private static void DrawVintage8mm(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            // Перфорация слева.
            float strip = w * 0.075f;
            var film = new Rect(-strip, 0, w + strip, h);

            DrawShadow(ds, ctx, film, 0f);

            ds.FillRectangle(film, WithAlpha(Color.FromArgb(255, 18, 16, 14), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Тёплый грейд.
            ds.FillRectangle(new Rect(0, 0, w, h), Color.FromArgb((byte)(46 * ctx.Alpha), 255, 150, 60));

            // Виньетка.
            DrawVignette(ds, ctx, new Rect(0, 0, w, h), 0.55f, 150);

            // Зерно.
            DrawGrain(ds, ctx, new Rect(0, 0, w, h), 220, 0.10f);

            // Дырочки перфорации.
            float holeW = strip * 0.55f;
            float holeH = h * 0.045f;
            float step = holeH * 2.1f;
            for (float y = h * 0.02f; y < h - holeH; y += step)
            {
                ds.FillRoundedRectangle(
                    new Rect(-strip + (strip - holeW) * 0.5f, y, holeW, holeH),
                    holeW * 0.25f,
                    holeW * 0.25f,
                    WithAlpha(Color.FromArgb(255, 235, 230, 220), ctx.Alpha));
            }

            // Царапины.
            var rnd = new Random(ctx.Slot * 7919 + 13);
            for (int i = 0; i < 3; i++)
            {
                float x = (float)rnd.NextDouble() * w;
                ds.DrawLine(x, 0, x + (float)(rnd.NextDouble() - 0.5) * 6f, h,
                    Color.FromArgb((byte)(40 * ctx.Alpha), 255, 255, 255), 1f);
            }
        }

        // ---- 3. Контактный лист ----

        private static void DrawContactSheet(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float pad = w * 0.05f;
            var strip = new Rect(-pad, -pad, w + pad * 2, h + pad * 2);

            DrawShadow(ds, ctx, strip, 0f);

            // Тёмная полоска негатива.
            ds.FillRectangle(strip, WithAlpha(Color.FromArgb(255, 22, 20, 18), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Оранжевая маркировка.
            ds.FillRectangle(new Rect(-pad, -pad, w + pad * 2, pad * 0.55f),
                WithAlpha(Color.FromArgb(255, 214, 122, 32), ctx.Alpha));
            ds.FillRectangle(new Rect(-pad, h + pad * 0.45f, w + pad * 2, pad * 0.55f),
                WithAlpha(Color.FromArgb(255, 214, 122, 32), ctx.Alpha));

            // Дырочки.
            float holeW = pad * 0.5f;
            float holeH = pad * 0.35f;
            for (float x = -pad + pad * 0.4f; x < w + pad - holeW; x += holeW * 2.2f)
            {
                ds.FillRoundedRectangle(new Rect(x, -pad + pad * 0.1f, holeW, holeH), 2f, 2f,
                    WithAlpha(Color.FromArgb(255, 12, 12, 12), ctx.Alpha));
                ds.FillRoundedRectangle(new Rect(x, h + pad * 0.55f, holeW, holeH), 2f, 2f,
                    WithAlpha(Color.FromArgb(255, 12, 12, 12), ctx.Alpha));
            }

            // Маркерная обводка.
            var marker = ctx.Slot % 2 == 0
                ? Color.FromArgb(255, 226, 54, 54)
                : Color.FromArgb(255, 245, 245, 245);

            ds.DrawRectangle(new Rect(-pad * 0.35f, -pad * 0.35f, w + pad * 0.7f, h + pad * 0.7f),
                WithAlpha(marker, ctx.Alpha), Math.Max(2f, w * 0.012f));
        }

        // ---- 4. VHS / камкордер ----

        private static void DrawVhs(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            DrawShadow(ds, ctx, new Rect(0, 0, w, h), 0f);

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Цветовые ореолы (сдвинутые полупрозрачные копии).
            ds.FillRectangle(new Rect(0, 0, w, h), Color.FromArgb((byte)(26 * ctx.Alpha), 255, 0, 60));
            ds.FillRectangle(new Rect(0, 0, w, h), Color.FromArgb((byte)(22 * ctx.Alpha), 0, 200, 255));

            // Горизонтальные помехи.
            var rnd = new Random(ctx.Slot * 104729 + (int)(ctx.LocalSeconds * 12));
            for (int i = 0; i < 4; i++)
            {
                float y = (float)rnd.NextDouble() * h;
                float hh = 2f + (float)rnd.NextDouble() * 6f;
                ds.FillRectangle(new Rect(0, y, w, hh),
                    Color.FromArgb((byte)(60 * ctx.Alpha), 255, 255, 255));
            }

            // Штамп даты и PLAY.
            using var format = new CanvasTextFormat
            {
                FontSize = Math.Max(12f, w * 0.055f),
                FontFamily = "Consolas",
                FontWeight = FontWeights.Bold,
            };

            var stampColor = WithAlpha(Color.FromArgb(255, 240, 240, 240), ctx.Alpha);
            ds.DrawText("PLAY ►", new Vector2(w * 0.05f, h * 0.05f), stampColor, format);
            ds.DrawText("SP  0:00:12", new Vector2(w * 0.05f, h * 0.90f), stampColor, format);
        }

        // ---- 5. Скрапбукинг ----

        private static void DrawScrapbook(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            // Бумажная подложка.
            var paper = new Rect(-w * 0.03f, -h * 0.03f, w * 1.06f, h * 1.06f);
            DrawShadow(ds, ctx, paper, 4f);
            ds.FillRectangle(paper, WithAlpha(Color.FromArgb(255, 244, 238, 224), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Полупрозрачный скотч по углам.
            var tape = Color.FromArgb((byte)(150 * ctx.Alpha), 250, 240, 190);
            float tw = w * 0.22f;
            float th = h * 0.055f;

            ds.FillRectangle(new Rect(-tw * 0.35f, -th * 0.5f, tw, th), tape);
            ds.FillRectangle(new Rect(w - tw * 0.65f, h - th * 0.5f, tw, th), tape);
        }

        // ---- 6. Видоискатель камеры ----

        private static void DrawViewfinder(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            DrawShadow(ds, ctx, new Rect(0, 0, w, h), 0f);

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            var line = Color.FromArgb((byte)(90 * ctx.Alpha), 255, 255, 255);
            float lw = Math.Max(1f, w * 0.004f);

            // Сетка третей.
            for (int i = 1; i <= 2; i++)
            {
                ds.DrawLine(w * i / 3f, 0, w * i / 3f, h, line, lw);
                ds.DrawLine(0, h * i / 3f, w, h * i / 3f, line, lw);
            }

            // Рамка автофокуса.
            float fw = w * 0.22f;
            float fh = h * 0.16f;
            var focus = new Rect(w * 0.5f - fw * 0.5f, h * 0.5f - fh * 0.5f, fw, fh);
            ds.DrawRectangle(focus, WithAlpha(Color.FromArgb(255, 90, 230, 120), ctx.Alpha), Math.Max(2f, w * 0.008f));

            // REC.
            bool blink = ((int)(ctx.LocalSeconds * 2.0) % 2) == 0;
            if (blink)
            {
                float r = Math.Max(4f, w * 0.022f);
                ds.FillCircle(w * 0.08f, h * 0.07f, r, WithAlpha(Color.FromArgb(255, 235, 60, 60), ctx.Alpha));
            }

            using var format = new CanvasTextFormat
            {
                FontSize = Math.Max(11f, w * 0.045f),
                FontFamily = "Consolas",
                FontWeight = FontWeights.Bold,
            };

            var text = WithAlpha(Color.FromArgb(255, 240, 240, 240), ctx.Alpha);
            ds.DrawText("REC", new Vector2(w * 0.12f, h * 0.045f), text, format);
            ds.DrawText("ISO 400  f/2.8  1/125", new Vector2(w * 0.05f, h * 0.92f), text, format);
        }

        // ---- 7. Фотобудка ----

        private static void DrawPhotoBooth(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            // Полоска из трёх кадров.
            float gap = w * 0.03f;
            float frameH = (h - gap * 2) / 3f;
            var strip = new Rect(-w * 0.04f, -h * 0.02f, w * 1.08f, h * 1.04f);

            DrawShadow(ds, ctx, strip, 4f);
            ds.FillRectangle(strip, WithAlpha(Color.FromArgb(255, 250, 250, 250), ctx.Alpha));

            var src = ctx.SourceRect;

            for (int i = 0; i < 3; i++)
            {
                var dest = new Rect(0, i * (frameH + gap), w, frameH);

                // Каждый кадр — своя часть исходника.
                float srcH = (float)src.Height / 3f;
                var part = new Rect(src.X, src.Y + srcH * i, src.Width, srcH);

                using var geometry = CanvasGeometry.CreateRectangle(ds, dest);
                using var layer = ds.CreateLayer(ctx.Alpha, geometry);
                ds.DrawImage(ctx.Image, dest, part);
            }

            // Вспышка.
            if (ctx.LocalSeconds < 0.12)
            {
                byte a = (byte)Math.Clamp(255.0 * (1.0 - ctx.LocalSeconds / 0.12) * ctx.Alpha, 0.0, 255.0);
                ds.FillRectangle(strip, Color.FromArgb(a, 255, 255, 255));
            }
        }

        // ---- 8. Слайд-проектор ----

        private static void DrawSlideProjector(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float pad = w * 0.06f;
            var frame = new Rect(-pad, -pad, w + pad * 2, h + pad * 2);

            DrawShadow(ds, ctx, frame, 3f);
            ds.FillRectangle(frame, WithAlpha(Color.FromArgb(255, 236, 232, 222), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Тёплое свечение лампы.
            DrawGlow(ds, ctx, new Rect(0, 0, w, h), Color.FromArgb(255, 255, 220, 150), 70);

            DrawVignette(ds, ctx, new Rect(0, 0, w, h), 0.5f, 120);
        }

        // ---- 9. Стол проявки ----

        private static void DrawLightTable(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float pad = w * 0.05f;
            var frame = new Rect(-pad, -pad, w + pad * 2, h + pad * 2);

            // Светящаяся подложка.
            ds.FillRectangle(frame, WithAlpha(Color.FromArgb(255, 246, 248, 250), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Тонкая рамка слайда.
            ds.DrawRectangle(new Rect(0, 0, w, h), WithAlpha(Color.FromArgb(255, 210, 214, 220), ctx.Alpha), Math.Max(1f, w * 0.006f));

            // Блик лупы.
            float lr = w * 0.16f;
            ds.DrawCircle(w * 0.78f, h * 0.22f, lr, WithAlpha(Color.FromArgb(120, 255, 255, 255), ctx.Alpha), Math.Max(2f, w * 0.01f));
        }

        // ---- 10. Зин / газетная вырезка ----

        private static void DrawZine(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            DrawShadow(ds, ctx, new Rect(0, 0, w, h), 0f);

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Растр (полутоновые точки).
            float step = Math.Max(6f, w * 0.022f);
            var dot = Color.FromArgb((byte)(70 * ctx.Alpha), 0, 0, 0);
            for (float y = step * 0.5f; y < h; y += step)
            {
                for (float x = step * 0.5f; x < w; x += step)
                {
                    ds.FillCircle(x, y, step * 0.18f, dot);
                }
            }

            // Жёлтая бумажная подложка-вырезка.
            ds.FillRectangle(new Rect(-w * 0.02f, -h * 0.02f, w * 1.04f, h * 0.06f),
                WithAlpha(Color.FromArgb(255, 240, 232, 200), ctx.Alpha));

            using var format = new CanvasTextFormat
            {
                FontSize = Math.Max(14f, w * 0.09f),
                FontFamily = "Impact",
                FontWeight = FontWeights.Bold,
            };

            ds.DrawText("CUT!", new Vector2(w * 0.04f, h * 0.90f),
                WithAlpha(Color.FromArgb(255, 20, 20, 20), ctx.Alpha), format);
        }

        // ---- 11. Ретро-компьютер ----

        private static void DrawRetroDesktop(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float titleH = h * 0.09f;
            var window = new Rect(-w * 0.02f, -titleH, w * 1.04f, h + titleH + h * 0.02f);

            DrawShadow(ds, ctx, window, 0f);

            // Серое окно.
            ds.FillRectangle(window, WithAlpha(Color.FromArgb(255, 192, 192, 192), ctx.Alpha));

            // Заголовок окна.
            ds.FillRectangle(new Rect(-w * 0.02f, -titleH, w * 1.04f, titleH),
                WithAlpha(Color.FromArgb(255, 0, 0, 128), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            using var format = new CanvasTextFormat
            {
                FontSize = Math.Max(11f, titleH * 0.55f),
                FontFamily = "Tahoma",
                FontWeight = FontWeights.Bold,
            };

            ds.DrawText("photo.jpg", new Vector2(w * 0.02f, -titleH * 0.85f),
                WithAlpha(Color.FromArgb(255, 255, 255, 255), ctx.Alpha), format);

            // Кнопка закрытия.
            float bs = titleH * 0.6f;
            ds.FillRectangle(new Rect(w * 0.96f, -titleH * 0.8f, bs, bs),
                WithAlpha(Color.FromArgb(255, 192, 192, 192), ctx.Alpha));
        }

        // ---- 12. Виниловая пластинка ----

        private static void DrawVinyl(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            // Конверт.
            DrawShadow(ds, ctx, new Rect(0, 0, w, h), 4f);

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Пластинка, выглядывающая справа.
            float r = h * 0.42f;
            var center = new Vector2(w + r * 0.35f, h * 0.5f);

            ds.FillCircle(center, r, WithAlpha(Color.FromArgb(255, 18, 18, 18), ctx.Alpha));
            ds.DrawCircle(center, r * 0.72f, WithAlpha(Color.FromArgb(60, 255, 255, 255), ctx.Alpha), 1.5f);
            ds.DrawCircle(center, r * 0.5f, WithAlpha(Color.FromArgb(60, 255, 255, 255), ctx.Alpha), 1.5f);

            // «Яблоко» пластинки, вращается в такт музыке.
            float spin = (float)(ctx.LocalSeconds * 2.0 + ctx.Energy * 3.0);
            var label = Color.FromArgb(255, 220, 60, 60);
            ds.FillCircle(center, r * 0.3f, WithAlpha(label, ctx.Alpha));

            var mark = new Vector2(center.X + (float)Math.Cos(spin) * r * 0.22f,
                                   center.Y + (float)Math.Sin(spin) * r * 0.22f);
            ds.FillCircle(mark, r * 0.05f, WithAlpha(Color.FromArgb(255, 250, 250, 250), ctx.Alpha));
        }

        // ---- 13. Почтовая открытка ----

        private static void DrawPostcard(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float pad = w * 0.05f;
            var card = new Rect(-pad, -pad, w + pad * 2, h + pad * 2);

            DrawShadow(ds, ctx, card, 3f);
            ds.FillRectangle(card, WithAlpha(Color.FromArgb(255, 250, 246, 236), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Марка.
            float sw = w * 0.16f;
            float sh = h * 0.12f;
            var stamp = new Rect(w - sw - pad * 0.4f, -pad * 0.4f, sw, sh);
            ds.FillRectangle(stamp, WithAlpha(Color.FromArgb(255, 214, 92, 92), ctx.Alpha));
            ds.DrawRectangle(stamp, WithAlpha(Color.FromArgb(255, 250, 250, 250), ctx.Alpha), 2f);

            // Штемпель.
            ds.DrawCircle(w - sw * 0.5f - pad * 0.4f, sh * 0.5f, sw * 0.42f,
                WithAlpha(Color.FromArgb(120, 40, 40, 40), ctx.Alpha), 2f);

            // Рукописная пометка.
            using var format = new CanvasTextFormat
            {
                FontSize = Math.Max(12f, w * 0.05f),
                FontFamily = "Segoe Script",
            };

            ds.DrawText("with love...", new Vector2(w * 0.05f, h + pad * 0.15f),
                WithAlpha(Color.FromArgb(200, 60, 60, 60), ctx.Alpha), format);
        }

        // ---- 15. Доска расследования: пробка, гвозди, красные нити ----

        private static void DrawInvestigationBoard(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float pad = w * 0.07f;
            var board = new Rect(-pad, -pad, w + pad * 2, h + pad * 2);

            DrawShadow(ds, ctx, board, 2f);

            // Пробковая подложка.
            ds.FillRectangle(board, WithAlpha(Color.FromArgb(255, 122, 88, 54), ctx.Alpha));

            // Фактура пробки: мелкие крапинки (детерминированно от слота).
            var rnd = new Random(1337 + ctx.Slot * 31);
            int specks = 90;
            for (int i = 0; i < specks; i++)
            {
                float sx = (float)(board.X + rnd.NextDouble() * board.Width);
                float sy = (float)(board.Y + rnd.NextDouble() * board.Height);
                float sr = (float)(1.0 + rnd.NextDouble() * 2.2);
                byte a = (byte)(28 + rnd.Next(0, 40));
                ds.FillCircle(sx, sy, sr, WithAlpha(Color.FromArgb(a, 60, 40, 22), ctx.Alpha));
            }

            // Белая рамка снимка.
            float border = Math.Max(4f, w * 0.035f);
            var frame = new Rect(-border, -border, w + border * 2, h + border * 2);
            ds.FillRectangle(frame, WithAlpha(Color.FromArgb(255, 248, 246, 240), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Лёгкая тень под снимком.
            ds.DrawRectangle(frame, WithAlpha(Color.FromArgb(60, 0, 0, 0), ctx.Alpha), 1.5f);

            // Один гвоздь в случайном месте снимка (детерминированно от слота).
            var nailRnd = new Random(9001 + ctx.Slot * 7919);
            float nx = (float)(0.15 + nailRnd.NextDouble() * 0.7) * w;
            float ny = (float)(0.12 + nailRnd.NextDouble() * 0.35) * h;

            DrawNail(ds, nx, ny, Math.Max(4f, w * 0.024f), ctx.Alpha);
        }

        /// <summary>
        /// Гвоздь с объёмом: тень на стене, шляпка с градиентом, ободок и блик.
        /// </summary>
        private static void DrawNail(CanvasDrawingSession ds, float x, float y, float radius, float alpha)
        {
            // Тень на стене (смещена вниз-вправо, как от верхнего света).
            ds.FillCircle(x + radius * 0.45f, y + radius * 0.55f, radius * 1.05f,
                WithAlpha(Color.FromArgb(90, 0, 0, 0), alpha));

            // Шляпка: тёмный металл с градиентом.
            using (var brush = new CanvasRadialGradientBrush(ds,
                WithAlpha(Color.FromArgb(255, 120, 124, 132), alpha),
                WithAlpha(Color.FromArgb(255, 28, 30, 36), alpha))
            {
                Center = new Vector2(x - radius * 0.35f, y - radius * 0.35f),
                RadiusX = radius * 1.6f,
                RadiusY = radius * 1.6f,
            })
            {
                ds.FillCircle(x, y, radius, brush);
            }

            // Ободок.
            ds.DrawCircle(x, y, radius, WithAlpha(Color.FromArgb(200, 12, 12, 16), alpha), Math.Max(1f, radius * 0.18f));

            // Блик.
            ds.FillCircle(x - radius * 0.32f, y - radius * 0.32f, radius * 0.3f,
                WithAlpha(Color.FromArgb(210, 235, 240, 250), alpha));
        }

        // ---- 16. Неоновая вывеска ----

        private static void DrawNeonSign(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float pad = w * 0.06f;
            var frame = new Rect(-pad, -pad, w + pad * 2, h + pad * 2);
            float radius = Math.Min(w, h) * 0.08f;

            // Тёмная подложка.
            ds.FillRoundedRectangle(frame, radius, radius, WithAlpha(Color.FromArgb(255, 12, 10, 22), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Пульсация неона от энергии трека.
            float pulse = 0.75f + 0.25f * (float)Math.Clamp(ctx.Energy, 0.0, 1.0);

            var neon = Color.FromArgb(255, 255, 60, 190);
            var neon2 = Color.FromArgb(255, 60, 220, 255);

            // Свечение: несколько обводок с нарастающей прозрачностью.
            for (int i = 4; i >= 1; i--)
            {
                float spread = i * Math.Max(2f, w * 0.012f);
                byte a = (byte)Math.Clamp(26 * pulse * (5 - i), 0, 255);
                var glowRect = new Rect(frame.X - spread, frame.Y - spread,
                    frame.Width + spread * 2, frame.Height + spread * 2);

                ds.DrawRoundedRectangle(glowRect, radius + spread, radius + spread,
                    WithAlpha(Color.FromArgb(a, neon.R, neon.G, neon.B), ctx.Alpha), spread * 1.4f);
            }

            // Сама трубка.
            ds.DrawRoundedRectangle(frame, radius, radius, WithAlpha(neon, ctx.Alpha), Math.Max(2f, w * 0.012f));

            // Вторая трубка — холодный акцент в углу.
            float corner = Math.Min(w, h) * 0.22f;
            float fx = (float)frame.X;
            float fy = (float)frame.Y;
            float fw = (float)frame.Width;
            float fh = (float)frame.Height;

            ds.DrawLine(new Vector2(fx + corner * 0.2f, fy + fh - corner * 0.2f),
                new Vector2(fx + corner, fy + fh - corner * 0.2f),
                WithAlpha(neon2, ctx.Alpha), Math.Max(2f, w * 0.01f));

            // Блик на стекле.
            using var brush = new CanvasLinearGradientBrush(ds,
                WithAlpha(Color.FromArgb(60, 255, 255, 255), ctx.Alpha),
                WithAlpha(Color.FromArgb(0, 255, 255, 255), ctx.Alpha))
            {
                StartPoint = new Vector2(0, 0),
                EndPoint = new Vector2(w * 0.6f, h * 0.6f),
            };

            ds.FillRectangle(new Rect(0, 0, w, h * 0.35f), brush);
        }

        // ---- 17. Голограмма ----

        private static void DrawHologram(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float pad = w * 0.04f;
            var frame = new Rect(-pad, -pad, w + pad * 2, h + pad * 2);

            ds.FillRectangle(frame, WithAlpha(Color.FromArgb(255, 6, 20, 34), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Голубой оттенок.
            ds.FillRectangle(new Rect(0, 0, w, h), WithAlpha(Color.FromArgb(70, 40, 190, 255), ctx.Alpha));

            // Скан-линии.
            float step = Math.Max(3f, h * 0.018f);
            var scan = WithAlpha(Color.FromArgb(46, 120, 240, 255), ctx.Alpha);
            for (float y = 0; y < h; y += step)
                ds.DrawLine(new Vector2(0, y), new Vector2(w, y), scan, 1f);

            // Бегущая полоса развёртки.
            float sweep = (float)((ctx.LocalSeconds * 0.55) % 1.0);
            float sweepY = sweep * h;
            using (var brush = new CanvasLinearGradientBrush(ds,
                WithAlpha(Color.FromArgb(0, 150, 255, 255), ctx.Alpha),
                WithAlpha(Color.FromArgb(120, 150, 255, 255), ctx.Alpha))
            {
                StartPoint = new Vector2(0, sweepY - h * 0.08f),
                EndPoint = new Vector2(0, sweepY),
            })
            {
                ds.FillRectangle(new Rect(0, sweepY - h * 0.08f, w, h * 0.08f), brush);
            }

            // Уголки-скобки.
            float len = Math.Min(w, h) * 0.14f;
            var bracket = WithAlpha(Color.FromArgb(220, 120, 240, 255), ctx.Alpha);
            float bw = Math.Max(1.5f, w * 0.008f);

            ds.DrawLine(new Vector2(0, 0), new Vector2(len, 0), bracket, bw);
            ds.DrawLine(new Vector2(0, 0), new Vector2(0, len), bracket, bw);
            ds.DrawLine(new Vector2(w, 0), new Vector2(w - len, 0), bracket, bw);
            ds.DrawLine(new Vector2(w, 0), new Vector2(w, len), bracket, bw);
            ds.DrawLine(new Vector2(0, h), new Vector2(len, h), bracket, bw);
            ds.DrawLine(new Vector2(0, h), new Vector2(0, h - len), bracket, bw);
            ds.DrawLine(new Vector2(w, h), new Vector2(w - len, h), bracket, bw);
            ds.DrawLine(new Vector2(w, h), new Vector2(w, h - len), bracket, bw);

            // Подпись «REC».
            using var format = new CanvasTextFormat
            {
                FontSize = Math.Max(10f, w * 0.05f),
                FontFamily = "Consolas",
            };

            ds.DrawText("◉ REC", new Vector2(pad * 0.6f, h - pad * 0.6f - w * 0.05f),
                WithAlpha(Color.FromArgb(220, 255, 90, 90), ctx.Alpha), format);
        }

        // ---- 18. Комикс-панель ----

        private static void DrawComicPanel(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float pad = w * 0.05f;
            var frame = new Rect(-pad, -pad, w + pad * 2, h + pad * 2);

            // Жёлтая подложка.
            ds.FillRectangle(frame, WithAlpha(Color.FromArgb(255, 255, 214, 64), ctx.Alpha));

            // Лучи-«бах» из центра.
            var center = new Vector2(w * 0.5f, h * 0.5f);
            float maxR = (float)Math.Sqrt(w * w + h * h) * 0.6f;
            var ray = WithAlpha(Color.FromArgb(70, 255, 120, 40), ctx.Alpha);

            for (int i = 0; i < 16; i++)
            {
                double ang = i * Math.PI * 2 / 16 + ctx.Slot * 0.3;
                var p = new Vector2(
                    center.X + (float)Math.Cos(ang) * maxR,
                    center.Y + (float)Math.Sin(ang) * maxR);

                ds.DrawLine(center, p, ray, Math.Max(2f, w * 0.012f));
            }

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Жирная чёрная обводка.
            float stroke = Math.Max(4f, w * 0.022f);
            ds.DrawRectangle(frame, WithAlpha(Color.FromArgb(255, 16, 16, 16), ctx.Alpha), stroke);

            // Внутренняя тонкая рамка.
            ds.DrawRectangle(new Rect(0, 0, w, h), WithAlpha(Color.FromArgb(120, 16, 16, 16), ctx.Alpha), 1.5f);

            // Звуковой «бах» в углу.
            using var format = new CanvasTextFormat
            {
                FontSize = Math.Max(14f, w * 0.11f),
                FontFamily = "Impact",
                FontStyle = Windows.UI.Text.FontStyle.Italic,
            };

            ds.DrawText("BAM!", new Vector2(w * 0.06f, h * 0.06f),
                WithAlpha(Color.FromArgb(255, 255, 60, 40), ctx.Alpha), format);
        }

        // ---- 19. Чертёж ----

        private static void DrawBlueprint(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float pad = w * 0.06f;
            var frame = new Rect(-pad, -pad, w + pad * 2, h + pad * 2);

            // Синяя калька.
            ds.FillRectangle(frame, WithAlpha(Color.FromArgb(255, 18, 62, 128), ctx.Alpha));

            // Сетка.
            float grid = Math.Max(12f, w * 0.06f);
            var gridColor = WithAlpha(Color.FromArgb(46, 190, 220, 255), ctx.Alpha);

            float gx0 = (float)frame.X;
            float gy0 = (float)frame.Y;
            float gx1 = gx0 + (float)frame.Width;
            float gy1 = gy0 + (float)frame.Height;

            for (float x = gx0; x <= gx1; x += grid)
                ds.DrawLine(new Vector2(x, gy0), new Vector2(x, gy1), gridColor, 1f);

            for (float y = gy0; y <= gy1; y += grid)
                ds.DrawLine(new Vector2(gx0, y), new Vector2(gx1, y), gridColor, 1f);

            using (var geometry = CanvasGeometry.CreateRectangle(ds, new Rect(0, 0, w, h)))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Белая рамка чертежа.
            var ink = WithAlpha(Color.FromArgb(230, 235, 245, 255), ctx.Alpha);
            float stroke = Math.Max(1.5f, w * 0.006f);

            ds.DrawRectangle(frame, ink, stroke);
            ds.DrawRectangle(new Rect(0, 0, w, h), WithAlpha(Color.FromArgb(120, 235, 245, 255), ctx.Alpha), 1f);

            // Размерные линии.
            float dim = Math.Max(8f, w * 0.05f);
            ds.DrawLine(new Vector2(0, h + dim), new Vector2(w, h + dim), ink, stroke);
            ds.DrawLine(new Vector2(0, h + dim * 0.5f), new Vector2(0, h + dim * 1.5f), ink, stroke);
            ds.DrawLine(new Vector2(w, h + dim * 0.5f), new Vector2(w, h + dim * 1.5f), ink, stroke);

            ds.DrawLine(new Vector2(w + dim, 0), new Vector2(w + dim, h), ink, stroke);
            ds.DrawLine(new Vector2(w + dim * 0.5f, 0), new Vector2(w + dim * 1.5f, 0), ink, stroke);
            ds.DrawLine(new Vector2(w + dim * 0.5f, h), new Vector2(w + dim * 1.5f, h), ink, stroke);

            // Подпись размера.
            using var format = new CanvasTextFormat
            {
                FontSize = Math.Max(9f, w * 0.045f),
                FontFamily = "Consolas",
            };

            ds.DrawText($"{w:0}×{h:0}", new Vector2(w * 0.32f, h + dim * 0.15f), ink, format);
        }

        // ---- 20. Стикер ----

        private static void DrawSticker(CanvasDrawingSession ds, CollageCardContext ctx)
        {
            float w = ctx.Width;
            float h = ctx.Height;

            float pad = w * 0.045f;
            var frame = new Rect(-pad, -pad, w + pad * 2, h + pad * 2);
            float radius = Math.Min(w, h) * 0.12f;

            DrawShadow(ds, ctx, frame, radius);

            // Белая обводка-«вырубка».
            ds.FillRoundedRectangle(frame, radius, radius, WithAlpha(Color.FromArgb(255, 252, 252, 252), ctx.Alpha));

            using (var geometry = CanvasGeometry.CreateRoundedRectangle(ds, new Rect(0, 0, w, h), radius * 0.6f, radius * 0.6f))
            using (var layer = ds.CreateLayer(ctx.Alpha, geometry))
            {
                ds.DrawImage(ctx.Image, new Rect(0, 0, w, h), ctx.SourceRect);
            }

            // Тонкий контур по краю картинки.
            ds.DrawRoundedRectangle(new Rect(0, 0, w, h), radius * 0.6f, radius * 0.6f,
                WithAlpha(Color.FromArgb(60, 0, 0, 0), ctx.Alpha), 1.5f);

            // Отклеившийся уголок.
            float peel = Math.Min(w, h) * 0.22f;
            var corner = new Vector2(w + pad, -pad);

            using (var peelGeo = CanvasGeometry.CreatePolygon(ds,
                new[]
                {
                    corner,
                    new Vector2(corner.X - peel, corner.Y),
                    new Vector2(corner.X, corner.Y + peel),
                }))
            {
                ds.FillGeometry(peelGeo, WithAlpha(Color.FromArgb(255, 226, 226, 230), ctx.Alpha));
                ds.DrawGeometry(peelGeo, WithAlpha(Color.FromArgb(90, 0, 0, 0), ctx.Alpha), 1.2f);
            }

            // Блик по верхнему краю.
            using var brush = new CanvasLinearGradientBrush(ds,
                WithAlpha(Color.FromArgb(70, 255, 255, 255), ctx.Alpha),
                WithAlpha(Color.FromArgb(0, 255, 255, 255), ctx.Alpha))
            {
                StartPoint = new Vector2(0, 0),
                EndPoint = new Vector2(0, h * 0.4f),
            };

            ds.FillRoundedRectangle(new Rect(0, 0, w, h * 0.4f), radius * 0.6f, radius * 0.6f, brush);
        }

        // ---- Общие помощники ----

        private static Color WithAlpha(Color color, float alpha)
        {
            byte a = (byte)Math.Clamp(color.A * Math.Clamp(alpha, 0f, 1f), 0.0, 255.0);
            return Color.FromArgb(a, color.R, color.G, color.B);
        }

        private static void DrawShadow(CanvasDrawingSession ds, CollageCardContext ctx, Rect rect, float radius)
        {
            if (ctx.Settings.ShadowBlur <= 0.5)
                return;

            byte a = (byte)Math.Clamp(70.0 * ctx.Alpha, 0.0, 255.0);
            var color = Color.FromArgb(a, 0, 0, 0);

            ds.FillRoundedRectangle(new Rect(rect.X + 8, rect.Y + 14, rect.Width, rect.Height), radius, radius, color);
            ds.FillRoundedRectangle(new Rect(rect.X + 4, rect.Y + 8, rect.Width, rect.Height), radius, radius, color);
        }

        /// <summary>Виньетка: затемнение по краям через четыре линейных градиента.</summary>
        private static void DrawVignette(CanvasDrawingSession ds, CollageCardContext ctx, Rect rect, float start, byte maxAlpha)
        {
            byte a = (byte)Math.Clamp(maxAlpha * ctx.Alpha, 0.0, 255.0);
            var edge = Color.FromArgb(a, 0, 0, 0);
            var clear = Color.FromArgb(0, 0, 0, 0);

            float x = (float)rect.X;
            float y = (float)rect.Y;
            float w = (float)rect.Width;
            float h = (float)rect.Height;

            float band = Math.Max(0.05f, 1f - start) * 0.5f;

            using (var b = new CanvasLinearGradientBrush(ds, clear, edge)
            {
                StartPoint = new Vector2(x, y),
                EndPoint = new Vector2(x, y + h * band),
            })
            {
                ds.FillRectangle(new Rect(x, y, w, h * band), b);
            }

            using (var b = new CanvasLinearGradientBrush(ds, edge, clear)
            {
                StartPoint = new Vector2(x, y + h * (1f - band)),
                EndPoint = new Vector2(x, y + h),
            })
            {
                ds.FillRectangle(new Rect(x, y + h * (1f - band), w, h * band), b);
            }

            using (var b = new CanvasLinearGradientBrush(ds, clear, edge)
            {
                StartPoint = new Vector2(x, y),
                EndPoint = new Vector2(x + w * band, y),
            })
            {
                ds.FillRectangle(new Rect(x, y, w * band, h), b);
            }

            using (var b = new CanvasLinearGradientBrush(ds, edge, clear)
            {
                StartPoint = new Vector2(x + w * (1f - band), y),
                EndPoint = new Vector2(x + w, y),
            })
            {
                ds.FillRectangle(new Rect(x + w * (1f - band), y, w * band, h), b);
            }
        }

        /// <summary>Мягкое свечение в центре карточки.</summary>
        private static void DrawGlow(CanvasDrawingSession ds, CollageCardContext ctx, Rect rect, Color color, byte maxAlpha)
        {
            byte a = (byte)Math.Clamp(maxAlpha * ctx.Alpha, 0.0, 255.0);
            var center = Color.FromArgb(a, color.R, color.G, color.B);
            var clear = Color.FromArgb(0, color.R, color.G, color.B);

            float x = (float)rect.X;
            float y = (float)rect.Y;
            float w = (float)rect.Width;
            float h = (float)rect.Height;

            using (var b = new CanvasLinearGradientBrush(ds, clear, center)
            {
                StartPoint = new Vector2(x, y),
                EndPoint = new Vector2(x + w * 0.5f, y + h * 0.5f),
            })
            {
                ds.FillRectangle(new Rect(x, y, w * 0.5f, h * 0.5f), b);
            }

            using (var b = new CanvasLinearGradientBrush(ds, center, clear)
            {
                StartPoint = new Vector2(x + w * 0.5f, y + h * 0.5f),
                EndPoint = new Vector2(x + w, y + h),
            })
            {
                ds.FillRectangle(new Rect(x + w * 0.5f, y + h * 0.5f, w * 0.5f, h * 0.5f), b);
            }
        }

        private static void DrawGrain(CanvasDrawingSession ds, CollageCardContext ctx, Rect rect, int count, float strength)
        {
            var rnd = new Random(ctx.Slot * 7919 + (int)(ctx.LocalSeconds * 24));
            byte a = (byte)Math.Clamp(255.0 * strength * ctx.Alpha, 0.0, 255.0);

            for (int i = 0; i < count; i++)
            {
                float x = (float)rect.X + (float)rnd.NextDouble() * (float)rect.Width;
                float y = (float)rect.Y + (float)rnd.NextDouble() * (float)rect.Height;
                byte v = (byte)(rnd.NextDouble() > 0.5 ? 255 : 0);
                ds.FillRectangle(new Rect(x, y, 1.5f, 1.5f), Color.FromArgb(a, v, v, v));
            }
        }
    }
}

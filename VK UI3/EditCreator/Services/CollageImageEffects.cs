using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using VK_UI3.EditCreator.Models;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Строит цепочку Win2D-эффектов, которая искажает саму фотографию под
    /// выбранный визуальный стиль: цветокоррекция, зерно, постеризация,
    /// размытие, сепия и т.п.
    /// </summary>
    internal static class CollageImageEffects
    {
        /// <summary>
        /// Возвращает изображение с применёнными эффектами.
        /// Для базового стиля возвращает исходный битмап без изменений.
        /// </summary>
        public static ICanvasImage Build(CanvasBitmap bitmap, CollageStyle style)
        {
            if (bitmap == null)
                return null;

            switch (style)
            {
                case CollageStyle.Polaroid:
                    return BuildPolaroid(bitmap);

                case CollageStyle.GlossyPolaroid:
                    return BuildGlossyPolaroid(bitmap);

                case CollageStyle.Vintage8mm:
                    return BuildVintage8mm(bitmap);

                case CollageStyle.ContactSheet:
                    return BuildContactSheet(bitmap);

                case CollageStyle.Vhs:
                    return BuildVhs(bitmap);

                case CollageStyle.Scrapbook:
                    return BuildScrapbook(bitmap);

                case CollageStyle.Viewfinder:
                    return BuildViewfinder(bitmap);

                case CollageStyle.PhotoBooth:
                    return BuildPhotoBooth(bitmap);

                case CollageStyle.SlideProjector:
                    return BuildSlideProjector(bitmap);

                case CollageStyle.LightTable:
                    return BuildLightTable(bitmap);

                case CollageStyle.Zine:
                    return BuildZine(bitmap);

                case CollageStyle.RetroDesktop:
                    return BuildRetroDesktop(bitmap);

                case CollageStyle.Vinyl:
                    return BuildVinyl(bitmap);

                case CollageStyle.Postcard:
                    return BuildPostcard(bitmap);

                case CollageStyle.InvestigationBoard:
                    return BuildInvestigationBoard(bitmap);

                case CollageStyle.NeonSign:
                    return BuildNeonSign(bitmap);

                case CollageStyle.Hologram:
                    return BuildHologram(bitmap);

                case CollageStyle.ComicPanel:
                    return BuildComicPanel(bitmap);

                case CollageStyle.Blueprint:
                    return BuildBlueprint(bitmap);

                case CollageStyle.Sticker:
                    return BuildSticker(bitmap);

                default:
                    return bitmap;
            }
        }

        // ---- 1. Polaroid: тёплый, чуть выцветший снимок ----

        private static ICanvasImage BuildPolaroid(CanvasBitmap bitmap)
        {
            var sepia = new SepiaEffect { Source = bitmap, Intensity = 0.22f };
            var contrast = new ContrastEffect { Source = sepia, Contrast = -0.08f };
            var temp = new TemperatureAndTintEffect { Source = contrast, Temperature = 0.18f, Tint = 0.02f };
            return temp;
        }

        // ---- 1b. Глянцевый Polaroid: сочный, контрастный, «журнальный» ----

        private static ICanvasImage BuildGlossyPolaroid(CanvasBitmap bitmap)
        {
            var sat = new SaturationEffect { Source = bitmap, Saturation = 1.18f };
            var contrast = new ContrastEffect { Source = sat, Contrast = 0.14f };
            var exposure = new ExposureEffect { Source = contrast, Exposure = 0.08f };
            var temp = new TemperatureAndTintEffect { Source = exposure, Temperature = 0.06f, Tint = 0.0f };
            return temp;
        }

        // ---- 2. Киноплёнка 8mm: сепия, тепло, мягкий фокус ----

        private static ICanvasImage BuildVintage8mm(CanvasBitmap bitmap)
        {
            var sepia = new SepiaEffect { Source = bitmap, Intensity = 0.55f };
            var sat = new SaturationEffect { Source = sepia, Saturation = 0.72f };
            var temp = new TemperatureAndTintEffect { Source = sat, Temperature = 0.38f, Tint = 0.06f };
            var blur = new GaussianBlurEffect
            {
                Source = temp,
                BlurAmount = 1.4f,
                BorderMode = EffectBorderMode.Hard
            };
            return blur;
        }

        // ---- 3. Контактный лист: высокий контраст, чуть обесцвечено ----

        private static ICanvasImage BuildContactSheet(CanvasBitmap bitmap)
        {
            var contrast = new ContrastEffect { Source = bitmap, Contrast = 0.35f };
            var sat = new SaturationEffect { Source = contrast, Saturation = 0.82f };
            var temp = new TemperatureAndTintEffect { Source = sat, Temperature = -0.08f, Tint = 0.04f };
            return temp;
        }

        // ---- 4. VHS: размытие, пересыщенность, холодный оттенок ----

        private static ICanvasImage BuildVhs(CanvasBitmap bitmap)
        {
            var blur = new GaussianBlurEffect
            {
                Source = bitmap,
                BlurAmount = 1.8f,
                BorderMode = EffectBorderMode.Hard
            };
            var sat = new SaturationEffect { Source = blur, Saturation = 1.35f };
            var contrast = new ContrastEffect { Source = sat, Contrast = 0.12f };
            var temp = new TemperatureAndTintEffect { Source = contrast, Temperature = -0.12f, Tint = 0.08f };
            return temp;
        }

        // ---- 5. Скрапбукинг: тёплая бумага, лёгкая приглушённость ----

        private static ICanvasImage BuildScrapbook(CanvasBitmap bitmap)
        {
            var temp = new TemperatureAndTintEffect { Source = bitmap, Temperature = 0.22f, Tint = 0.03f };
            var sat = new SaturationEffect { Source = temp, Saturation = 0.88f };
            var contrast = new ContrastEffect { Source = sat, Contrast = -0.05f };
            return contrast;
        }

        // ---- 6. Видоискатель: чуть контрастнее и насыщеннее ----

        private static ICanvasImage BuildViewfinder(CanvasBitmap bitmap)
        {
            var contrast = new ContrastEffect { Source = bitmap, Contrast = 0.16f };
            var sat = new SaturationEffect { Source = contrast, Saturation = 1.12f };
            return sat;
        }

        // ---- 7. Фотобудка: жёсткий контраст, приглушённый цвет ----

        private static ICanvasImage BuildPhotoBooth(CanvasBitmap bitmap)
        {
            var contrast = new ContrastEffect { Source = bitmap, Contrast = 0.32f };
            var sat = new SaturationEffect { Source = contrast, Saturation = 0.78f };
            return sat;
        }

        // ---- 8. Слайд-проектор: тёплый, мягкий, с лёгким размытием ----

        private static ICanvasImage BuildSlideProjector(CanvasBitmap bitmap)
        {
            var temp = new TemperatureAndTintEffect { Source = bitmap, Temperature = 0.32f, Tint = 0.05f };
            var blur = new GaussianBlurEffect
            {
                Source = temp,
                BlurAmount = 0.9f,
                BorderMode = EffectBorderMode.Hard
            };
            var contrast = new ContrastEffect { Source = blur, Contrast = 0.08f };
            return contrast;
        }

        // ---- 9. Стол проявки: ярче, «просвеченная» картинка ----

        private static ICanvasImage BuildLightTable(CanvasBitmap bitmap)
        {
            var exposure = new ExposureEffect { Source = bitmap, Exposure = 0.35f };
            var contrast = new ContrastEffect { Source = exposure, Contrast = 0.1f };
            var sat = new SaturationEffect { Source = contrast, Saturation = 1.05f };
            return sat;
        }

        // ---- 10. Зин: ч/б, жёсткий контраст, постеризация ----

        private static ICanvasImage BuildZine(CanvasBitmap bitmap)
        {
            var sat = new SaturationEffect { Source = bitmap, Saturation = 0.0f };
            var contrast = new ContrastEffect { Source = sat, Contrast = 0.55f };
            var posterize = new PosterizeEffect
            {
                Source = contrast,
                RedValueCount = 4,
                GreenValueCount = 4,
                BlueValueCount = 4
            };
            return posterize;
        }

        // ---- 11. Ретро-компьютер: ограниченная палитра, насыщенность ----

        private static ICanvasImage BuildRetroDesktop(CanvasBitmap bitmap)
        {
            var posterize = new PosterizeEffect
            {
                Source = bitmap,
                RedValueCount = 6,
                GreenValueCount = 6,
                BlueValueCount = 6
            };
            var sat = new SaturationEffect { Source = posterize, Saturation = 1.25f };
            var contrast = new ContrastEffect { Source = sat, Contrast = 0.1f };
            return contrast;
        }

        // ---- 12. Винил: тёплый, контрастный ----

        private static ICanvasImage BuildVinyl(CanvasBitmap bitmap)
        {
            var temp = new TemperatureAndTintEffect { Source = bitmap, Temperature = 0.16f, Tint = 0.02f };
            var contrast = new ContrastEffect { Source = temp, Contrast = 0.18f };
            var sat = new SaturationEffect { Source = contrast, Saturation = 1.08f };
            return sat;
        }

        // ---- 13. Открытка: тёплая, слегка выцветшая ----

        private static ICanvasImage BuildPostcard(CanvasBitmap bitmap)
        {
            var sepia = new SepiaEffect { Source = bitmap, Intensity = 0.2f };
            var temp = new TemperatureAndTintEffect { Source = sepia, Temperature = 0.26f, Tint = 0.04f };
            var contrast = new ContrastEffect { Source = temp, Contrast = -0.06f };
            return contrast;
        }

        // ---- 14. Доска расследования: приглушённый «архивный» снимок ----

        private static ICanvasImage BuildInvestigationBoard(CanvasBitmap bitmap)
        {
            var sepia = new SepiaEffect { Source = bitmap, Intensity = 0.35f };
            var sat = new SaturationEffect { Source = sepia, Saturation = 0.78f };
            var contrast = new ContrastEffect { Source = sat, Contrast = 0.12f };
            var temp = new TemperatureAndTintEffect { Source = contrast, Temperature = 0.12f, Tint = 0.02f };
            return temp;
        }

        // ---- 15. Неоновая вывеска: контраст и холодный сдвиг ----

        private static ICanvasImage BuildNeonSign(CanvasBitmap bitmap)
        {
            var sat = new SaturationEffect { Source = bitmap, Saturation = 1.35f };
            var contrast = new ContrastEffect { Source = sat, Contrast = 0.22f };
            var temp = new TemperatureAndTintEffect { Source = contrast, Temperature = -0.18f, Tint = 0.12f };
            return temp;
        }

        // ---- 16. Голограмма: холодный монохром и свечение ----

        private static ICanvasImage BuildHologram(CanvasBitmap bitmap)
        {
            var sat = new SaturationEffect { Source = bitmap, Saturation = 0.35f };
            var contrast = new ContrastEffect { Source = sat, Contrast = 0.18f };
            var temp = new TemperatureAndTintEffect { Source = contrast, Temperature = -0.35f, Tint = 0.25f };
            var glow = new GaussianBlurEffect
            {
                Source = temp,
                BlurAmount = 0.8f,
                BorderMode = EffectBorderMode.Hard
            };
            return glow;
        }

        // ---- 17. Комикс-панель: постеризация и высокая насыщенность ----

        private static ICanvasImage BuildComicPanel(CanvasBitmap bitmap)
        {
            var posterize = new PosterizeEffect
            {
                Source = bitmap,
                RedValueCount = 5,
                GreenValueCount = 5,
                BlueValueCount = 5
            };
            var sat = new SaturationEffect { Source = posterize, Saturation = 1.45f };
            var contrast = new ContrastEffect { Source = sat, Contrast = 0.28f };
            return contrast;
        }

        // ---- 18. Чертёж: синий монохром ----

        private static ICanvasImage BuildBlueprint(CanvasBitmap bitmap)
        {
            var sat = new SaturationEffect { Source = bitmap, Saturation = 0.15f };
            var contrast = new ContrastEffect { Source = sat, Contrast = 0.3f };
            var temp = new TemperatureAndTintEffect { Source = contrast, Temperature = -0.45f, Tint = 0.3f };
            return temp;
        }

        // ---- 19. Стикер: сочный, чистый, чуть контрастнее ----

        private static ICanvasImage BuildSticker(CanvasBitmap bitmap)
        {
            var sat = new SaturationEffect { Source = bitmap, Saturation = 1.2f };
            var contrast = new ContrastEffect { Source = sat, Contrast = 0.1f };
            var exposure = new ExposureEffect { Source = contrast, Exposure = 0.05f };
            return exposure;
        }
    }
}

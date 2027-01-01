using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using FFMediaToolkit.Decoding;
using FFMediaToolkit.Graphics;
using Microsoft.Graphics.Canvas;
using VK_UI3.EditCreator.Models;
using Windows.Foundation;
using Windows.UI;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Рисует анимированный коллаж в кадре эдита: карточки с фото/видео
    /// вылетают на экран по таймингам музыки и ведут себя «физически» —
    /// падают под гравитацией, отскакивают, вращаются и пульсируют от амплитуды.
    /// </summary>
    /// <remarks>
    /// Состояние каждой карточки вычисляется аналитически по времени <c>t</c>,
    /// поэтому рендер детерминирован и одинаково работает и в видео, и в превью
    /// (в том числе при перемотке).
    /// <para>
    /// Видео декодируется <b>один раз</b> при загрузке (берётся постер-кадр),
    /// а не в <see cref="Draw"/>: вызовы FFmpeg из UI-потока во время отрисовки
    /// приводили к нативному падению в <c>avformat</c>.
    /// </para>
    /// </remarks>
    public sealed class CollageFrameRenderer : IDisposable
    {
        /// <summary>Раскладка карточек: смещение по X/Y (доли кадра) и наклон (радианы).</summary>
        private static readonly (float X, float Y, float Rot)[] Layouts =
        {
            (0.00f, 0.00f, 0.00f),
            (-0.13f, 0.09f, -0.07f),
            (0.13f, -0.09f, 0.07f),
            (0.09f, 0.13f, 0.05f),
            (-0.09f, -0.13f, -0.05f),
        };

        private readonly CollageSettings _settings;
        private readonly CollageTimeline _timeline;
        private readonly IReadOnlyList<CollageItem> _items;

        /// <summary>Битмапы карточек (индекс элемента → битмап).</summary>
        private readonly Dictionary<int, CanvasBitmap> _bitmaps = new();

        /// <summary>Кэш цепочек эффектов (индекс элемента + стиль → изображение).</summary>
        private readonly Dictionary<(int Index, CollageStyle Style), ICanvasImage> _effects = new();

        public CollageFrameRenderer(
            CollageSettings settings,
            CollageTimeline timeline,
            IReadOnlyList<CollageItem> items)
        {
            _settings = settings ?? new CollageSettings();
            _timeline = timeline;
            _items = items;
        }

        public bool Enabled => _settings.Enabled && _timeline != null && _timeline.Cards.Count > 0;

        /// <summary>
        /// Загружает картинки коллажа в память. Для видео один раз декодируется
        /// постер-кадр (в фоне), чтобы <see cref="Draw"/> не трогал FFmpeg.
        /// </summary>
        public async Task LoadAsync(CanvasDevice device)
        {
            if (device == null || _items == null)
                return;

            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item == null || string.IsNullOrWhiteSpace(item.Path))
                    continue;

                try
                {
                    if (!File.Exists(item.Path))
                        continue;

                    if (item.IsVideo)
                    {
                        var poster = await Task.Run(() => ExtractPoster(item.Path)).ConfigureAwait(true);
                        if (poster == null)
                            continue;

                        _bitmaps[i] = CanvasBitmap.CreateFromBytes(
                            device,
                            poster.Value.Bytes,
                            poster.Value.Width,
                            poster.Value.Height,
                            Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized);
                    }
                    else
                    {
                        // Без ConfigureAwait(false): словарь _bitmaps читается из Draw
                        // на UI-потоке, поэтому заполнять его нужно там же.
                        var bitmap = await CanvasBitmap.LoadAsync(device, item.Path).AsTask();
                        _bitmaps[i] = bitmap;
                    }
                }
                catch
                {
                    // битый файл — карточка просто не нарисуется
                }
            }
        }

        /// <summary>Рисует все карточки, видимые в момент <paramref name="t"/>.</summary>
        public void Draw(CanvasDrawingSession ds, float width, float height, double t, float energy)
        {
            if (!Enabled || ds == null || width <= 1f || height <= 1f)
                return;

            foreach (var card in _timeline.CardsAt(t))
                DrawCard(ds, width, height, card, t, energy);

            DrawBeatFlash(ds, width, height, t);
        }

        /// <summary>Короткая вспышка кадра на музыкальный акцент.</summary>
        private void DrawBeatFlash(CanvasDrawingSession ds, float width, float height, double t)
        {
            if (!_settings.BeatFlash || _timeline.Beats.Count == 0)
                return;

            const double flashSeconds = 0.18;

            double hit = -1;
            for (int i = 0; i < _timeline.Beats.Count; i++)
            {
                double beat = _timeline.Beats[i];
                if (beat <= t && t - beat < flashSeconds)
                {
                    hit = beat;
                    break;
                }
            }

            if (hit < 0)
                return;

            double p = (t - hit) / flashSeconds;
            byte a = (byte)Math.Clamp(255.0 * _settings.BeatFlashAmount * (1.0 - p), 0.0, 255.0);
            if (a <= 0)
                return;

            ds.FillRectangle(new Rect(0, 0, width, height), Color.FromArgb(a, 255, 255, 255));
        }

        private void DrawCard(
            CanvasDrawingSession ds,
            float width,
            float height,
            CollageCard card,
            double t,
            float energy)
        {
            if (_items == null || card.ItemIndex < 0 || card.ItemIndex >= _items.Count)
                return;

            if (!_bitmaps.TryGetValue(card.ItemIndex, out var bitmap) || bitmap == null)
                return;

            double local = t - card.StartSeconds;
            if (local < 0 || local > card.DurationSeconds)
                return;

            // Stop-motion для скрапбукинга: квантуем время до 10 кадров/с.
            double animLocal = local;
            if (card.Style == CollageStyle.Scrapbook)
                animLocal = Math.Floor(local * 10.0) / 10.0;

            // Размеры карточки.
            float cardW = width * (float)Math.Clamp(_settings.CardScale, 0.2, 1.2);
            float aspect = GetAspect(bitmap);
            float cardH = cardW * aspect;

            float maxH = height * 0.78f;
            if (cardH > maxH)
            {
                cardH = maxH;
                cardW = cardH / aspect;
            }

            // Целевая позиция и наклон.
            var layout = Layouts[Math.Abs(card.Slot) % Layouts.Length];
            float targetX = width * (0.5f + layout.X);
            float targetY = height * (0.5f + layout.Y);
            float baseAngle = layout.Rot * (float)Math.Clamp(_settings.RotationAmount, 0.0, 1.0) * 2f;

            double enter = Math.Max(0.05, Math.Min(_settings.EnterSeconds, card.DurationSeconds * 0.5));
            double exit = Math.Max(0.0, Math.Min(_settings.ExitSeconds, card.DurationSeconds * 0.4));

            // Гравитация в пикселях/с², нормированная по высоте кадра.
            float g = (float)(7000.0 * Math.Clamp(_settings.Gravity, 0.05, 4.0) * (height / 1920.0));
            float restitution = (float)Math.Clamp(_settings.Bounciness, 0.0, 0.92);

            float x = targetX;
            float y = targetY;
            float scale = 1f;
            float scaleX = 1f;
            float angle = baseAngle;
            float angleY = 0f;
            float alpha = 1f;

            switch (card.EnterStyle)
            {
                case CollageEnterStyle.Drop:
                {
                    // Падение сверху с отскоками.
                    float startY = -cardH * 0.6f;
                    y = SimulateDrop(startY, targetY, g, restitution, animLocal);

                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);

                    // Небольшой боковой дрейф при падении.
                    float drift = (float)Math.Sin(card.Slot * 1.7) * width * 0.10f;
                    x = targetX + drift * (1f - ease);

                    // Покачивание при приземлении.
                    float wobble = (float)(Math.Exp(-3.0 * animLocal) * Math.Cos(9.0 * animLocal));
                    angle = baseAngle + wobble * 0.14f * (float)Math.Clamp(_settings.RotationAmount, 0.0, 1.0);

                    scale = 0.88f + 0.12f * ease;
                    break;
                }

                case CollageEnterStyle.Slide:
                {
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutBack(p);
                    float dir = card.Slot % 2 == 0 ? -1f : 1f;

                    x = targetX + dir * width * 0.9f * (1f - ease);
                    angle = baseAngle + dir * 0.55f * (1f - ease);
                    scale = 0.9f + 0.1f * ease;
                    break;
                }

                case CollageEnterStyle.Pop:
                {
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutBack(p);

                    scale = 0.2f + 0.8f * ease;
                    angle = baseAngle + (1f - ease) * 0.4f;
                    break;
                }

                case CollageEnterStyle.Flip:
                {
                    // Переворот по горизонтали: сжимаем по X и разворачиваем.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);

                    scaleX = Math.Max(0.02f, ease);
                    scale = 0.9f + 0.1f * ease;
                    angle = baseAngle + (1f - ease) * 0.25f;
                    break;
                }

                case CollageEnterStyle.Zoom:
                {
                    // Резкий наезд из глубины.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutBack(p);

                    scale = 0.08f + 0.92f * ease;
                    angle = baseAngle + (1f - ease) * 0.15f;
                    break;
                }

                case CollageEnterStyle.Spin:
                {
                    // Вкручивается с вращением на 360°.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);
                    float dir = card.Slot % 2 == 0 ? -1f : 1f;

                    angle = baseAngle + dir * (float)(Math.PI * 2.0) * (1f - ease);
                    scale = 0.25f + 0.75f * ease;
                    break;
                }

                case CollageEnterStyle.Rise:
                {
                    // Поднимается снизу вверх.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutBack(p);

                    y = targetY + height * 0.9f * (1f - ease);
                    angle = baseAngle + (1f - ease) * 0.2f;
                    scale = 0.9f + 0.1f * ease;
                    break;
                }

                case CollageEnterStyle.Swing:
                {
                    // Влетает по дуге с маятниковым покачиванием.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);
                    float dir = card.Slot % 2 == 0 ? -1f : 1f;

                    x = targetX + dir * width * 0.8f * (1f - ease);
                    y = targetY - (float)Math.Sin(p * Math.PI) * height * 0.12f;

                    float swing = (float)(Math.Exp(-2.5 * animLocal) * Math.Cos(7.0 * animLocal));
                    angle = baseAngle + dir * 0.7f * (1f - ease) + swing * 0.25f;

                    scale = 0.9f + 0.1f * ease;
                    break;
                }

                case CollageEnterStyle.Toss:
                {
                    // Бросается из угла по параболе.
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);
                    float dir = card.Slot % 2 == 0 ? -1f : 1f;

                    x = targetX + dir * width * 0.7f * (1f - ease);
                    y = targetY - height * 0.55f * (1f - ease) + (float)(0.5 * g * 0.15 * (1f - ease) * (1f - ease));

                    angle = baseAngle + dir * 1.1f * (1f - ease);
                    scale = 0.7f + 0.3f * ease;
                    break;
                }

                case CollageEnterStyle.Flip3D:
                {
                    // 3D-переворот: карточка повёрнута рубашкой (180°) и
                    // разворачивается к зрителю картинкой (0°).
                    float p = (float)Math.Clamp(animLocal / enter, 0.0, 1.0);
                    float ease = EaseOutCubic(p);

                    angleY = (float)(Math.PI * (1.0 - ease));
                    scale = 0.85f + 0.15f * ease;
                    break;
                }
            }

            // Объёмный наклон карточки в 3D (покачивание вокруг вертикальной оси).
            if (_settings.Tilt3D > 0.001)
            {
                double speed = Math.Max(0.05, _settings.Tilt3DSpeed);
                angleY += (float)(Math.Sin(local * speed * Math.PI * 2.0 + card.Slot * 1.3) * _settings.Tilt3D * 0.6);
            }

            // Реакция на амплитуду музыки.
            scale *= 1f + Math.Clamp(energy, 0f, 1f) * (float)_settings.PulseAmount;

            // Исчезновение в конце слота.
            if (exit > 0.01 && local > card.DurationSeconds - exit)
            {
                float p = (float)Math.Clamp((local - (card.DurationSeconds - exit)) / exit, 0.0, 1.0);
                alpha = 1f - p;
                scale *= 1f - 0.12f * p;

                // Карточка «уезжает» вниз, будто её утянуло гравитацией.
                y += (float)(0.5 * g * 0.25 * p * p * exit * exit);
            }

            if (alpha <= 0.01f)
                return;

            DrawCardImage(ds, card, bitmap, x, y, cardW, cardH, scale, scaleX, angle, angleY, alpha, local, energy);
        }

        private void DrawCardImage(
            CanvasDrawingSession ds,
            CollageCard card,
            CanvasBitmap bitmap,
            float x,
            float y,
            float cardW,
            float cardH,
            float scale,
            float scaleX,
            float angle,
            float angleY,
            float alpha,
            double localSeconds,
            float energy)
        {
            // 3D-поворот вокруг вертикальной оси: ширина сжимается по cos,
            // а перспектива добавляется лёгким вертикальным скосом.
            float cosY = (float)Math.Cos(angleY);
            float sinY = (float)Math.Sin(angleY);

            bool showBack = cosY < 0f;
            float depthScale = Math.Max(0.02f, Math.Abs(cosY));
            float skew = sinY * 0.18f;

            var shear = new Matrix3x2(1f, skew, 0f, 1f, 0f, 0f);

            var transform =
                Matrix3x2.CreateTranslation(-cardW / 2f, -cardH / 2f) *
                Matrix3x2.CreateScale(scaleX * depthScale, scale) *
                shear *
                Matrix3x2.CreateRotation(angle) *
                Matrix3x2.CreateTranslation(x, y);

            var previous = ds.Transform;
            ds.Transform = transform * previous;

            try
            {
                var size = bitmap.SizeInPixels;

                CollageStylePainter.Draw(ds, new CollageCardContext
                {
                    Bitmap = bitmap,
                    Image = GetEffect(card.ItemIndex, card.Style, bitmap),
                    SourceRect = new Rect(0, 0, size.Width, size.Height),
                    Width = cardW,
                    Height = cardH,
                    Alpha = alpha,
                    LocalSeconds = localSeconds,
                    DurationSeconds = card.DurationSeconds,
                    Energy = energy,
                    Slot = card.Slot,
                    Style = card.Style,
                    ShowBack = showBack,
                    Settings = _settings,
                });
            }
            finally
            {
                ds.Transform = previous;
            }
        }

        /// <summary>
        /// Возвращает (и кэширует) цепочку эффектов для пары «элемент + стиль».
        /// </summary>
        private ICanvasImage GetEffect(int index, CollageStyle style, CanvasBitmap bitmap)
        {
            var key = (index, style);
            if (_effects.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var effect = CollageImageEffects.Build(bitmap, style);
            _effects[key] = effect;
            return effect;
        }

        private static float GetAspect(CanvasBitmap bitmap)
        {
            if (bitmap == null)
                return 1.0f;

            var size = bitmap.SizeInPixels;
            if (size.Width <= 0 || size.Height <= 0)
                return 1.0f;

            return Math.Clamp(size.Height / (float)size.Width, 0.55f, 1.5f);
        }

        /// <summary>
        /// Достаёт один постер-кадр из видео. Вызывается в фоне при загрузке,
        /// чтобы во время отрисовки FFmpeg вообще не трогался.
        /// </summary>
        private static (byte[] Bytes, int Width, int Height)? ExtractPoster(string path)
        {
            try
            {
                using var file = MediaFile.Open(path, new MediaOptions
                {
                    StreamsToLoad = MediaMode.Video,
                    VideoPixelFormat = ImagePixelFormat.Bgra32
                });

                var stream = file.Video;
                if (stream == null)
                    return null;

                // Пробуем взять кадр из середины клипа, иначе — с начала.
                double at = 0.5;
                try
                {
                    double duration = file.Info.Duration.TotalSeconds;
                    if (duration > 0.4)
                        at = Math.Min(duration * 0.35, 2.0);
                }
                catch
                {
                    // длительность неизвестна — берём 0.5 с
                }

                if (!stream.TryGetFrame(TimeSpan.FromSeconds(at), out var frame) &&
                    !stream.TryGetFrame(TimeSpan.Zero, out frame))
                {
                    return null;
                }

                return (frame.Data.ToArray(), frame.ImageSize.Width, frame.ImageSize.Height);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Аналитическая симуляция падения с отскоками: тело стартует из <paramref name="startY"/>
        /// без начальной скорости, падает с ускорением <paramref name="g"/> до <paramref name="targetY"/>
        /// и отскакивает с коэффициентом восстановления <paramref name="restitution"/>.
        /// </summary>
        private static float SimulateDrop(float startY, float targetY, float g, float restitution, double time)
        {
            float distance = targetY - startY;
            if (distance <= 0.001f || g <= 0.001f)
                return targetY;

            double tFall = Math.Sqrt(2.0 * distance / g);
            if (time <= tFall)
                return startY + (float)(0.5 * g * time * time);

            double t = time - tFall;
            float impactV = (float)(g * tFall);

            for (int i = 0; i < 8; i++)
            {
                float upV = impactV * restitution;
                if (upV < 30f)
                    break;

                double tBounce = 2.0 * upV / g;
                if (t <= tBounce)
                    return targetY - (float)(upV * t) + (float)(0.5 * g * t * t);

                t -= tBounce;
                impactV = upV;
            }

            return targetY;
        }

        private static float EaseOutCubic(float p)
        {
            float q = 1f - p;
            return 1f - q * q * q;
        }

        private static float EaseOutBack(float p)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float q = p - 1f;
            return 1f + c3 * q * q * q + c1 * q * q;
        }

        public void Dispose()
        {
            foreach (var kv in _effects)
            {
                // Базовый стиль возвращает сам битмап — его освобождает _bitmaps.
                if (kv.Value is IDisposable disposable && !ReferenceEquals(kv.Value, _bitmaps.GetValueOrDefault(kv.Key.Index)))
                {
                    try { disposable.Dispose(); } catch { /* ignore */ }
                }
            }

            _effects.Clear();

            foreach (var kv in _bitmaps)
            {
                try { kv.Value?.Dispose(); } catch { /* ignore */ }
            }

            _bitmaps.Clear();
        }
    }
}

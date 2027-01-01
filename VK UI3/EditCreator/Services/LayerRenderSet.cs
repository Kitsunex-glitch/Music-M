using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using VK_UI3.EditCreator.Models;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Набор рендереров одного слоя. Заполняются только те поля,
    /// которые соответствуют типу слоя.
    /// </summary>
    public sealed class LayerRenderers
    {
        public EditLayerKind Kind { get; init; }

        public SnowFrameRenderer Snow { get; set; }

        public AntigravityFrameRenderer Antigravity { get; set; }

        public BrandingFrameRenderer Branding { get; set; }

        public CollageFrameRenderer Collage { get; set; }

        public LyricsFrameRenderer Lyrics { get; set; }

        public TrackInfoFrameRenderer TrackInfo { get; set; }
    }

    /// <summary>
    /// Хранилище рендереров по идентификатору слоя. Позволяет иметь
    /// произвольное количество слоёв одного типа (несколько снегов, текстов и т.д.).
    /// </summary>
    public sealed class LayerRenderSet : IDisposable
    {
        private readonly Dictionary<string, LayerRenderers> _map = new();

        /// <summary>Возвращает рендереры слоя (или null, если слой ещё не подготовлен).</summary>
        public LayerRenderers Get(string layerId)
        {
            if (string.IsNullOrEmpty(layerId))
                return null;

            return _map.TryGetValue(layerId, out var r) ? r : null;
        }

        /// <summary>Регистрирует рендереры для слоя.</summary>
        public void Set(string layerId, LayerRenderers renderers)
        {
            if (string.IsNullOrEmpty(layerId) || renderers == null)
                return;

            _map[layerId] = renderers;
        }

        /// <summary>Удаляет рендереры слоя (например, если слой удалили из проекта).</summary>
        public void Remove(string layerId)
        {
            if (string.IsNullOrEmpty(layerId))
                return;

            if (_map.TryGetValue(layerId, out var r))
            {
                DisposeRenderers(r);
                _map.Remove(layerId);
            }
        }

        /// <summary>
        /// Создаёт рендереры для всех слоёв проекта. Тяжёлые ресурсы
        /// (картинки коллажа, иконка брендинга) загружаются асинхронно.
        /// </summary>
        public static async Task<LayerRenderSet> BuildAsync(
            CanvasDevice device,
            EditProject project,
            double durationSeconds,
            AudioEnvelope envelope)
        {
            var set = new LayerRenderSet();
            if (project == null)
                return set;

            var format = project.Format ?? StoryFormat.Story9x16;

            foreach (var layer in project.Layers)
            {
                if (layer == null)
                    continue;

                var renderers = new LayerRenderers { Kind = layer.Kind };

                switch (layer.Kind)
                {
                    case EditLayerKind.Snow:
                    {
                        var settings = layer.Settings as SnowSettings ?? new SnowSettings();
                        renderers.Snow = new SnowFrameRenderer(settings);
                        break;
                    }

                    case EditLayerKind.Antigravity:
                    {
                        var settings = layer.Settings as AntigravitySettings ?? new AntigravitySettings();
                        renderers.Antigravity = new AntigravityFrameRenderer(settings);
                        break;
                    }

                    case EditLayerKind.Branding:
                    {
                        var settings = layer.Settings as BrandingSettings ?? new BrandingSettings();
                        renderers.Branding = new BrandingFrameRenderer(settings);
                        try { await renderers.Branding.LoadAsync(device); } catch { /* ignore */ }
                        break;
                    }

                    case EditLayerKind.Lyrics:
                    {
                        var settings = layer.Settings as LyricsSettings ?? project.LyricsSettings;
                        if (project.Lyrics?.LyricsLines != null && project.Lyrics.LyricsLines.Count > 0)
                            renderers.Lyrics = new LyricsFrameRenderer(project.Lyrics, format.Width, format.Height, settings);
                        break;
                    }

                    case EditLayerKind.Collage:
                    {
                        var settings = layer.Settings as CollageSettings ?? new CollageSettings();
                        var timeline = CollagePlanner.Plan(
                            project.CollageItems,
                            Math.Max(0.01, durationSeconds),
                            envelope,
                            settings);

                        renderers.Collage = new CollageFrameRenderer(settings, timeline, project.CollageItems);
                        try { await renderers.Collage.LoadAsync(device); } catch { /* ignore */ }
                        break;
                    }

                    case EditLayerKind.TrackInfo:
                    {
                        var settings = layer.Settings as TrackInfoSettings ?? new TrackInfoSettings();
                        renderers.TrackInfo = new TrackInfoFrameRenderer(settings);
                        break;
                    }
                }

                set.Set(layer.Id, renderers);
            }

            return set;
        }

        private static void DisposeRenderers(LayerRenderers r)
        {
            if (r == null)
                return;

            // Из рендереров слоёв IDisposable реализует только коллаж
            // (он держит битмапы и цепочки эффектов).
            try { r.Collage?.Dispose(); } catch { /* ignore */ }
        }

        public void Dispose()
        {
            foreach (var kv in _map)
                DisposeRenderers(kv.Value);

            _map.Clear();
        }
    }
}

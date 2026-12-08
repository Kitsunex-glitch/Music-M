using System;
using System.Text.Json;

namespace MusicM.GameBarWidget
{
    /// <summary>
    /// Снимок состояния плеера, приходящий от основного приложения (WinUI 3)
    /// построчным JSON через Named Pipe.
    ///
    /// Модель отделена от UI: MainPage только применяет готовые поля к контролам,
    /// а разбор JSON живёт здесь. Это упрощает тестирование и убирает дублирование.
    /// </summary>
    internal sealed class TrackStatus
    {
        public string Title { get; private set; } = string.Empty;
        public string Artist { get; private set; } = string.Empty;
        public string CoverUrl { get; private set; } = string.Empty;
        public bool IsPlaying { get; private set; }
        public bool HasTrack { get; private set; }
        public bool IsMuted { get; private set; }

        /// <summary>Текущая позиция трека в секундах.</summary>
        public double PositionSeconds { get; private set; }

        /// <summary>Длительность трека в секундах (0, если неизвестна).</summary>
        public double DurationSeconds { get; private set; }

        /// <summary>Громкость в процентах (0..100).</summary>
        public double VolumePercent { get; private set; }

        /// <summary>
        /// Разбирает JSON-строку статуса. Возвращает <c>null</c>, если строка пуста,
        /// это не сообщение "status" или JSON некорректен — вызывающий просто
        /// игнорирует такой пакет.
        /// </summary>
        public static TrackStatus TryParse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                using (var doc = JsonDocument.Parse(json))
                {
                    var root = doc.RootElement;

                    // Обрабатываем только сообщения типа "status".
                    if (root.TryGetProperty("Type", out var typeEl) &&
                        !string.Equals(typeEl.GetString(), "status", StringComparison.OrdinalIgnoreCase))
                        return null;

                    var status = new TrackStatus();

                    if (root.TryGetProperty("Title", out var t)) status.Title = t.GetString() ?? string.Empty;
                    if (root.TryGetProperty("Artist", out var a)) status.Artist = a.GetString() ?? string.Empty;
                    if (root.TryGetProperty("CoverUrl", out var c)) status.CoverUrl = c.GetString() ?? string.Empty;
                    if (root.TryGetProperty("IsPlaying", out var p)) status.IsPlaying = p.ValueKind == JsonValueKind.True;
                    if (root.TryGetProperty("IsMuted", out var m)) status.IsMuted = m.ValueKind == JsonValueKind.True;

                    if (root.TryGetProperty("PositionSeconds", out var pos) && pos.ValueKind == JsonValueKind.Number)
                        status.PositionSeconds = pos.GetDouble();
                    if (root.TryGetProperty("DurationSeconds", out var dur) && dur.ValueKind == JsonValueKind.Number)
                        status.DurationSeconds = dur.GetDouble();
                    if (root.TryGetProperty("VolumePercent", out var vol) && vol.ValueKind == JsonValueKind.Number)
                        status.VolumePercent = vol.GetDouble();

                    if (root.TryGetProperty("HasTrack", out var h))
                        status.HasTrack = h.ValueKind == JsonValueKind.True;
                    else
                        status.HasTrack = !string.IsNullOrEmpty(status.Title);

                    return status;
                }
            }
            catch (Exception ex)
            {
                WidgetLog.Info("TrackStatus.TryParse error: " + ex.Message);
                return null;
            }
        }
    }
}

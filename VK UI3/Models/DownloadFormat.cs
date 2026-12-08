using System;
using System.Collections.Generic;
using System.Linq;

namespace VK_UI3.Models
{
    /// <summary>
    /// Формат (кодек) файла при скачивании трека.
    /// Значение хранится в настройках под ключом <see cref="DownloadFormatHelper.SettingsKey"/>.
    /// </summary>
    public enum DownloadFormat
    {
        /// <summary>
        /// Как у исходного потока (без перекодирования, копирование кодека).
        /// </summary>
        Original = 0,

        /// <summary>
        /// MP3 (libmp3lame). Максимальная совместимость.
        /// </summary>
        Mp3 = 1,

        /// <summary>
        /// AAC (aac). Лучшее качество при небольшом размере.
        /// </summary>
        Aac = 2,

        /// <summary>
        /// FLAC (lossless). Без потерь, большой размер.
        /// </summary>
        Flac = 3
    }

    /// <summary>
    /// Описание формата скачивания: расширение файла, имя кодека FFmpeg и битрейт по умолчанию.
    /// </summary>
    public sealed class DownloadFormatInfo
    {
        public DownloadFormat Format { get; init; }

        /// <summary>Короткое название для списка настроек.</summary>
        public string Title { get; init; }

        /// <summary>Подробное описание: что даёт формат, плюсы и минусы.</summary>
        public string Description { get; init; }

        /// <summary>Расширение выходного файла без точки (mp3, m4a, flac).</summary>
        public string Extension { get; init; }

        /// <summary>
        /// Имя кодека для FFmpeg-энкодера. Пустая строка означает копирование
        /// исходного кодека без перекодирования.
        /// </summary>
        public string EncoderName { get; init; }

        /// <summary>Битрейт по умолчанию в кбит/с (0 — не применяется, например для FLAC/Original).</summary>
        public int DefaultBitrateKbps { get; init; }

        /// <summary>Контейнерный формат для FFmpeg (например: mp3, ipod, flac).</summary>
        public string ContainerFormat { get; init; }

        public override string ToString() => Title;
    }

    /// <summary>
    /// Метаданные форматов скачивания и работа с настройкой.
    /// </summary>
    public static class DownloadFormatHelper
    {
        /// <summary>Ключ настройки в <c>SettingsTable</c>.</summary>
        public const string SettingsKey = "downloadFormat";

        /// <summary>Формат по умолчанию.</summary>
        public const DownloadFormat Default = DownloadFormat.Original;

        private static readonly IReadOnlyList<DownloadFormatInfo> _all = new List<DownloadFormatInfo>
        {
            new DownloadFormatInfo
            {
                Format = DownloadFormat.Original,
                Title = "Как в источнике (без перекодирования)",
                Description = "Файл сохраняется в исходном кодеке потока (mp3/aac/flac) без перекодирования: " +
                              "максимальная скорость и полное сохранение качества. Расширение подбирается по кодеку.",
                Extension = "mp3",
                EncoderName = "",
                DefaultBitrateKbps = 0,
                ContainerFormat = ""
            },
            new DownloadFormatInfo
            {
                Format = DownloadFormat.Mp3,
                Title = "MP3",
                Description = "Перекодирование в MP3 (libmp3lame). Максимальная совместимость с любыми плеерами " +
                              "и устройствами. Небольшие потери качества относительно источника.",
                Extension = "mp3",
                EncoderName = "libmp3lame",
                DefaultBitrateKbps = 320,
                ContainerFormat = "mp3"
            },
            new DownloadFormatInfo
            {
                Format = DownloadFormat.Aac,
                Title = "AAC (M4A)",
                Description = "Перекодирование в AAC. Лучшее качество при небольшом размере файла, " +
                              "хорошо поддерживается современными плеерами и телефонами.",
                Extension = "m4a",
                EncoderName = "aac",
                DefaultBitrateKbps = 256,
                ContainerFormat = "ipod"
            },
            new DownloadFormatInfo
            {
                Format = DownloadFormat.Flac,
                Title = "FLAC (lossless)",
                Description = "Перекодирование в FLAC без потерь. Максимальное качество и большой размер файла. " +
                              "Имеет смысл только при наличии качественного источника.",
                Extension = "flac",
                EncoderName = "flac",
                DefaultBitrateKbps = 0,
                ContainerFormat = "flac"
            }
        };

        /// <summary>Все форматы в порядке отображения.</summary>
        public static IReadOnlyList<DownloadFormatInfo> All => _all;

        /// <summary>Метаданные формата.</summary>
        public static DownloadFormatInfo GetInfo(DownloadFormat format)
        {
            return _all.FirstOrDefault(x => x.Format == format) ?? _all[0];
        }

        /// <summary>
        /// Возвращает расширение выходного файла с учетом формата и типа исходного потока.
        /// <para>
        /// Для режима <see cref="DownloadFormat.Original"/> расширение подбирается по
        /// типу потока (<c>audio_streams</c>: mp3/aac/flac), т.к. файл не перекодируется.
        /// Для остальных режимов используется расширение, заданное форматом.
        /// </para>
        /// </summary>
        public static string GetExtension(DownloadFormat format, string streamType)
        {
            if (format != DownloadFormat.Original)
                return GetInfo(format).Extension;

            return streamType?.ToLowerInvariant() switch
            {
                "aac" => "m4a",
                "flac" => "flac",
                "mp3" => "mp3",
                "opus" => "opus",
                "vorbis" => "ogg",
                _ => "mp3"
            };
        }

        /// <summary>Читает выбранный формат из настроек.</summary>
        public static DownloadFormat GetSelected()
        {
            try
            {
                var setting = DB.SettingsTable.GetSetting(SettingsKey);

                if (setting == null || string.IsNullOrWhiteSpace(setting.settingValue))
                    return Default;

                if (Enum.TryParse<DownloadFormat>(setting.settingValue, true, out var parsed)
                    && Enum.IsDefined(typeof(DownloadFormat), parsed))
                    return parsed;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[DownloadFormat] Failed to read setting: {ex.Message}");
            }

            return Default;
        }

        /// <summary>Сохраняет выбранный формат в настройки.</summary>
        public static void SetSelected(DownloadFormat format)
        {
            try
            {
                DB.SettingsTable.SetSetting(SettingsKey, format.ToString());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[DownloadFormat] Failed to save setting: {ex.Message}");
            }
        }
    }
}

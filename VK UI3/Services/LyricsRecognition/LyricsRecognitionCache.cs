using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VK_UI3.Services.LyricsRecognition
{
    /// <summary>Строка кэшированного распознанного текста.</summary>
    public sealed class CachedLyricLine
    {
        public int StartMs { get; set; }

        public int EndMs { get; set; }

        public string Text { get; set; } = string.Empty;
    }

    /// <summary>Содержимое файла кэша распознавания для одного трека.</summary>
    public sealed class CachedRecognition
    {
        public string ModelId { get; set; } = string.Empty;

        public double DurationSeconds { get; set; }

        public DateTime CreatedUtc { get; set; }

        public List<CachedLyricLine> Lines { get; set; } = new();
    }

    /// <summary>
    /// Кэш результатов распознавания текста. Один файл на трек:
    /// <c>%LOCALAPPDATA%\MusicM\LyricsRecognitionCache\{ключ}.json</c>.
    /// Повторное открытие текста того же трека не запускает распознавание заново.
    /// </summary>
    public static class LyricsRecognitionCache
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = false
        };

        private static readonly SemaphoreSlim IoGate = new(1, 1);

        public static string CacheDirectory
        {
            get
            {
                var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(root))
                    root = Path.GetTempPath();

                return Path.Combine(root, "MusicM", "LyricsRecognitionCache");
            }
        }

        /// <summary>Ключ трека: владелец + id + длительность (округлённая).</summary>
        public static string BuildTrackKey(long ownerId, long trackId, double durationSeconds)
        {
            int seconds = (int)Math.Round(Math.Max(0, durationSeconds));
            return $"{ownerId}_{trackId}_{seconds}";
        }

        private static string GetFilePath(string trackKey)
        {
            var safe = new StringBuilder(trackKey.Length);
            foreach (var ch in trackKey)
            {
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-')
                    safe.Append(ch);
                else
                    safe.Append('_');
            }

            return Path.Combine(CacheDirectory, safe + ".json");
        }

        /// <summary>Читает кэш. Возвращает <c>null</c>, если файла нет или он повреждён.</summary>
        public static async Task<CachedRecognition> TryReadAsync(string trackKey, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(trackKey))
                return null;

            var path = GetFilePath(trackKey);
            if (!File.Exists(path))
                return null;

            await IoGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var json = await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json))
                    return null;

                var cached = JsonSerializer.Deserialize<CachedRecognition>(json, JsonOptions);
                if (cached?.Lines == null || cached.Lines.Count == 0)
                    return null;

                return cached;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Повреждённый кэш — просто игнорируем, распознаем заново.
                return null;
            }
            finally
            {
                IoGate.Release();
            }
        }

        /// <summary>Синхронная версия чтения (для быстрых проверок).</summary>
        public static CachedRecognition TryRead(string trackKey)
        {
            try
            {
                return TryReadAsync(trackKey, CancellationToken.None).GetAwaiter().GetResult();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Сохраняет результат распознавания.</summary>
        public static async Task WriteAsync(string trackKey, CachedRecognition data, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(trackKey) || data == null)
                return;

            await IoGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                Directory.CreateDirectory(CacheDirectory);

                var path = GetFilePath(trackKey);
                var tempPath = path + ".tmp";

                var json = JsonSerializer.Serialize(data, JsonOptions);
                await File.WriteAllTextAsync(tempPath, json, token).ConfigureAwait(false);

                if (File.Exists(path))
                    File.Delete(path);

                File.Move(tempPath, path);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Кэш — не критичная часть: ошибка записи не должна ломать распознавание.
            }
            finally
            {
                IoGate.Release();
            }
        }

        /// <summary>Есть ли кэш для трека.</summary>
        public static bool Exists(string trackKey)
        {
            if (string.IsNullOrWhiteSpace(trackKey))
                return false;

            return File.Exists(GetFilePath(trackKey));
        }

        /// <summary>Удаляет кэш конкретного трека.</summary>
        public static void Remove(string trackKey)
        {
            if (string.IsNullOrWhiteSpace(trackKey))
                return;

            try
            {
                var path = GetFilePath(trackKey);
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // ignore
            }
        }

        /// <summary>Полная очистка кэша распознавания.</summary>
        public static void Clear()
        {
            try
            {
                if (!Directory.Exists(CacheDirectory))
                    return;

                foreach (var file in Directory.EnumerateFiles(CacheDirectory, "*.json"))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch
                    {
                        // ignore
                    }
                }
            }
            catch
            {
                // ignore
            }
        }

        /// <summary>Суммарный размер кэша в байтах.</summary>
        public static long GetCacheSizeBytes()
        {
            try
            {
                if (!Directory.Exists(CacheDirectory))
                    return 0;

                long total = 0;
                foreach (var file in Directory.EnumerateFiles(CacheDirectory, "*.json"))
                {
                    try
                    {
                        total += new FileInfo(file).Length;
                    }
                    catch
                    {
                        // ignore
                    }
                }

                return total;
            }
            catch
            {
                return 0;
            }
        }
    }
}

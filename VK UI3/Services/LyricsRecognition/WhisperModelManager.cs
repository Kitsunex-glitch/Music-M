using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace VK_UI3.Services.LyricsRecognition
{
    /// <summary>Прогресс скачивания модели.</summary>
    public sealed class WhisperModelDownloadProgress
    {
        public string ModelId { get; init; } = string.Empty;

        /// <summary>0..1, либо -1 если размер неизвестен.</summary>
        public double Fraction { get; init; }

        public long BytesReceived { get; init; }

        public long TotalBytes { get; init; }
    }

    /// <summary>
    /// Хранилище моделей Whisper: скачивание, удаление, выбор активной модели.
    /// Файлы лежат в <c>%LOCALAPPDATA%\MusicM\WhisperModels</c>.
    /// </summary>
    public static class WhisperModelManager
    {
        private const string SelectedModelSettingKey = "lyrics.whisperModel";

        private const string UseGpuSettingKey = "lyrics.whisperUseGpu";

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            try
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("MusicM/1.0 (Whisper model downloader)");
            }
            catch
            {
                // ignore
            }

            return client;
        }

        /// <summary>Папка с моделями.</summary>
        public static string ModelsDirectory
        {
            get
            {
                var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(root))
                    root = Path.GetTempPath();

                return Path.Combine(root, "MusicM", "WhisperModels");
            }
        }

        public static IReadOnlyList<WhisperModelInfo> Models => WhisperModelCatalog.Models;

        /// <summary>Полный путь к файлу модели (файл может ещё не существовать).</summary>
        public static string GetModelPath(string modelId)
        {
            var info = WhisperModelCatalog.Find(modelId);
            if (info == null)
                return null;

            return Path.Combine(ModelsDirectory, info.FileName);
        }

        /// <summary>Модель скачана и файл не пустой.</summary>
        public static bool IsInstalled(string modelId)
        {
            var path = GetModelPath(modelId);
            if (string.IsNullOrEmpty(path))
                return false;

            try
            {
                var file = new FileInfo(path);
                return file.Exists && file.Length > 1024 * 1024;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Размер установленной модели в байтах (0 — не установлена).</summary>
        public static long GetInstalledSize(string modelId)
        {
            var path = GetModelPath(modelId);
            if (string.IsNullOrEmpty(path))
                return 0;

            try
            {
                var file = new FileInfo(path);
                return file.Exists ? file.Length : 0;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>Суммарный размер всех установленных моделей (для UI).</summary>
        public static long GetTotalInstalledSize()
        {
            long total = 0;
            foreach (var model in WhisperModelCatalog.Models)
                total += GetInstalledSize(model.Id);

            return total;
        }

        /// <summary>Выбранная пользователем модель (может быть не установлена).</summary>
        public static string SelectedModelId
        {
            get
            {
                try
                {
                    var saved = DB.SettingsTable.GetSetting(SelectedModelSettingKey, null)?.settingValue;
                    if (!string.IsNullOrWhiteSpace(saved) && WhisperModelCatalog.Find(saved) != null)
                        return saved;
                }
                catch
                {
                    // ignore
                }

                return WhisperModelCatalog.DefaultModelId;
            }
            set
            {
                try
                {
                    if (WhisperModelCatalog.Find(value) == null)
                        return;

                    DB.SettingsTable.SetSetting(SelectedModelSettingKey, value);
                }
                catch
                {
                    // ignore
                }
            }
        }

        /// <summary>
        /// Использовать ли GPU (Vulkan) для распознавания. По умолчанию — да:
        /// если видеокарта/драйвер не подходят, распознавание само откатится на CPU.
        /// </summary>
        public static bool UseGpu
        {
            get
            {
                try
                {
                    var saved = DB.SettingsTable.GetSetting(UseGpuSettingKey, null)?.settingValue;
                    if (!string.IsNullOrWhiteSpace(saved))
                        return saved != "0";
                }
                catch
                {
                    // ignore
                }

                return true;
            }
            set
            {
                try
                {
                    DB.SettingsTable.SetSetting(UseGpuSettingKey, value ? "1" : "0");
                }
                catch
                {
                    // ignore
                }
            }
        }

        /// <summary>
        /// Модель, которую реально можно использовать прямо сейчас: выбранная,
        /// если установлена, иначе первая установленная, иначе <c>null</c>.
        /// </summary>
        public static string ResolveUsableModelId()
        {
            var selected = SelectedModelId;
            if (IsInstalled(selected))
                return selected;

            foreach (var model in WhisperModelCatalog.Models)
            {
                if (IsInstalled(model.Id))
                    return model.Id;
            }

            return null;
        }

        /// <summary>Есть ли хоть одна установленная модель.</summary>
        public static bool HasAnyInstalledModel => ResolveUsableModelId() != null;

        /// <summary>
        /// Скачивает модель. Файл пишется во временный <c>.part</c> и переименовывается
        /// только после успешного завершения — прерванная загрузка не оставит «битую» модель.
        /// </summary>
        public static async Task DownloadAsync(
            string modelId,
            IProgress<WhisperModelDownloadProgress> progress,
            CancellationToken token)
        {
            var info = WhisperModelCatalog.Find(modelId);
            if (info == null)
                throw new ArgumentException($"Неизвестная модель: {modelId}", nameof(modelId));

            Directory.CreateDirectory(ModelsDirectory);

            var targetPath = Path.Combine(ModelsDirectory, info.FileName);
            var tempPath = targetPath + ".part";

            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch
            {
                // ignore
            }

            using var response = await Http
                .GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);

            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? info.SizeBytes;

            await using (var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            await using (var destination = new FileStream(
                tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                long received = 0;
                int read;

                while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false)) > 0)
                {
                    await destination.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    received += read;

                    progress?.Report(new WhisperModelDownloadProgress
                    {
                        ModelId = modelId,
                        BytesReceived = received,
                        TotalBytes = totalBytes,
                        Fraction = totalBytes > 0 ? Math.Clamp((double)received / totalBytes, 0, 1) : -1
                    });
                }
            }

            token.ThrowIfCancellationRequested();

            if (File.Exists(targetPath))
                File.Delete(targetPath);

            File.Move(tempPath, targetPath);

            progress?.Report(new WhisperModelDownloadProgress
            {
                ModelId = modelId,
                BytesReceived = totalBytes,
                TotalBytes = totalBytes,
                Fraction = 1
            });
        }

        /// <summary>Удаляет скачанную модель с диска.</summary>
        public static void Delete(string modelId)
        {
            var path = GetModelPath(modelId);
            if (string.IsNullOrEmpty(path))
                return;

            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // ignore
            }
        }

        /// <summary>Убирает «хвосты» прерванных загрузок.</summary>
        public static void CleanupPartialDownloads()
        {
            try
            {
                if (!Directory.Exists(ModelsDirectory))
                    return;

                foreach (var file in Directory.EnumerateFiles(ModelsDirectory, "*.part"))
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
    }
}

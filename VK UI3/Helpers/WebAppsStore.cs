using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using VK_UI3.DB;

namespace VK_UI3.Helpers
{
    /// <summary>
    /// Одна пользовательская веб-ссылка (веб-приложение), открываемая во встроенном браузере.
    /// </summary>
    public sealed class WebAppEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Title { get; set; }
        public string Url { get; set; }

        /// <summary>Мини-приложение VK (vk.ru/appXXXX) — поднимаем VK Bridge.</summary>
        public bool IsVkMiniApp { get; set; }

        /// <summary>Отображаемое имя (название или адрес).</summary>
        public string DisplayTitle =>
            string.IsNullOrWhiteSpace(Title) ? Url : Title;
    }

    /// <summary>
    /// Хранилище пользовательских веб-приложений (список ссылок из настроек).
    /// Сохраняется в SettingsTable под одним ключом в виде JSON.
    /// </summary>
    public static class WebAppsStore
    {
        private const string SettingKey = "customWebApps";

        private static readonly object _lock = new();
        private static List<WebAppEntry> _cache;

        /// <summary>Все сохранённые веб-приложения (копия списка).</summary>
        public static List<WebAppEntry> GetAll()
        {
            lock (_lock)
            {
                return Load().Select(Clone).ToList();
            }
        }

        /// <summary>Добавляет ссылку. Возвращает <c>false</c>, если адрес некорректен.</summary>
        public static bool Add(string title, string url, out WebAppEntry added)
        {
            added = null;

            var normalized = NormalizeUrl(url);
            if (normalized == null)
                return false;

            lock (_lock)
            {
                var list = Load();

                // Одинаковые ссылки не дублируем — обновляем название.
                var existing = list.FirstOrDefault(x =>
                    string.Equals(x.Url, normalized, StringComparison.OrdinalIgnoreCase));

                if (existing != null)
                {
                    existing.Title = CleanTitle(title, normalized);
                    Save(list);
                    added = Clone(existing);
                    return true;
                }

                var entry = new WebAppEntry
                {
                    Title = CleanTitle(title, normalized),
                    Url = normalized,
                    IsVkMiniApp = VkMiniAppHelper.IsMiniAppUrl(normalized)
                };

                list.Add(entry);
                Save(list);
                added = Clone(entry);
                return true;
            }
        }

        /// <summary>Удаляет ссылку по идентификатору.</summary>
        public static bool Remove(string id)
        {
            lock (_lock)
            {
                var list = Load();
                var removed = list.RemoveAll(x => x.Id == id) > 0;
                if (removed)
                    Save(list);
                return removed;
            }
        }

        /// <summary>Меняет название ссылки.</summary>
        public static void Rename(string id, string title)
        {
            lock (_lock)
            {
                var list = Load();
                var entry = list.FirstOrDefault(x => x.Id == id);
                if (entry == null)
                    return;

                entry.Title = CleanTitle(title, entry.Url);
                Save(list);
            }
        }

        #region Helpers

        /// <summary>
        /// Проверяет и нормализует адрес: добавляет https://, если схема не указана.
        /// Возвращает <c>null</c>, если это не похоже на http(s)-ссылку.
        /// </summary>
        public static string NormalizeUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return null;

            var value = url.Trim();

            if (!value.Contains("://", StringComparison.Ordinal))
                value = "https://" + value;

            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
                return null;

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                return null;

            if (string.IsNullOrWhiteSpace(uri.Host) || !uri.Host.Contains('.'))
                return null;

            return uri.AbsoluteUri;
        }

        private static string CleanTitle(string title, string url)
        {
            var value = title?.Trim();
            if (!string.IsNullOrWhiteSpace(value))
                return value;

            try
            {
                return new Uri(url).Host;
            }
            catch
            {
                return url;
            }
        }

        private static List<WebAppEntry> Load()
        {
            if (_cache != null)
                return _cache;

            _cache = new List<WebAppEntry>();

            try
            {
                var setting = SettingsTable.GetSetting(SettingKey);
                if (setting == null || string.IsNullOrWhiteSpace(setting.settingValue))
                    return _cache;

                var parsed = JsonSerializer.Deserialize<List<WebAppEntry>>(setting.settingValue);
                if (parsed != null)
                {
                    foreach (var item in parsed.Where(x => !string.IsNullOrWhiteSpace(x?.Url)))
                    {
                        if (string.IsNullOrWhiteSpace(item.Id))
                            item.Id = Guid.NewGuid().ToString("N");

                        item.IsVkMiniApp = VkMiniAppHelper.IsMiniAppUrl(item.Url);
                        _cache.Add(item);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[WebAppsStore] Load failed: {ex.Message}");
            }

            return _cache;
        }

        private static void Save(List<WebAppEntry> list)
        {
            _cache = list;

            try
            {
                var json = JsonSerializer.Serialize(list);
                SettingsTable.SetSetting(SettingKey, json);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[WebAppsStore] Save failed: {ex.Message}");
            }
        }

        private static WebAppEntry Clone(WebAppEntry entry) => new()
        {
            Id = entry.Id,
            Title = entry.Title,
            Url = entry.Url,
            IsVkMiniApp = entry.IsVkMiniApp
        };

        #endregion
    }
}

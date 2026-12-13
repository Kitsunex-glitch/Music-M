using System;
using System.Collections.Generic;
using System.Linq;
using VK_UI3.DB;
using VK_UI3.Models;

namespace VK_UI3.Services
{
    public static class FfmpegSettingsManager
    {
        private const string SettingsPrefix = "ffmpeg_";
        private static Dictionary<string, FfmpegSettingItem> _cachedSettings;

        /// <summary>
        /// Стандартные значения настроек FFMPEG. Формируется из единого реестра
        /// <see cref="FfmpegSettingItem.Registry"/>, чтобы значения по умолчанию,
        /// описания и типы всегда совпадали.
        /// </summary>
        public static Dictionary<string, string> DefaultSettings { get; } =
            FfmpegSettingItem.Registry.ToDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value.DefaultValue,
                StringComparer.OrdinalIgnoreCase);


        public static List<FfmpegSettingItem> LoadAllSettings(bool forceReload = false)
        {
            if (_cachedSettings != null && !forceReload)
            {
                return _cachedSettings.Values.ToList();
            }

            _cachedSettings = new Dictionary<string, FfmpegSettingItem>();

            // Загружаем стандартные настройки
            foreach (var kvp in DefaultSettings)
            {
                var settingKey = SettingsPrefix + kvp.Key;
                var dbSetting = SettingsTable.GetSetting(settingKey, kvp.Value);
                
                var settingItem = new FfmpegSettingItem(
                    key: kvp.Key,
                    value: dbSetting?.settingValue ?? kvp.Value,
                    description: FfmpegSettingItem.GetDefaultDescription(kvp.Key),
                    category: FfmpegSettingItem.GetDefaultCategory(kvp.Key),
                    isCustom: false
                );
                
                _cachedSettings[kvp.Key] = settingItem;
            }

            // Загружаем пользовательские настройки
            LoadCustomSettings();

            return _cachedSettings.Values.ToList();
        }

        private static void LoadCustomSettings()
        {
            try
            {
                var allSettings = DatabaseHandler.getConnect().Query<SettingsTable>("SELECT * FROM SettingsTable WHERE settingName LIKE 'ffmpeg_custom_%'");

                foreach (var setting in allSettings)
                {
                    var key = setting.settingName.Replace(SettingsPrefix + "custom_", "");
                    if (string.IsNullOrWhiteSpace(key))
                        continue;

                    if (!_cachedSettings.ContainsKey(key))
                    {
                        var settingItem = new FfmpegSettingItem(
                            key: key,
                            value: setting.settingValue,
                            description: FfmpegSettingItem.GetDefaultDescription(key),
                            category: FfmpegSettingItem.GetDefaultCategory(key),
                            isCustom: true
                        );

                        _cachedSettings[key] = settingItem;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FfmpegSettingsManager] Error loading custom settings: {ex.Message}");
            }
        }

        public static void SaveSetting(FfmpegSettingItem setting)
        {
            if (setting == null || string.IsNullOrWhiteSpace(setting.Key))
                return;

            var settingKey = setting.IsCustom 
                ? SettingsPrefix + "custom_" + setting.Key
                : SettingsPrefix + setting.Key;

            SettingsTable.SetSetting(settingKey, setting.Value);
            
            // Обновляем кэш
            if (_cachedSettings != null)
            {
                _cachedSettings[setting.Key] = setting;
            }
        }

        public static void SaveAllSettings(IEnumerable<FfmpegSettingItem> settings)
        {
            foreach (var setting in settings)
            {
                SaveSetting(setting);
            }
        }

        public static void DeleteSetting(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return;

            // Проверяем, является ли настройка стандартной
            if (DefaultSettings.ContainsKey(key))
            {
                // Для стандартных настроек просто сбрасываем к значению по умолчанию
                var settingKey = SettingsPrefix + key;
                SettingsTable.SetSetting(settingKey, DefaultSettings[key]);
                
                if (_cachedSettings != null && _cachedSettings.ContainsKey(key))
                {
                    _cachedSettings[key].Value = DefaultSettings[key];
                }
            }
            else
            {
                // Для пользовательских настроек удаляем из БД
                var settingKey = SettingsPrefix + "custom_" + key;
                SettingsTable.RemoveSetting(settingKey);
                
                if (_cachedSettings != null)
                {
                    _cachedSettings.Remove(key);
                }
            }
        }

        public static void ResetToDefaults()
        {
            // Удаляем все настройки FFMPEG из БД
            try
            {
                DatabaseHandler.getConnect().Query<SettingsTable>("DELETE FROM SettingsTable WHERE settingName LIKE 'ffmpeg_%'");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FfmpegSettingsManager] Error resetting settings: {ex.Message}");
            }

            // Сбрасываем кэш
            _cachedSettings = null;
            
            // Загружаем стандартные значения (они автоматически создадутся в БД при следующей загрузке)
            LoadAllSettings(true);
        }

        public static Dictionary<string, string> GetSettingsDictionary()
        {
            var settings = LoadAllSettings();

            // Используем регистронезависимый словарь и защищаемся от возможных
            // дубликатов ключей (стандартная + пользовательская настройка).
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var setting in settings)
            {
                if (!string.IsNullOrWhiteSpace(setting.Key))
                {
                    result[setting.Key] = setting.Value;
                }
            }

            return result;
        }

        public static FfmpegSettingItem GetSetting(string key)
        {
            if (_cachedSettings == null)
            {
                LoadAllSettings();
            }

            if (_cachedSettings.TryGetValue(key, out var setting))
            {
                return setting;
            }

            // Если настройка не найдена, создаем новую (для пользовательских)
            if (DefaultSettings.ContainsKey(key))
            {
                var settingItem = new FfmpegSettingItem(
                    key: key,
                    value: DefaultSettings[key],
                    description: FfmpegSettingItem.GetDefaultDescription(key),
                    category: FfmpegSettingItem.GetDefaultCategory(key),
                    isCustom: false
                );
                
                _cachedSettings[key] = settingItem;
                return settingItem;
            }

            return null;
        }

        public static void AddCustomSetting(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key) || DefaultSettings.ContainsKey(key))
                return;

            // Не допускаем добавление настройки с невалидным значением.
            if (!ValidateSettingValue(key, value))
                return;

            var settingItem = new FfmpegSettingItem(
                key: key,
                value: value,
                description: FfmpegSettingItem.GetDefaultDescription(key),
                category: FfmpegSettingItem.GetDefaultCategory(key),
                isCustom: true
            );

            SaveSetting(settingItem);
            
            if (_cachedSettings != null)
            {
                _cachedSettings[key] = settingItem;
            }
        }

        public static List<FfmpegSettingItem> GetSettingsByCategory(string category)
        {
            var settings = LoadAllSettings();
            return settings.Where(s => s.Category == category).ToList();
        }

        public static List<string> GetCategories()
        {
            var settings = LoadAllSettings();
            return settings.Select(s => s.Category).Distinct().ToList();
        }

        /// <summary>
        /// Валидирует значение настройки с учетом ее типа.
        /// Тип берется из <see cref="FfmpegSettingItem.Registry"/> для стандартных
        /// настроек; для пользовательских применяется строковый тип.
        /// </summary>
        public static bool ValidateSettingValue(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key))
                return false;

            var type = FfmpegSettingItem.GetTypeForKey(key);
            return FfmpegSettingItem.ValidateValue(type, value);
        }

        /// <summary>
        /// Экспортирует все настройки FFMPEG в текстовый формат "key=value"
        /// (по одной настройке на строку) для копирования в буфер обмена.
        /// </summary>
        public static string ExportToText(IEnumerable<FfmpegSettingItem> settings)
        {
            if (settings == null)
                return string.Empty;

            return string.Join(Environment.NewLine,
                settings
                    .Where(s => s != null && !string.IsNullOrWhiteSpace(s.Key))
                    .OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(s => $"{s.Key}={s.Value}"));
        }

        /// <summary>
        /// Разбирает текст формата "key=value" (по одной настройке на строку)
        /// в набор валидных настроек. Строки, начинающиеся с '#' и пустые строки,
        /// игнорируются. Некорректные строки и значения попадают в
        /// <see cref="ImportResult.Errors"/> и не применяются.
        /// </summary>
        public static ImportResult ParseFromText(string text)
        {
            var result = new ImportResult();

            if (string.IsNullOrWhiteSpace(text))
                return result;

            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;

                var separatorIndex = line.IndexOf('=');
                if (separatorIndex <= 0)
                {
                    result.Errors.Add($"Строка без разделителя '=': \"{line}\"");
                    continue;
                }

                var key = line.Substring(0, separatorIndex).Trim();
                var value = line.Substring(separatorIndex + 1).Trim();

                if (key.Length == 0)
                {
                    result.Errors.Add($"Пустой ключ в строке: \"{line}\"");
                    continue;
                }

                if (!seen.Add(key))
                {
                    result.Errors.Add($"Дублирующийся ключ: '{key}'");
                    continue;
                }

                if (!ValidateSettingValue(key, value))
                {
                    var type = FfmpegSettingItem.GetTypeForKey(key);
                    result.Errors.Add($"Некорректное значение для '{key}': \"{value}\" (ожидается: {FfmpegSettingItem.GetTypeDisplayName(type)})");
                    continue;
                }

                result.Settings.Add(new FfmpegSettingItem(
                    key: key,
                    value: value,
                    description: FfmpegSettingItem.GetDefaultDescription(key),
                    category: FfmpegSettingItem.GetDefaultCategory(key),
                    isCustom: !DefaultSettings.ContainsKey(key)));
            }

            return result;
        }

        /// <summary>
        /// Применяет разобранные из буфера обмена настройки: обновляет существующие
        /// (стандартные) и добавляет/обновляет пользовательские, затем сохраняет их в БД.
        /// Возвращает количество примененных настроек.
        /// </summary>
        public static int ApplyImportedSettings(IEnumerable<FfmpegSettingItem> imported)
        {
            if (imported == null)
                return 0;

            int applied = 0;

            foreach (var setting in imported)
            {
                if (setting == null || string.IsNullOrWhiteSpace(setting.Key))
                    continue;

                if (DefaultSettings.ContainsKey(setting.Key))
                {
                    // Стандартная настройка — обновляем значение.
                    setting.IsCustom = false;
                    setting.Category = FfmpegSettingItem.GetDefaultCategory(setting.Key);
                    setting.Description = FfmpegSettingItem.GetDefaultDescription(setting.Key);
                }
                else
                {
                    // Пользовательская настройка.
                    setting.IsCustom = true;
                    setting.Category = FfmpegSettingItem.GetDefaultCategory(setting.Key);
                    setting.Description = FfmpegSettingItem.GetDefaultDescription(setting.Key);
                }

                SaveSetting(setting);
                applied++;
            }

            return applied;
        }

        /// <summary>
        /// Версия миграции настроек производительности FFMPEG. Увеличивайте при
        /// изменении дефолтов буфера/сетевых флагов, чтобы у существующих
        /// пользователей старые «медленные» значения перезаписались новыми.
        /// </summary>
        private const int PerformanceMigrationVersion = 2;
        private const string PerformanceMigrationKey = "ffmpeg_perfMigrationVersion";

        /// <summary>
        /// Устаревшие (медленные) значения по умолчанию, которые нужно заменить.
        /// Если у пользователя сохранено ровно такое значение — значит он его не
        /// менял вручную, и его можно безопасно обновить до нового дефолта.
        /// </summary>
        private static readonly Dictionary<string, string> LegacySlowDefaults =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["probesize"] = "524288",
                ["analyzeduration"] = "500000",
                ["buffer_size"] = "1024000",
                ["max_buffer_size"] = "4194304",
                ["avioflags"] = "direct",
                ["fflags"] = "+nobuffer+fastseek",
            };

        /// <summary>
        /// Разовая миграция настроек FFMPEG на быстрые значения по умолчанию.
        /// Существующие пользователи имели в БД старые дефолты (probesize=524288 и
        /// т.п.), которые перекрывали новые и вызывали долгий старт воспроизведения.
        /// </summary>
        public static void ApplyPerformanceMigration()
        {
            try
            {
                var current = SettingsTable.GetSetting(PerformanceMigrationKey);
                int currentVersion = 0;
                if (current != null && int.TryParse(current.settingValue, out var parsed))
                    currentVersion = parsed;

                if (currentVersion >= PerformanceMigrationVersion)
                    return;

                foreach (var kvp in LegacySlowDefaults)
                {
                    var settingKey = SettingsPrefix + kvp.Key;
                    var saved = SettingsTable.GetSetting(settingKey);

                    // Обновляем только если значение равно старому дефолту
                    // (пользователь его не менял вручную).
                    if (saved != null &&
                        string.Equals(saved.settingValue, kvp.Value, StringComparison.OrdinalIgnoreCase) &&
                        DefaultSettings.TryGetValue(kvp.Key, out var newDefault))
                    {
                        SettingsTable.SetSetting(settingKey, newDefault);
                        System.Diagnostics.Debug.WriteLine(
                            $"[FfmpegSettingsManager] Migrated {kvp.Key}: '{kvp.Value}' -> '{newDefault}'");
                    }
                }

                SettingsTable.SetSetting(PerformanceMigrationKey, PerformanceMigrationVersion.ToString());
                _cachedSettings = null; // сбросить кэш, чтобы подхватились новые значения
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FfmpegSettingsManager] Migration error: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Результат разбора настроек из текста: валидные настройки и список ошибок.
    /// </summary>
    public sealed class ImportResult
    {
        public List<FfmpegSettingItem> Settings { get; } = new List<FfmpegSettingItem>();
        public List<string> Errors { get; } = new List<string>();

        public bool HasErrors => Errors.Count > 0;
        public bool HasSettings => Settings.Count > 0;
    }
}
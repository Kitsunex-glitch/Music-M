using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using VK_UI3.EditCreator.Models;
using VK_UI3.Helpers;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Сохраняет и загружает именованные пресеты настроек эдита в JSON
    /// (%APPDATA%\MusicMMKZ\edit-presets.json).
    /// </summary>
    public static class SettingsPresetStore
    {
        private const string FileName = "edit-presets.json";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
        };

        public static string FilePath => AppDataPaths.GetFile(FileName);

        public static List<SettingsPreset> Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return new List<SettingsPreset>();

                var json = File.ReadAllText(FilePath);
                var presets = JsonSerializer.Deserialize<List<SettingsPreset>>(json, JsonOptions);
                return presets ?? new List<SettingsPreset>();
            }
            catch
            {
                return new List<SettingsPreset>();
            }
        }

        public static void Save(IEnumerable<SettingsPreset> presets)
        {
            try
            {
                var json = JsonSerializer.Serialize(presets, JsonOptions);
                File.WriteAllText(FilePath, json);
            }
            catch
            {
                // ignore
            }
        }
    }
}

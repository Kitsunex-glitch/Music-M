using System;
using System.Collections.Generic;

namespace MusicM.GameBarWidget
{
    /// <summary>
    /// Идентификаторы кнопок управления, видимость которых пользователь может
    /// включать/выключать по отдельности.
    /// </summary>
    internal enum WidgetButton
    {
        /// <summary>Кнопка беззвучного режима (иконка у слайдера громкости).</summary>
        Mute,

        Previous,
        PlayPause,
        Next,
        PlaybackMode,
        Stop,

        /// <summary>Полоса перемотки (слайдер позиции).</summary>
        PositionSlider,

        /// <summary>Полоса громкости (слайдер громкости).</summary>
        VolumeSlider
    }

    /// <summary>
    /// Настройки виджета Game Bar: какие кнопки показывать. Сохраняются в
    /// LocalSettings пакета виджета (доступно из AppContainer, переживает перезапуск).
    ///
    /// Хранение: один ключ "ButtonVisibility" со строкой вида "Mute=1;Next=0;..."
    /// — чтобы не плодить ключи и не упираться в лимиты LocalSettings.
    /// </summary>
    internal static class WidgetSettings
    {
        private const string VisibilityKey = "ButtonVisibility";

        private static readonly Dictionary<WidgetButton, bool> _visibility = Load();

        /// <summary>Показывать ли кнопку (по умолчанию — да).</summary>
        public static bool IsVisible(WidgetButton button)
        {
            return !_visibility.TryGetValue(button, out var visible) || visible;
        }

        /// <summary>Устанавливает видимость кнопки и сохраняет настройки.</summary>
        public static void SetVisible(WidgetButton button, bool visible)
        {
            _visibility[button] = visible;
            Save();
        }

        private static Dictionary<WidgetButton, bool> Load()
        {
            var result = new Dictionary<WidgetButton, bool>();
            try
            {
                var container = Windows.Storage.ApplicationData.Current.LocalSettings;
                if (container.Values.TryGetValue(VisibilityKey, out var raw) &&
                    raw is string text && !string.IsNullOrWhiteSpace(text))
                {
                    foreach (var pair in text.Split(';'))
                    {
                        var parts = pair.Split('=');
                        if (parts.Length != 2)
                            continue;

                        if (Enum.TryParse(parts[0], out WidgetButton button) &&
                            bool.TryParse(parts[1], out var visible))
                        {
                            result[button] = visible;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                WidgetLog.Info("WidgetSettings.Load error: " + ex.Message);
            }

            return result;
        }

        private static void Save()
        {
            try
            {
                var parts = new List<string>();
                foreach (WidgetButton button in Enum.GetValues(typeof(WidgetButton)))
                {
                    parts.Add($"{button}={(IsVisible(button) ? "true" : "false")}");
                }

                Windows.Storage.ApplicationData.Current.LocalSettings.Values[VisibilityKey] =
                    string.Join(";", parts);
            }
            catch (Exception ex)
            {
                WidgetLog.Info("WidgetSettings.Save error: " + ex.Message);
            }
        }
    }
}

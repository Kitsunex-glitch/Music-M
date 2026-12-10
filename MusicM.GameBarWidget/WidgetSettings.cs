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
        /// <summary>Обложка трека (картинка слева).</summary>
        Cover,

        /// <summary>Блок текста: название трека + исполнитель.</summary>
        TrackInfo,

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

        /// <summary>
        /// Блокировка доступа к словарю видимости. Окна виджета (MainPage) и
        /// настроек (SettingsPage) живут в РАЗНЫХ UI-потоках, поэтому чтение
        /// (IsVisible из MainPage) и запись (SetVisible из SettingsPage) реально
        /// могут пересечься. Monitor реентрантен — Save() внутри lock безопасен.
        /// </summary>
        private static readonly object _sync = new object();

        private static readonly Dictionary<WidgetButton, bool> _visibility = Load();

        /// <summary>
        /// Уведомление об изменении настроек. Окно настроек и MainPage живут в одном
        /// процессе, поэтому достаточно статического события: когда пользователь
        /// переключает чекбокс в отдельном окне настроек Game Bar, главный виджет
        /// сразу применяет изменения (не дожидаясь сворачивания/разворачивания).
        /// </summary>
        public static event Action Changed;

        /// <summary>Показывать ли кнопку (по умолчанию — да).</summary>
        public static bool IsVisible(WidgetButton button)
        {
            lock (_sync)
            {
                return !_visibility.TryGetValue(button, out var visible) || visible;
            }
        }

        /// <summary>Устанавливает видимость кнопки и сохраняет настройки.</summary>
        public static void SetVisible(WidgetButton button, bool visible)
        {
            lock (_sync)
            {
                _visibility[button] = visible;
                Save();
            }

            // Событие поднимаем ВНЕ блокировки: обработчик (MainPage) может
            // обращаться к IsVisible — это допустимо, но не должно расширять
            // критическую секцию и рисковать дедлоком при подписке.
            Changed?.Invoke();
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

        /// <summary>
        /// Сохраняет настройки. Вызывается только под lock(_sync) (из SetVisible),
        /// поэтому здесь обращаемся к словарю напрямую, без повторного lock.
        /// </summary>
        private static void Save()
        {
            try
            {
                var parts = new List<string>();
                foreach (WidgetButton button in Enum.GetValues(typeof(WidgetButton)))
                {
                    bool visible = !_visibility.TryGetValue(button, out var v) || v;
                    parts.Add($"{button}={(visible ? "true" : "false")}");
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

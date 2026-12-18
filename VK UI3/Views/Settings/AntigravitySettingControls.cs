using System;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using VK_UI3.DB;

namespace VK_UI3.Views.Settings
{
    /// <summary>
    /// Базовый чекбокс-настройка Antigravity, сохраняющая значение в SettingsTable
    /// под указанным ключом ("1"/"0").
    /// </summary>
    public abstract class AntigravityToggleSettingBase : CheckBox
    {
        private bool _isLoaded;
        private readonly string _key;
        private readonly bool _defaultOn;

        protected AntigravityToggleSettingBase(string key, bool defaultOn, string content, string help)
        {
            _key = key;
            _defaultOn = defaultOn;
            Content = content;

            Style = Application.Current.Resources["DefaultCheckBoxStyle"] as Style;

            AutomationProperties.SetName(this, content);
            AutomationProperties.SetHelpText(this, help);

            Checked += OnCheckedInternal;
            Unchecked += OnUncheckedInternal;
            Loaded += OnLoadedInternal;
        }

        private void OnLoadedInternal(object sender, RoutedEventArgs e)
        {
            var setting = SettingsTable.GetSetting(_key);
            IsChecked = setting != null ? setting.settingValue.Equals("1") : _defaultOn;
            _isLoaded = true;
        }

        private void OnCheckedInternal(object sender, RoutedEventArgs e)
        {
            SettingsTable.SetSetting(_key, "1");
            if (_isLoaded) OnValueChanged(true);
        }

        private void OnUncheckedInternal(object sender, RoutedEventArgs e)
        {
            SettingsTable.SetSetting(_key, "0");
            if (_isLoaded) OnValueChanged(false);
        }

        /// <summary>Вызывается при изменении значения (кроме начальной загрузки).</summary>
        protected virtual void OnValueChanged(bool value) { }
    }

    /// <summary>Базовый слайдер-настройка Antigravity (значение как целое в SettingsTable).</summary>
    public abstract class AntigravitySliderSettingBase : Slider
    {
        private bool _isLoaded;
        private readonly string _key;
        private readonly int _default;

        protected AntigravitySliderSettingBase(string key, int @default, double min, double max, double step, string help)
        {
            _key = key;
            _default = @default;
            Minimum = min;
            Maximum = max;
            StepFrequency = step;

            AutomationProperties.SetHelpText(this, help);

            ValueChanged += OnValueChangedInternal;
            Loaded += OnLoadedInternal;
        }

        private void OnLoadedInternal(object sender, RoutedEventArgs e)
        {
            var setting = SettingsTable.GetSetting(_key);
            Value = setting != null && int.TryParse(setting.settingValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
                ? v
                : _default;
            _isLoaded = true;
        }

        private void OnValueChangedInternal(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_isLoaded) return;
            int value = (int)Math.Round(e.NewValue);
            SettingsTable.SetSetting(_key, value.ToString(CultureInfo.InvariantCulture));
            OnValueChanged(value);
        }

        /// <summary>Вызывается при изменении значения (кроме начальной загрузки).</summary>
        protected virtual void OnValueChanged(int value) { }
    }

    /// <summary>Базовый комбобокс-настройка Antigravity (значение — индекс как строка).</summary>
    public abstract class AntigravityComboSettingBase : ComboBox
    {
        private bool _isLoaded;
        private readonly string _key;
        private readonly int _default;

        protected AntigravityComboSettingBase(string key, int @default, string[] items, string help)
        {
            _key = key;
            _default = @default;

            foreach (var item in items)
                Items.Add(item);

            AutomationProperties.SetHelpText(this, help);

            SelectionChanged += OnSelectionChangedInternal;
            Loaded += OnLoadedInternal;
        }

        private void OnLoadedInternal(object sender, RoutedEventArgs e)
        {
            var setting = SettingsTable.GetSetting(_key);
            SelectedIndex = setting != null && int.TryParse(setting.settingValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
                ? Math.Clamp(v, 0, Items.Count - 1)
                : _default;
            _isLoaded = true;
        }

        private void OnSelectionChangedInternal(object sender, SelectionChangedEventArgs e)
        {
            if (!_isLoaded) return;
            SettingsTable.SetSetting(_key, SelectedIndex.ToString(CultureInfo.InvariantCulture));
            OnValueChanged(SelectedIndex);
        }

        /// <summary>Вызывается при изменении значения (кроме начальной загрузки).</summary>
        protected virtual void OnValueChanged(int index) { }
    }

    // ---- Конкретные настройки ----

    public sealed class AntigravityEnabledSetting : AntigravityToggleSettingBase
    {
        public AntigravityEnabledSetting() : base("antigravityEnabled", true,
            "Включить фон Antigravity",
            "Включает или выключает анимированный фон из частиц на полноэкранном плеере")
        { }
    }

    public sealed class AntigravityAudioReactiveSetting : AntigravityToggleSettingBase
    {
        public AntigravityAudioReactiveSetting() : base("antigravityAudioReactive", true,
            "Реакция на музыку",
            "Частицы двигаются в такт звуку, используя спектр воспроизводимого трека")
        { }
    }

    public sealed class AntigravityLineModeSetting : AntigravityToggleSettingBase
    {
        public AntigravityLineModeSetting() : base("antigravityLineMode", true,
            "Линия-осциллограмма при скрытии элементов",
            "Когда элементы управления скрыты, часть частиц выстраивается в линию, визуализирующую звук")
        { }
    }

    public sealed class AntigravityInteractiveSetting : AntigravityToggleSettingBase
    {
        public AntigravityInteractiveSetting() : base("antigravityInteractive", true,
            "Реакция на курсор",
            "Частицы реагируют на наведение указателя и клик")
        { }
    }

    public sealed class AntigravityParticleCountSetting : AntigravitySliderSettingBase
    {
        public AntigravityParticleCountSetting() : base("antigravityParticleCount", 1200, 0, 5000, 100,
            "Количество частиц фона Antigravity (больше — красивее, но выше нагрузка на GPU/CPU)")
        { }
    }

    public sealed class AntigravityOpacitySetting : AntigravitySliderSettingBase
    {
        public AntigravityOpacitySetting() : base("antigravityOpacity", 60, 10, 100, 5,
            "Прозрачность фона Antigravity (в процентах)")
        { }
    }

    public sealed class AntigravityColorModeSetting : AntigravityComboSettingBase
    {
        public AntigravityColorModeSetting() : base("antigravityColorMode", 0,
            new[] { "Коника (Conic)", "Радиальный (Radial)", "Случайный (Random)" },
            "Режим окрашивания частиц Antigravity")
        { }
    }

    public sealed class AntigravityShapeSetting : AntigravityComboSettingBase
    {
        public AntigravityShapeSetting() : base("antigravityShape", 0,
            new[] { "Капсула", "Сфера", "Куб", "Тетраэдр" },
            "Форма частиц Antigravity")
        { }
    }
}

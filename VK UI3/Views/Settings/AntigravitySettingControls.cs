using System;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using VK_UI3.DB;
using VK_UI3.Visualization.Antigravity;

namespace VK_UI3.Views.Settings
{
    /// <summary>
    /// Базовый чекбокс-настройка Antigravity, сохраняющая значение в SettingsTable
    /// под указанным ключом ("1"/"0").
    /// </summary>
    public abstract class AntigravityToggleSettingBase : CheckBox
    {
        private bool _isLoaded;
        private bool _isLoading;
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
            _isLoading = true;
            var setting = SettingsTable.GetSetting(_key);
            IsChecked = setting != null ? setting.settingValue.Equals("1") : _defaultOn;
            _isLoading = false;
            _isLoaded = true;
        }

        private void OnCheckedInternal(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsTable.SetSetting(_key, "1");
            if (_isLoaded)
            {
                OnValueChanged(true);
                AntigravitySettingsStore.NotifyChanged();
            }
        }

        private void OnUncheckedInternal(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsTable.SetSetting(_key, "0");
            if (_isLoaded)
            {
                OnValueChanged(false);
                AntigravitySettingsStore.NotifyChanged();
            }
        }

        /// <summary>Вызывается при изменении значения (кроме начальной загрузки).</summary>
        protected virtual void OnValueChanged(bool value) { }
    }

    /// <summary>Базовый слайдер-настройка Antigravity (значение как целое в SettingsTable).</summary>
    public abstract class AntigravitySliderSettingBase : Slider
    {
        private bool _isLoaded;
        private bool _isLoading;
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
            _isLoading = true;
            var setting = SettingsTable.GetSetting(_key);
            Value = setting != null && int.TryParse(setting.settingValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
                ? v
                : _default;
            _isLoading = false;
            _isLoaded = true;
        }

        private void OnValueChangedInternal(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_isLoading || !_isLoaded) return;
            int value = (int)Math.Round(e.NewValue);
            SettingsTable.SetSetting(_key, value.ToString(CultureInfo.InvariantCulture));
            OnValueChanged(value);
            AntigravitySettingsStore.NotifyChanged();
        }

        /// <summary>Вызывается при изменении значения (кроме начальной загрузки).</summary>
        protected virtual void OnValueChanged(int value) { }
    }

    /// <summary>Базовый комбобокс-настройка Antigravity (значение — индекс как строка).</summary>
    public abstract class AntigravityComboSettingBase : ComboBox
    {
        private bool _isLoaded;
        private bool _isLoading;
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
            _isLoading = true;
            var setting = SettingsTable.GetSetting(_key);
            SelectedIndex = setting != null && int.TryParse(setting.settingValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
                ? Math.Clamp(v, 0, Items.Count - 1)
                : _default;
            _isLoading = false;
            _isLoaded = true;
        }

        private void OnSelectionChangedInternal(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading || !_isLoaded) return;
            SettingsTable.SetSetting(_key, SelectedIndex.ToString(CultureInfo.InvariantCulture));
            OnValueChanged(SelectedIndex);
            AntigravitySettingsStore.NotifyChanged();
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

    public sealed class AntigravityClickBurstSetting : AntigravityToggleSettingBase
    {
        public AntigravityClickBurstSetting() : base("antigravityClickBurst", true,
            "Взрыв частиц по клику",
            "При клике по фону частицы разлетаются от курсора")
        { }
    }

    public sealed class AntigravityAutoAnimateSetting : AntigravityToggleSettingBase
    {
        public AntigravityAutoAnimateSetting() : base("antigravityAutoAnimate", true,
            "Автоанимация без курсора",
            "Когда курсор не двигается, «магнит» частиц плавно перемещается сам")
        { }
    }

    public sealed class AntigravityMagnetRadiusSetting : AntigravitySliderSettingBase
    {
        public AntigravityMagnetRadiusSetting() : base("antigravityMagnetRadius", 170, 50, 400, 10,
            "Радиус притяжения частиц к курсору (в пикселях)")
        { }
    }

    public sealed class AntigravityRingRadiusSetting : AntigravitySliderSettingBase
    {
        public AntigravityRingRadiusSetting() : base("antigravityRingRadius", 120, 20, 300, 10,
            "Радиус кольца, в которое выстраиваются частицы вокруг курсора")
        { }
    }

    public sealed class AntigravityWaveSpeedSetting : AntigravitySliderSettingBase
    {
        public AntigravityWaveSpeedSetting() : base("antigravityWaveSpeed", 40, 0, 200, 5,
            "Скорость волны по кольцу частиц (в процентах)")
        { }
    }

    public sealed class AntigravityWaveAmplitudeSetting : AntigravitySliderSettingBase
    {
        public AntigravityWaveAmplitudeSetting() : base("antigravityWaveAmplitude", 100, 0, 300, 10,
            "Амплитуда волны по кольцу частиц (в процентах)")
        { }
    }

    public sealed class AntigravityWaveCountSetting : AntigravitySliderSettingBase
    {
        public AntigravityWaveCountSetting() : base("antigravityWaveCount", 3, 1, 10, 1,
            "Число волн по кольцу частиц")
        { }
    }

    public sealed class AntigravityParticleSizeSetting : AntigravitySliderSettingBase
    {
        public AntigravityParticleSizeSetting() : base("antigravityParticleSize", 90, 20, 300, 5,
            "Размер частиц Antigravity (в процентах)")
        { }
    }

    public sealed class AntigravityColorSpeedSetting : AntigravitySliderSettingBase
    {
        public AntigravityColorSpeedSetting() : base("antigravityColorSpeed", 5, 0, 100, 1,
            "Скорость смены цвета частиц (в процентах)")
        { }
    }

    public sealed class AntigravityRotationSpeedSetting : AntigravitySliderSettingBase
    {
        public AntigravityRotationSpeedSetting() : base("antigravityRotationSpeed", 0, -100, 100, 5,
            "Скорость вращения кольца частиц (в процентах, может быть отрицательной)")
        { }
    }

    public sealed class AntigravityDepthFactorSetting : AntigravitySliderSettingBase
    {
        public AntigravityDepthFactorSetting() : base("antigravityDepthFactor", 100, 0, 200, 10,
            "Глубина сцены: разброс размера и яркости частиц (в процентах)")
        { }
    }

    public sealed class AntigravityPulseSpeedSetting : AntigravitySliderSettingBase
    {
        public AntigravityPulseSpeedSetting() : base("antigravityPulseSpeed", 300, 0, 1000, 10,
            "Скорость пульсации частиц (в процентах)")
        { }
    }

    public sealed class AntigravityFieldStrengthSetting : AntigravitySliderSettingBase
    {
        public AntigravityFieldStrengthSetting() : base("antigravityFieldStrength", 10, 1, 50, 1,
            "Сила поля: насколько частицы разбросаны по кольцу")
        { }
    }

    public sealed class AntigravityAmbientSetting : AntigravitySliderSettingBase
    {
        public AntigravityAmbientSetting() : base("antigravityAmbient", 25, 0, 100, 5,
            "Базовая яркость частиц вне «магнита» (в процентах)")
        { }
    }

    public sealed class AntigravityVarianceSetting : AntigravitySliderSettingBase
    {
        public AntigravityVarianceSetting() : base("antigravityVariance", 100, 0, 100, 5,
            "Разброс пульсации частиц (в процентах)")
        { }
    }

    public sealed class AntigravityLerpSpeedSetting : AntigravitySliderSettingBase
    {
        public AntigravityLerpSpeedSetting() : base("antigravityLerpSpeed", 5, 1, 100, 1,
            "Скорость отклика частиц на движение курсора (в процентах)")
        { }
    }
}

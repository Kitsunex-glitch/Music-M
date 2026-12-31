using System;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>
    /// Привязывает элементы управления (Slider, ToggleSwitch, ComboBox, ColorPicker, TextBox)
    /// к свойствам объекта настроек через рефлексию. Убирает повторяющиеся обработчики.
    /// </summary>
    public sealed class SettingsBinder
    {
        private readonly FrameworkElement _root;
        private readonly object _settings;
        private readonly Action _onChanged;
        private bool _initializing;

        public SettingsBinder(FrameworkElement root, object settings, Action onChanged = null)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _onChanged = onChanged;
        }

        private PropertyInfo GetProperty(string propertyName)
        {
            return _settings.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
        }

        private T Find<T>(string name) where T : FrameworkElement
        {
            return _root.FindName(name) as T;
        }

        /// <summary>Привязывает Slider к числовому свойству (int/double/float).</summary>
        public void BindSlider(string sliderName, string propertyName, string labelName = null, string labelFormat = null, double scale = 1.0)
        {
            var slider = Find<Slider>(sliderName);
            var prop = GetProperty(propertyName);
            if (slider == null || prop == null)
                return;

            _initializing = true;
            try
            {
                slider.Value = Convert.ToDouble(prop.GetValue(_settings)) * scale;
            }
            finally
            {
                _initializing = false;
            }

            slider.ValueChanged += (s, e) =>
            {
                if (_initializing) return;

                double value = e.NewValue / scale;
                if (prop.PropertyType == typeof(int)) prop.SetValue(_settings, (int)value);
                else if (prop.PropertyType == typeof(double)) prop.SetValue(_settings, value);
                else if (prop.PropertyType == typeof(float)) prop.SetValue(_settings, (float)value);

                if (labelName != null && labelFormat != null)
                {
                    var label = Find<TextBlock>(labelName);
                    if (label != null)
                        label.Text = string.Format(labelFormat, e.NewValue);
                }

                _onChanged?.Invoke();
            };
        }

        /// <summary>Привязывает ToggleSwitch к bool-свойству.</summary>
        public void BindToggle(string toggleName, string propertyName)
        {
            var toggle = Find<ToggleSwitch>(toggleName);
            var prop = GetProperty(propertyName);
            if (toggle == null || prop == null)
                return;

            _initializing = true;
            try
            {
                toggle.IsOn = (bool)prop.GetValue(_settings);
            }
            finally
            {
                _initializing = false;
            }

            toggle.Toggled += (s, e) =>
            {
                if (_initializing) return;
                prop.SetValue(_settings, toggle.IsOn);
                _onChanged?.Invoke();
            };
        }

        /// <summary>Привязывает ComboBox к enum-свойству.</summary>
        public void BindCombo<TEnum>(string comboName, string propertyName) where TEnum : struct, Enum
        {
            var combo = Find<ComboBox>(comboName);
            var prop = GetProperty(propertyName);
            if (combo == null || prop == null)
                return;

            _initializing = true;
            try
            {
                combo.ItemsSource = Enum.GetValues(typeof(TEnum));
                combo.SelectedItem = prop.GetValue(_settings);
            }
            finally
            {
                _initializing = false;
            }

            combo.SelectionChanged += (s, e) =>
            {
                if (_initializing) return;
                if (combo.SelectedItem is TEnum value)
                {
                    prop.SetValue(_settings, value);
                    _onChanged?.Invoke();
                }
            };
        }

        /// <summary>Привязывает ColorPicker к Color-свойству.</summary>
        public void BindColor(string pickerName, string propertyName)
        {
            var picker = Find<ColorPicker>(pickerName);
            var prop = GetProperty(propertyName);
            if (picker == null || prop == null)
                return;

            _initializing = true;
            try
            {
                picker.Color = (Color)prop.GetValue(_settings);
            }
            finally
            {
                _initializing = false;
            }

            picker.ColorChanged += (s, e) =>
            {
                if (_initializing) return;
                prop.SetValue(_settings, e.NewColor);
                _onChanged?.Invoke();
            };
        }

        /// <summary>Привязывает TextBox к string-свойству.</summary>
        public void BindText(string boxName, string propertyName)
        {
            var box = Find<TextBox>(boxName);
            var prop = GetProperty(propertyName);
            if (box == null || prop == null)
                return;

            _initializing = true;
            try
            {
                box.Text = (string)prop.GetValue(_settings) ?? string.Empty;
            }
            finally
            {
                _initializing = false;
            }

            box.TextChanged += (s, e) =>
            {
                if (_initializing) return;
                prop.SetValue(_settings, box.Text);
                _onChanged?.Invoke();
            };
        }
    }
}

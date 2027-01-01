using System;
using System.Collections.Generic;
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
        private object _settings;
        private readonly Action _onChanged;
        private readonly List<Action> _refreshers = new();
        private bool _initializing;

        public SettingsBinder(FrameworkElement root, object settings, Action onChanged = null)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _onChanged = onChanged;
        }

        /// <summary>Текущий объект настроек, к которому привязаны элементы управления.</summary>
        public object Settings => _settings;

        /// <summary>
        /// Перепривязывает элементы управления к другому объекту настроек
        /// (например, при выборе другого слоя в списке слоёв).
        /// </summary>
        public void Rebind(object settings)
        {
            if (settings == null)
                return;

            _settings = settings;
            Refresh();
        }

        private PropertyInfo GetProperty(string propertyName)
        {
            return _settings?.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
        }

        private T Find<T>(string name) where T : FrameworkElement
        {
            return _root.FindName(name) as T;
        }

        /// <summary>Перечитывает значения из модели в элементы управления (без срабатывания обработчиков).</summary>
        public void Refresh()
        {
            foreach (var refresher in _refreshers)
                refresher();
        }

        /// <summary>Привязывает Slider к числовому свойству (int/double/float).</summary>
        public void BindSlider(string sliderName, string propertyName, string labelName = null, string labelFormat = null, double scale = 1.0)
        {
            var slider = Find<Slider>(sliderName);
            var prop = GetProperty(propertyName);
            if (slider == null || prop == null)
                return;

            // Поле для ручного ввода значения (без ограничения min/max слайдера).
            var numberBox = new NumberBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
                SmallChange = 1,
                LargeChange = 10,
                Margin = new Thickness(0, 4, 0, 0),
            };

            if (slider.Parent is Panel parentPanel)
                parentPanel.Children.Add(numberBox);

            void Refresh()
            {
                _initializing = true;
                try
                {
                    var current = GetProperty(propertyName);
                    if (current == null)
                        return;

                    double value = Convert.ToDouble(current.GetValue(_settings)) * scale;
                    slider.Value = value;
                    numberBox.Value = value;
                    if (labelName != null && labelFormat != null)
                    {
                        var label = Find<TextBlock>(labelName);
                        if (label != null)
                            label.Text = string.Format(labelFormat, value);
                    }
                }
                finally
                {
                    _initializing = false;
                }
            }

            Refresh();
            _refreshers.Add(Refresh);

            slider.ValueChanged += (s, e) =>
            {
                if (_initializing) return;

                var current = GetProperty(propertyName);
                if (current == null) return;

                double value = e.NewValue / scale;
                if (current.PropertyType == typeof(int)) current.SetValue(_settings, (int)value);
                else if (current.PropertyType == typeof(double)) current.SetValue(_settings, value);
                else if (current.PropertyType == typeof(float)) current.SetValue(_settings, (float)value);

                _initializing = true;
                try { numberBox.Value = e.NewValue; } finally { _initializing = false; }

                if (labelName != null && labelFormat != null)
                {
                    var label = Find<TextBlock>(labelName);
                    if (label != null)
                        label.Text = string.Format(labelFormat, e.NewValue);
                }

                _onChanged?.Invoke();
            };

            numberBox.ValueChanged += (s, e) =>
            {
                if (_initializing) return;
                if (double.IsNaN(e.NewValue)) return;

                var current = GetProperty(propertyName);
                if (current == null) return;

                double value = e.NewValue / scale;
                if (current.PropertyType == typeof(int)) current.SetValue(_settings, (int)Math.Round(value));
                else if (current.PropertyType == typeof(double)) current.SetValue(_settings, value);
                else if (current.PropertyType == typeof(float)) current.SetValue(_settings, (float)value);

                // Слайдер ограничит значение своим диапазоном, но модель сохранит введённое.
                _initializing = true;
                try { slider.Value = e.NewValue; } finally { _initializing = false; }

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

            void Refresh()
            {
                _initializing = true;
                try
                {
                    var current = GetProperty(propertyName);
                    if (current == null)
                        return;

                    toggle.IsOn = (bool)current.GetValue(_settings);
                }
                finally
                {
                    _initializing = false;
                }
            }

            Refresh();
            _refreshers.Add(Refresh);

            toggle.Toggled += (s, e) =>
            {
                if (_initializing) return;

                var current = GetProperty(propertyName);
                if (current == null) return;

                current.SetValue(_settings, toggle.IsOn);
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

            void Refresh()
            {
                _initializing = true;
                try
                {
                    var current = GetProperty(propertyName);
                    if (current == null)
                        return;

                    combo.ItemsSource = Enum.GetValues(typeof(TEnum));
                    combo.SelectedItem = current.GetValue(_settings);
                }
                finally
                {
                    _initializing = false;
                }
            }

            Refresh();
            _refreshers.Add(Refresh);

            combo.SelectionChanged += (s, e) =>
            {
                if (_initializing) return;
                if (combo.SelectedItem is TEnum value)
                {
                    var current = GetProperty(propertyName);
                    if (current == null) return;

                    current.SetValue(_settings, value);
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

            void Refresh()
            {
                _initializing = true;
                try
                {
                    var current = GetProperty(propertyName);
                    if (current == null)
                        return;

                    picker.Color = (Color)current.GetValue(_settings);
                }
                finally
                {
                    _initializing = false;
                }
            }

            Refresh();
            _refreshers.Add(Refresh);

            picker.ColorChanged += (s, e) =>
            {
                if (_initializing) return;

                var current = GetProperty(propertyName);
                if (current == null) return;

                current.SetValue(_settings, e.NewColor);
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

            void Refresh()
            {
                _initializing = true;
                try
                {
                    var current = GetProperty(propertyName);
                    if (current == null)
                        return;

                    box.Text = (string)current.GetValue(_settings) ?? string.Empty;
                }
                finally
                {
                    _initializing = false;
                }
            }

            Refresh();
            _refreshers.Add(Refresh);

            box.TextChanged += (s, e) =>
            {
                if (_initializing) return;

                var current = GetProperty(propertyName);
                if (current == null) return;

                current.SetValue(_settings, box.Text);
                _onChanged?.Invoke();
            };
        }
    }
}

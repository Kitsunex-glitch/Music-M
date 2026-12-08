using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System;
using System.Globalization;
using System.Threading.Tasks;
using VK_UI3.DB;
using Microsoft.UI.Xaml.Automation;

namespace VK_UI3.Views.Settings
{
    class PhotoCacheSize : Slider
    {
        public PhotoCacheSize()
        {
            // Конструктор не должен бросать исключение: иначе не создастся вся
            // страница настроек. Все рискованные шаги (ресурсы, БД, парсинг) защищены.
            try
            {
                this.Minimum = 50;
                this.Maximum = 10000;
                this.StepFrequency = 10;

                if (Application.Current.Resources.TryGetValue("DefaultSliderStyle", out object style))
                    this.Style = style as Style;

                double val = 100;
                var set = SettingsTable.GetSetting("photoCacheSize");
                if (set == null)
                {
                    SettingsTable.SetSetting("photoCacheSize", "100");
                }
                else if (!double.TryParse(set.settingValue, NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                {
                    // Некорректное значение в БД — откатываемся к значению по умолчанию.
                    val = 100;
                }

                this.Value = val;

                this.ValueChanged += OnValueChanged;

                // Добавляем свойства доступности для экранного диктера
                AutomationProperties.SetName(this, "Размер кеша фотографий");
                AutomationProperties.SetHelpText(this, "Устанавливает размер кеша для хранения фотографий в мегабайтах");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[PhotoCacheSize] Init failed: {ex.Message}");
            }
        }


        private void OnValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            string a = e.NewValue.ToString(CultureInfo.InvariantCulture);
            Task.Run(() =>
            {
                try
                {
                    SettingsTable.SetSetting("photoCacheSize", a);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[PhotoCacheSize] Save failed: {ex.Message}");
                }
            });
        }
    }
}

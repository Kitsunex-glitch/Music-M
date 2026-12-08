using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System.Threading.Tasks;
using VK_UI3.DB;
using Microsoft.UI.Xaml.Automation;

namespace VK_UI3.Views.Settings
{
    class SnowflakesOpacitySetting : Slider
    {
        public SnowflakesOpacitySetting()
        {
            this.Minimum = 5;
            this.Maximum = 100;
            this.StepFrequency = 5;

            this.Style = Application.Current.Resources["DefaultSliderStyle"] as Style;

            int val = 50;
            var set = SettingsTable.GetSetting("snowflakesOpacity");
            if (set == null)
            {
                SettingsTable.SetSetting("snowflakesOpacity", "50");
            }
            else
            {
                val = int.Parse(set.settingValue);
            }

            this.Value = val;

            this.ValueChanged += OnValueChanged;

            // Добавляем свойства доступности для экранного диктера
            AutomationProperties.SetName(this, "Прозрачность снежинок");
            AutomationProperties.SetHelpText(this, "Регулирует прозрачность снежинок от 5 до 100 процентов");
        }

        private void OnValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            string a = ((int)e.NewValue).ToString();
            Task.Run(() =>
            {
                SettingsTable.SetSetting("snowflakesOpacity", a);
            });
            // Прозрачность читается заново при каждом вылете частиц,
            // поэтому достаточно попросить окно обновить режим.
            MainWindow.mainWindow?.RefreshSnow();
        }
    }
}

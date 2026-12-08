using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System.Threading.Tasks;
using VK_UI3.DB;
using Microsoft.UI.Xaml.Automation;

namespace VK_UI3.Views.Settings
{
    class SnowflakesLifetimeSetting : Slider
    {
        public SnowflakesLifetimeSetting()
        {
            this.Minimum = 50;
            this.Maximum = 2000;
            this.StepFrequency = 10;

            this.Style = Application.Current.Resources["DefaultSliderStyle"] as Style;

            int val = 900;
            var set = SettingsTable.GetSetting("snowflakesLifetime");
            if (set == null)
            {
                SettingsTable.SetSetting("snowflakesLifetime", "900");
            }
            else
            {
                val = int.Parse(set.settingValue);
            }

            this.Value = val;

            this.ValueChanged += OnValueChanged;

            // Добавляем свойства доступности для экранного диктера
            AutomationProperties.SetName(this, "Время жизни снежинок");
            AutomationProperties.SetHelpText(this, "Регулирует, как долго снежинки остаются на экране, прежде чем исчезнуть");
        }

        private void OnValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            string a = ((int)e.NewValue).ToString();
            Task.Run(() =>
            {
                SettingsTable.SetSetting("snowflakesLifetime", a);
            });
            // Время жизни читается заново при каждом вылете частиц,
            // поэтому достаточно попросить окно обновить режим.
            MainWindow.mainWindow?.RefreshSnow();
        }
    }
}

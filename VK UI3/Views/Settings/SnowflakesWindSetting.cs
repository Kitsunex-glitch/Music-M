using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VK_UI3.DB;
using Microsoft.UI.Xaml.Automation;

namespace VK_UI3.Views.Settings
{
    public sealed class SnowflakesWindSetting : CheckBox
    {
        public SnowflakesWindSetting()
        {
            this.Content = "Переменчивый ветер";

            this.Checked += SnowflakesWindSetting_Checked;
            this.Unchecked += SnowflakesWindSetting_Unchecked;
            this.Loaded += SnowflakesWindSetting_Loaded;

            // Получение стиля из ресурсов
            Style style = Application.Current.Resources["DefaultCheckBoxStyle"] as Style;

            // Установка стиля
            this.Style = style;

            // Добавляем свойства доступности для экранного диктера
            AutomationProperties.SetName(this, "Переменчивый ветер");
            AutomationProperties.SetHelpText(this, "Включает имитацию меняющегося направления ветра: снежинки будут плавно сносить то в одну, то в другую сторону.");
        }

        private void SnowflakesWindSetting_Loaded(object sender, RoutedEventArgs e)
        {
            this.DispatcherQueue.TryEnqueue(async () =>
            {
                var setting = SettingsTable.GetSetting("snowflakesWindVariability");
                this.IsChecked = setting != null && setting.settingValue.Equals("1");
            });
        }

        private void SnowflakesWindSetting_Unchecked(object sender, RoutedEventArgs e)
        {
            SettingsTable.SetSetting("snowflakesWindVariability", "0");
            MainWindow.mainWindow?.RefreshSnow();
        }

        private void SnowflakesWindSetting_Checked(object sender, RoutedEventArgs e)
        {
            SettingsTable.SetSetting("snowflakesWindVariability", "1");
            MainWindow.mainWindow?.RefreshSnow();
        }
    }
}

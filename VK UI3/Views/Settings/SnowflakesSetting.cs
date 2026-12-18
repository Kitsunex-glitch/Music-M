using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VK_UI3.DB;
using Microsoft.UI.Xaml.Automation;

namespace VK_UI3.Views.Settings
{
    public sealed class SnowflakesSetting : CheckBox
    {
        public SnowflakesSetting()
        {
            this.Content = "Включить снежинки";

            this.Checked += SnowflakesSetting_Checked;
            this.Unchecked += SnowflakesSetting_Unchecked;
            this.Loaded += SnowflakesSetting_Loaded;

            // Получение стиля из ресурсов
            Style style = Application.Current.Resources["DefaultCheckBoxStyle"] as Style;
            
            // Установка стиля
            this.Style = style;
            
            // Добавляем свойства доступности для экранного диктера
            AutomationProperties.SetName(this, "Включить снежинки");
            AutomationProperties.SetHelpText(this, "Включает или выключает анимацию снежинок в приложении");
        }

        private void SnowflakesSetting_Loaded(object sender, RoutedEventArgs e)
        {
            this.DispatcherQueue.TryEnqueue(async () =>
            {
                var setting = SettingsTable.GetSetting("snowflakesEnabled");
                this.IsChecked = setting != null && setting.settingValue.Equals("1");
            });
        }

        private void SnowflakesSetting_Unchecked(object sender, RoutedEventArgs e)
        {
            SettingsTable.SetSetting("snowflakesEnabled", "0");

            // В новогодний период запоминаем, что пользователь вручную выключил
            // снег в текущем сезоне, чтобы он не включался автоматически при
            // следующих запусках. В следующий новогодний период сезон сменится,
            // и снег снова включится автоматически.
            MainWindow.mainWindow?.MarkSnowDismissedForCurrentSeason();

            MainWindow.mainWindow?.StopSnow();
        }

        private void SnowflakesSetting_Checked(object sender, RoutedEventArgs e)
        {
            SettingsTable.SetSetting("snowflakesEnabled", "1");

            // Пользователь включил снег вручную — сбрасываем отметку о том, что
            // он был отключён в текущем новогоднем сезоне.
            MainWindow.mainWindow?.ClearSnowDismissedForCurrentSeason();

            MainWindow.mainWindow?.StartSnow();
        }
    }
}
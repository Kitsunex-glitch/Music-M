using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using VK_UI3.DB;
using VK_UI3.Services;

namespace VK_UI3.Views.Settings
{
    public sealed class SnowflakesColorPresetSetting : ComboBox
    {
        // Значение, означающее «использовать однотонный цвет / радугу».
        private const string NoneLabel = "Однотонный";

        public SnowflakesColorPresetSetting()
        {
            // Первый пункт — без пресета (используется выбранный цвет или радуга).
            this.Items.Add(NoneLabel);

            // Добавляем все доступные пресеты палитр из сервиса.
            foreach (var presetName in ConfettiService.ColorPresets.Keys)
            {
                this.Items.Add(presetName);
            }

            this.Loaded += SnowflakesColorPresetSetting_Loaded;
            this.SelectionChanged += OnSelectionChanged;

            this.Style = Application.Current.Resources["DefaultComboBoxStyle"] as Style;

            // Добавляем свойства доступности для экранного диктера
            AutomationProperties.SetName(this, "Пресет цветов снежинок");
            AutomationProperties.SetHelpText(this, "Выберите готовую палитру цветов для снега: Япония, Зима, Осень и другие. «Однотонный» — использовать выбранный цвет или радугу.");
        }

        private void SnowflakesColorPresetSetting_Loaded(object sender, RoutedEventArgs e)
        {
            this.DispatcherQueue.TryEnqueue(async () =>
            {
                var setting = SettingsTable.GetSetting("snowflakesColorPreset");
                if (setting != null && !string.IsNullOrEmpty(setting.settingValue))
                {
                    int index = this.Items.IndexOf(setting.settingValue);
                    this.SelectedIndex = index >= 0 ? index : 0;
                }
                else
                {
                    SettingsTable.SetSetting("snowflakesColorPreset", string.Empty);
                    this.SelectedIndex = 0;
                }
            });
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (this.SelectedItem is string selected)
            {
                // Для «Однотонный» сохраняем пустую строку — пресет не применяется.
                SettingsTable.SetSetting("snowflakesColorPreset", selected == NoneLabel ? string.Empty : selected);
                MainWindow.mainWindow?.RefreshSnow();
            }
        }
    }
}

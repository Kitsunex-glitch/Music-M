using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using VK_UI3.DB;

namespace VK_UI3.Views.Settings
{
    public sealed class ConfettiShapesSetting : ComboBox
    {
        public ConfettiShapesSetting()
        {
            this.Header = "Формы частиц";
            this.Items.Add("square");
            this.Items.Add("circle");
            this.Items.Add("star");
            this.Items.Add("heart");
            this.Items.Add("snowflake");
            this.Items.Add("hexagon");
            this.Items.Add("triangle");
            this.Items.Add("leaf");
            this.Items.Add("square,circle");
            this.Items.Add("square,circle,star");
            this.Items.Add("heart,circle");
            this.Items.Add("snowflake,circle");
            this.Items.Add("square,circle,star,heart,snowflake");

            this.Loaded += ConfettiShapesSetting_Loaded;
            this.SelectionChanged += OnSelectionChanged;

            this.Style = Application.Current.Resources["DefaultComboBoxStyle"] as Style;

            AutomationProperties.SetName(this, "Формы частиц конфетти");
            AutomationProperties.SetHelpText(this, "Выберите форму частиц конфетти: квадраты, круги, звёзды, сердечки, снежинки, шестиугольники, треугольники, листики или их комбинации");
        }

        private void ConfettiShapesSetting_Loaded(object sender, RoutedEventArgs e)
        {
            this.DispatcherQueue.TryEnqueue(async () =>
            {
                var setting = SettingsTable.GetSetting("confettiShapes");
                if (setting != null)
                {
                    int index = this.Items.IndexOf(setting.settingValue);
                    if (index >= 0)
                    {
                        this.SelectedIndex = index;
                        return;
                    }
                }
                // По умолчанию square,circle (ищем по значению, а не по индексу —
                // список форм может меняться).
                int def = this.Items.IndexOf("square,circle");
                this.SelectedIndex = def >= 0 ? def : 0;
            });
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (this.SelectedItem is string selectedShapes)
            {
                SettingsTable.SetSetting("confettiShapes", selectedShapes);
            }
        }
    }
}
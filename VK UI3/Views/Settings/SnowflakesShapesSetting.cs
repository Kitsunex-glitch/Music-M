using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using VK_UI3.DB;

namespace VK_UI3.Views.Settings
{
    /// <summary>
    /// Настройка форм снежинок: набор чекбоксов, позволяющий включить сразу
    /// несколько форм. Выбранные формы сохраняются в БД в ключ "snowflakesShapes"
    /// как строка "circle,snowflake,...". При эмиссии снега форма выбирается
    /// случайно из этого набора.
    /// </summary>
    public sealed class SnowflakesShapesSetting : StackPanel
    {
        /// <summary>Ключ настройки в БД.</summary>
        public const string SettingKey = "snowflakesShapes";

        /// <summary>Доступные формы снега: (код, подпись).</summary>
        private static readonly (string Code, string Label)[] AvailableShapes =
        {
            ("circle",    "Круг"),
            ("snowflake", "Снежинка"),
            ("hexagon",   "Шестиугольник"),
            ("leaf",      "Листик"),
            ("heart",     "Сердечко"),
            ("star",      "Звезда"),
            ("square",    "Квадрат"),
        };

        private readonly List<CheckBox> _checkBoxes = new();
        private bool _loading;

        public SnowflakesShapesSetting()
        {
            this.Spacing = 6;

            var header = new TextBlock
            {
                Text = "Формы снежинок (можно выбрать несколько)",
            };
            AutomationProperties.SetName(header, "Формы снежинок");
            AutomationProperties.SetHelpText(header, "Отметьте одну или несколько форм снежинок. Форма выбирается случайно для каждой снежинки.");
            this.Children.Add(header);

            // Чекбоксы форм. Раскладываем в две колонки, чтобы не растягивать панель.
            const int columns = 2;
            int rows = (AvailableShapes.Length + columns - 1) / columns;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int r = 0; r < rows; r++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var style = Application.Current.Resources["DefaultCheckBoxStyle"] as Style;

            int index = 0;
            foreach (var shape in AvailableShapes)
            {
                var cb = new CheckBox
                {
                    Content = shape.Label,
                    Tag = shape.Code,
                    MinWidth = 0,
                };
                if (style != null)
                    cb.Style = style;

                AutomationProperties.SetName(cb, $"Форма снежинки: {shape.Label}");

                cb.Checked += OnShapeToggled;
                cb.Unchecked += OnShapeToggled;

                Grid.SetRow(cb, index / columns);
                Grid.SetColumn(cb, index % columns);

                grid.Children.Add(cb);
                _checkBoxes.Add(cb);
                index++;
            }

            this.Children.Add(grid);

            this.Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _loading = true;

            var setting = SettingsTable.GetSetting(SettingKey);
            var selected = ParseShapes(setting?.settingValue);

            // Если ничего не задано — по умолчанию только круги (как было раньше).
            if (selected.Count == 0)
                selected.Add("circle");

            foreach (var cb in _checkBoxes)
            {
                cb.IsChecked = selected.Contains((string)cb.Tag);
            }

            _loading = false;
        }

        private void OnShapeToggled(object sender, RoutedEventArgs e)
        {
            if (_loading)
                return;

            var selected = _checkBoxes
                .Where(cb => cb.IsChecked == true)
                .Select(cb => (string)cb.Tag)
                .ToList();

            // Не позволяем оставить пустой набор — иначе снега не будет.
            if (selected.Count == 0)
            {
                _loading = true;
                var fallback = _checkBoxes.FirstOrDefault(cb => (string)cb.Tag == "circle") ?? _checkBoxes[0];
                fallback.IsChecked = true;
                selected.Add((string)fallback.Tag);
                _loading = false;
            }

            SettingsTable.SetSetting(SettingKey, string.Join(",", selected));
            MainWindow.mainWindow?.RefreshSnow();
        }

        /// <summary>Разбирает строку форм "circle,snowflake" в набор кодов.</summary>
        private static List<string> ParseShapes(string value)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(value))
                return result;

            foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!result.Contains(part))
                    result.Add(part);
            }
            return result;
        }
    }
}

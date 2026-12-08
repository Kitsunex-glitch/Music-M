using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using VK_UI3.Models;

namespace VK_UI3.Views.Settings
{
    /// <summary>
    /// Настройка формата (кодека) скачиваемых треков: MP3 / AAC / FLAC / как в источнике.
    /// </summary>
    public sealed class DownloadFormatSetting : StackPanel
    {
        private readonly ComboBox _comboBox;
        private readonly TextBlock _descriptionText;
        private bool _isInitializing;
        private bool _loaded;

        public DownloadFormatSetting()
        {
            try
            {
                Spacing = 4;
                Orientation = Orientation.Vertical;

                var header = new TextBlock
                {
                    Text = "Формат скачиваемых треков",
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
                };

                _comboBox = new ComboBox
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    MinWidth = 280
                };

                _descriptionText = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = 0.75,
                    FontSize = 12
                };

                AutomationProperties.SetName(_comboBox, "Формат скачиваемых треков");
                AutomationProperties.SetHelpText(_comboBox,
                    "Выбор кодека для скачиваемых треков: MP3, AAC (M4A), FLAC (lossless) " +
                    "или сохранение исходного кодека потока без перекодирования.");

                Children.Add(header);
                Children.Add(_comboBox);
                Children.Add(_descriptionText);

                _comboBox.SelectionChanged += ComboBox_SelectionChanged;
                Loaded += DownloadFormatSetting_Loaded;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[DownloadFormatSetting] Init failed: {ex.Message}");
            }
        }

        private void DownloadFormatSetting_Loaded(object sender, RoutedEventArgs e)
        {
            _isInitializing = true;

            try
            {
                var selected = DownloadFormatHelper.GetSelected();
                var items = DownloadFormatHelper.All.ToList();

                _comboBox.ItemsSource = items;
                _comboBox.SelectedItem = items.FirstOrDefault(x => x.Format == selected) ?? items.First();
                UpdateDescription((DownloadFormatInfo)_comboBox.SelectedItem);
            }
            finally
            {
                _isInitializing = false;
                _loaded = true;
            }
        }

        private void ComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_comboBox.SelectedItem is not DownloadFormatInfo info)
                return;

            UpdateDescription(info);

            // Не пишем настройку, пока контрол не загрузился.
            if (_isInitializing || !_loaded)
                return;

            DownloadFormatHelper.SetSelected(info.Format);
            System.Diagnostics.Debug.WriteLine($"[DownloadFormatSetting] Selected download format: {info.Format}");
        }

        private void UpdateDescription(DownloadFormatInfo info)
        {
            if (info == null || _descriptionText == null)
                return;

            _descriptionText.Text = info.Description;
        }
    }
}

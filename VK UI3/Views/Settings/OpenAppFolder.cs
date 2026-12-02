using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Diagnostics;
using System.IO;
using VK_UI3.Helpers;

namespace VK_UI3.Views.Settings
{
    /// <summary>
    /// Кнопка «Открыть папку приложения»: открывает папку данных приложения
    /// (%APPDATA%\MusicMMKZ — база данных, кэш, FFmpeg, WebView2, логи) в проводнике Windows.
    /// </summary>
    public sealed class OpenAppFolder : Button
    {
        /// <summary>Папка данных приложения — та же, что использует DatabaseHandler.</summary>
        public static string AppDataFolderPath => AppDataPaths.AppFolder;

        public OpenAppFolder()
        {
            try
            {
                this.CornerRadius = new CornerRadius(8);
                Click += OpenAppFolder_Click;
                Style style = Application.Current.Resources["DefaultButtonStyle"] as Style;
                this.Style = style;
                this.Content = "Открыть папку приложения";

                AutomationProperties.SetName(this, "Открыть папку приложения");
                AutomationProperties.SetHelpText(this,
                    "Открывает папку с данными приложения (кеш, WebView2, логи, база данных) в проводнике");
            }
            catch
            {
            }
        }

        private void OpenAppFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var folder = AppDataFolderPath;

                // На случай, если папка ещё не создана.
                Directory.CreateDirectory(folder);

                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{folder}\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[OpenAppFolder] Не удалось открыть папку: {ex.Message}");
            }
        }
    }
}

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
    /// Кнопка «Сбросить сессию мини-приложений»: удаляет папку WebView2
    /// (%APPDATA%\MusicMMKZ\WebView2) с cookies и локальным хранилищем.
    /// Помогает, если после неудачных запусков осталась «кривая» сессия VK.
    /// Изменения вступят в силу после повторного открытия мини-приложения.
    /// </summary>
    public sealed class ClearMiniAppSession : Button
    {
        public ClearMiniAppSession()
        {
            try
            {
                this.CornerRadius = new CornerRadius(8);
                Click += ClearMiniAppSession_Click;
                Style style = Application.Current.Resources["DefaultButtonStyle"] as Style;
                this.Style = style;
                this.Content = "Сбросить сессию мини-приложений";

                AutomationProperties.SetName(this, "Сбросить сессию мини-приложений");
                AutomationProperties.SetHelpText(this,
                    "Удаляет cookies и данные WebView2 мини-приложений (после повторного открытия сессия создастся заново)");
            }
            catch
            {
            }
        }

        private void ClearMiniAppSession_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var webViewFolder = Path.Combine(AppDataPaths.AppFolder, "WebView2");

                if (Directory.Exists(webViewFolder))
                {
                    Directory.Delete(webViewFolder, recursive: true);
                }

                this.Content = "Сессия очищена ✓";
                AutomationProperties.SetName(this, "Сессия мини-приложений очищена");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ClearMiniAppSession] Не удалось очистить сессию: {ex.Message}");
                this.Content = "Не удалось очистить (закройте мини-приложения)";
            }
        }
    }
}

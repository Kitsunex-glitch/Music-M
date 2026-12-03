using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace VK_UI3.Views.Settings
{
    /// <summary>
    /// Тестовый раздел настроек «Мини-приложения (тест)»: открывает мини-приложения VK
    /// (или произвольные ссылки) во встроенном браузере во вкладке.
    /// <para>
    /// Раньше эти ссылки висели тестовыми пунктами в левом меню — теперь они здесь.
    /// Для ссылок вида <c>vk.ru/appXXXX</c> поднимается мост VK Bridge; кнопка
    /// «Как обычный сайт» открывает адрес без моста.
    /// </para>
    /// <para>
    /// Если appId неизвестен (например, <c>vk.ru/music2026</c>), мост поднимается
    /// без <c>api_id</c>: страница грузится, но API-методы и получение токена
    /// недоступны — чужой appId не подставляется.
    /// </para>
    /// </summary>
    public sealed partial class MiniAppsTestSettingsExpander : UserControl
    {
        // Тестовая страница music2026 — веб-приложение внутри vk.ru.
        // Его настоящий appId неизвестен, поэтому мост работает без подстановки чужого api_id.
        private const string Music2026Url = "https://vk.ru/music2026";
        private const string Music2026Title = "music2026";
        private const string Music2026Glyph = "\uE189";

        public MiniAppsTestSettingsExpander()
        {
            this.InitializeComponent();
        }

        private void Music2026Button_Click(object sender, RoutedEventArgs e)
        {
            HideError();

            // appId неизвестен: открываем страницу напрямую, мост поднимется без api_id.
            MainView.OpenMiniApp(string.Empty, Music2026Url, Music2026Title, Music2026Glyph);
        }

        private void YandexTestButton_Click(object sender, RoutedEventArgs e)
        {
            HideError();
            MainView.OpenYandexTest();
        }

        private void OpenButton_Click(object sender, RoutedEventArgs e) => OpenCurrent();

        private void OpenInBrowserButton_Click(object sender, RoutedEventArgs e)
        {
            var url = NormalizeUrl(UrlBox.Text);
            if (url == null)
            {
                ShowError("Введите корректную ссылку, например https://vk.ru/music2026");
                return;
            }

            HideError();
            MainView.OpenWebApp(url, string.IsNullOrWhiteSpace(TitleBox.Text) ? null : TitleBox.Text.Trim());
        }

        private void UrlBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                OpenCurrent();
            }
        }

        private void TitleBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                OpenCurrent();
            }
        }

        private void OpenCurrent()
        {
            var url = NormalizeUrl(UrlBox.Text);
            if (url == null)
            {
                ShowError("Введите корректную ссылку, например https://vk.ru/app123");
                return;
            }

            HideError();

            var header = string.IsNullOrWhiteSpace(TitleBox.Text) ? "Мини-приложение" : TitleBox.Text.Trim();

            var appId = ResolveAppId(AppIdBox.Text, url);
            if (string.IsNullOrWhiteSpace(appId))
            {
                // appId неизвестен: мост работает, но без api_id (чужой не подставляем).
                MainView.OpenMiniApp(string.Empty, url, header, "\uE774");
                return;
            }

            _ = MainView.OpenMiniAppByUrlAsync(appId, url, header, "\uE774");
        }

        /// <summary>
        /// AppId для моста: из поля, иначе из ссылки (<c>vk.ru/appXXXX</c>).
        /// </summary>
        private static string ResolveAppId(string appIdText, string url)
        {
            var value = appIdText?.Trim();
            if (!string.IsNullOrEmpty(value))
                return value;

            try
            {
                var uri = new Uri(url);
                foreach (var segment in uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (segment.StartsWith("app", StringComparison.OrdinalIgnoreCase) && segment.Length > 3)
                        return segment;
                }
            }
            catch
            {
                // Некорректный адрес — appId не определить.
            }

            return null;
        }

        /// <summary>Добавляет https:// при отсутствии схемы и проверяет адрес.</summary>
        private static string NormalizeUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return null;

            var value = url.Trim();
            if (!value.Contains("://", StringComparison.Ordinal))
                value = "https://" + value;

            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
                return null;

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                return null;

            return uri.AbsoluteUri;
        }

        private void ShowError(string message)
        {
            StatusText.Text = message;
            StatusText.Visibility = Visibility.Visible;
        }

        private void HideError()
        {
            StatusText.Visibility = Visibility.Collapsed;
        }
    }
}

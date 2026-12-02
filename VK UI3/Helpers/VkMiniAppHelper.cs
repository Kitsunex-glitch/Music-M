using System;
using System.Text.RegularExpressions;

namespace VK_UI3.Helpers
{
    /// <summary>
    /// Определение и нормализация ссылок на мини-приложения VK.
    /// <para>
    /// Любой адрес на домене <c>vk.ru</c> (а также <c>vk.com</c>) должен открываться
    /// во встроенном WebView2 с мостом VK Bridge, а не во внешнем браузере.
    /// </para>
    /// </summary>
    public static class VkMiniAppHelper
    {
        /// <summary>Публичный адрес мини-приложения (итоги года и т.п.).</summary>
        public const string PublicMiniAppPrefix = "https://vk.ru/";

        // app123 / app-123 / app37058363, допускаем необязательный префикс games/ и query/hash.
        private static readonly Regex MiniAppRegex = new(
            @"^https?://vk\.(?:com|ru)/(?:games/)?(?<app>app\-?[0-9]+)(?:[/?#].*)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Любая ссылка на домены VK.
        private static readonly Regex VkDomainRegex = new(
            @"^https?://(?:[a-z0-9\-]+\.)*vk\.(?:ru|com)(?:[/?#:].*)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Домены, которые считаются «своими» для встроенного браузера (VK + CDN-поддомены).
        private static readonly Regex VkHostRegex = new(
            @"(^|\.)vk\.(ru|com)$|(^|\.)userapi\.com$|(^|\.)vkuser\.net$|(^|\.)mycdn\.me$|(^|\.)vk-cdn\.net$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Является ли URL адресом мини-приложения (vk.ru/appXXXX).</summary>
        public static bool IsMiniAppUrl(string url)
            => !string.IsNullOrWhiteSpace(url) && MiniAppRegex.IsMatch(url.Trim());

        /// <summary>Извлекает идентификатор приложения (appXXXX) из URL.</summary>
        public static bool TryGetMiniAppId(string url, out string appId)
        {
            appId = null;
            if (string.IsNullOrWhiteSpace(url))
                return false;

            var match = MiniAppRegex.Match(url.Trim());
            if (!match.Success)
                return false;

            appId = match.Groups["app"].Value;
            return !string.IsNullOrWhiteSpace(appId);
        }

        /// <summary>
        /// URL указывает на домен VK (vk.ru / vk.com и поддомены) — такой контент
        /// открываем только встроенно (WebView2 с мостом), не во внешнем браузере.
        /// </summary>
        public static bool IsVkUrl(string url)
            => !string.IsNullOrWhiteSpace(url) && VkDomainRegex.IsMatch(url.Trim());

        /// <summary>Хост принадлежит VK-инфраструктуре.</summary>
        public static bool IsVkHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
                return false;

            return VkHostRegex.IsMatch(host.Trim().TrimEnd('.'));
        }

        /// <summary>
        /// Приводит ссылку VK к домену vk.ru (vk.com → vk.ru), сохраняя путь, query и hash.
        /// </summary>
        public static string NormalizeToVkRu(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return url;

            var trimmed = url.Trim();
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
                return trimmed;

            if (!IsVkHost(uri.Host))
                return trimmed;

            if (uri.Host.EndsWith("vk.ru", StringComparison.OrdinalIgnoreCase) && uri.Scheme == "https")
                return trimmed;

            var builder = new UriBuilder(uri)
            {
                Scheme = "https",
                Host = "vk.ru",
                Port = -1
            };

            return builder.Uri.ToString();
        }

        /// <summary>
        /// Публичный адрес мини-приложения: <c>https://vk.ru/{appId}</c>.
        /// </summary>
        public static string GetPublicMiniAppUrl(string appId)
            => string.IsNullOrWhiteSpace(appId) ? null : PublicMiniAppPrefix + appId.Trim();

        /// <summary>
        /// Для мини-приложения пытается получить его id из URL, иначе подставляет
        /// переданный appId. Используется, когда mini app открывается по произвольному адресу.
        /// </summary>
        public static string ResolveAppId(string appId, string url)
        {
            if (TryGetMiniAppId(url, out var fromUrl))
                return fromUrl;

            return string.IsNullOrWhiteSpace(appId) ? null : appId.Trim();
        }
    }
}

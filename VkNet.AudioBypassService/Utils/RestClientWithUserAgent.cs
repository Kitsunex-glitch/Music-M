using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using VkNet.Abstractions.Utils;
using VkNet.Utils;

namespace VkNet.AudioBypassService.Utils
{
	/// <inheritdoc cref="IRestClient" />
	[UsedImplicitly]
	public class RestClientWithUserAgent : RestClient
	{
		private static readonly IDictionary<string, string> VkHeaders = new Dictionary<string, string>
		{
			// Версия приложения в User-Agent влияет на то, отдаёт ли VK блоки каталога
			// (catalog.getSection) или блок «приложение устарело». Строка версии берётся
			// из VkAuthConfig (эквивалент BuildInfo.a() == "versionName-versionCode").
			// Устройство: Samsung Galaxy A54 5G (SM-A546B), Android 14, 1080x2340 (FHD+).
			{ "User-Agent", $"VKAndroidApp/{VkAuthConfig.AppVersionString} (Android 14; SDK 34; arm64-v8a; SM-A546B; ru; 1080x2340)" },
			{ "X-VK-Android-Client", "new" },
			{ "Referer", "https://id.vk.ru/" },
			{ "Origin", "https://id.vk.ru" },
			{ "Sec-Fetch-Mode", "cors" },
			{ "Sec-Fetch-Dest", "empty" },
			{ "Sec-Fetch-Site", "same-site" },
			{ "Sec-Ch-Ua-Platform", "\"Android\"" },
			{ "Sec-Ch-Ua-Mobile", "?1" },
			// Chromium/WebView, актуальный для Android 14 (Chrome 122+). Старый 117 выдаёт «залежавшийся» WebView.
			{ "Sec-Ch-Ua", "\"Chromium\";v=\"122\", \"Not(A:Brand\";v=\"24\", \"Android WebView\";v=\"122\"" },
			{ "X-Quic", "1" }
		};
	
		public RestClientWithUserAgent(HttpClient httpClient, ILogger<RestClient> logger) : base(httpClient, logger)
		{
			foreach (var header in VkHeaders)
			{
				httpClient.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);
			}

			httpClient.DefaultRequestVersion = HttpVersion.Version20;
			httpClient.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;
		}
	}
}
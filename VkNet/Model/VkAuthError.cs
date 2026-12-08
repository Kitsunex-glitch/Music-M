using System;
using Newtonsoft.Json;

namespace VkNet.Model
{
	/// <summary>
	/// Authorization error.
	/// </summary>
	[Serializable]
	public class VkAuthError
	{
		/// <summary>
		/// Error.
		/// </summary>
		[JsonProperty("error")]
		public string Error { get; set; }

		/// <summary>
		/// Error type.
		/// </summary>
		[JsonProperty("error_type")]
		public string ErrorType { get; set; }

		/// <summary>
		/// Error description.
		/// </summary>
		[JsonProperty("error_description")]
		public string ErrorDescription { get; set; }

		/// <summary>
		/// Captcha id.
		/// </summary>
		[JsonProperty("captcha_sid")]
		public ulong? CaptchaSid { get; set; }

		/// <summary>
		/// Captcha image Uri.
		/// </summary>
		[JsonProperty("captcha_img")]
		public Uri CaptchaImg { get; set; }

		/// <summary>
		/// Ссылка на веб-капчу VK ID (redirect_uri).
		/// <para>
		/// Актуальный формат капчи VK ID: вместо устаревшей картинки
		/// (<c>captcha_img</c>) VK присылает redirect-uri на веб-капчу.
		/// </para>
		/// </summary>
		[JsonProperty("redirect_uri")]
		public Uri RedirectUri { get; set; }
	}
}
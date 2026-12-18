using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Text;

namespace MusicX.Core.Models
{
    public class Link
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("image")]
        public List<Image> Image { get; set; }

        /// <summary>
        /// Набор "тройных" обложек (для ссылок-подборок, например «Мои треки»/«Недавнее»).
        /// Каждый вложенный список — это одна обложка (разные размеры одного изображения).
        /// </summary>
        [JsonProperty("images")]
        public List<List<Image>> Images { get; set; }

        [JsonProperty("meta")]
        public Meta Meta { get; set; }

        [JsonProperty("subtitle")]
        public string Subtitle { get; set; }

        [JsonProperty("title")]
        public string Title { get; set; }

        [JsonProperty("url")]
        public string Url { get; set; }

        /// <summary>
        /// URL Lottie-анимации (.json). Используется, например, для плитки «Итоги года».
        /// </summary>
        [JsonProperty("animation_url")]
        public string AnimationUrl { get; set; }

        /// <summary>
        /// Стиль отображения обложки: default, triple_rotated_right и т.д.
        /// </summary>
        [JsonProperty("image_style")]
        public string ImageStyle { get; set; }

        /// <summary>
        /// Градиентный фон плитки (для featured-ссылок).
        /// </summary>
        [JsonProperty("background")]
        public LinkBackground Background { get; set; }

        /// <summary>
        /// Аналитическое имя ссылки (collection, recent_tracks, year_results и т.д.).
        /// </summary>
        [JsonProperty("analytic_name")]
        public string AnalyticName { get; set; }

        [JsonExtensionData]
        public Dictionary<string, object> AdditionalData { get; set; }
    }

    /// <summary>
    /// Градиентный фон ссылки (аналог VK-блока background).
    /// </summary>
    public class LinkBackground
    {
        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("sub_type")]
        public string SubType { get; set; }

        [JsonProperty("angle")]
        public double Angle { get; set; }

        [JsonProperty("positions")]
        public List<double> Positions { get; set; }

        [JsonProperty("colors")]
        public List<LinkBackgroundColor> Colors { get; set; }
    }

    public class LinkBackgroundColor
    {
        [JsonProperty("hex")]
        public string Hex { get; set; }

        [JsonProperty("alpha")]
        public double Alpha { get; set; }
    }

    public class Meta
    {
        [JsonExtensionData]
        public Dictionary<string, object> AdditionalData { get; set; }

        [JsonProperty("content_type")]
        public string ContentType { get; set; }

        [JsonProperty("track_code")]
        public string TrackCode { get; set; }
    }
}

using Newtonsoft.Json;
using System.Collections.Generic;

namespace MusicX.Core.Models.Mix
{
    /// <summary>
    /// Корневая сущность микса из ответа VK (<c>audio_stream_mixes</c>).
    /// Описывает VK Микс: анимированный фон, настраиваемость и подписи.
    /// </summary>
    public class AudioStreamMix
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("description")]
        public string Description { get; set; }

        /// <summary>
        /// URL Lottie-анимации, используемой как анимированный фон микса.
        /// </summary>
        [JsonProperty("background_animation_url")]
        public string BackgroundAnimationUrl { get; set; }

        /// <summary>
        /// Можно ли настраивать микс (кнопка «Настроить»).
        /// </summary>
        [JsonProperty("is_tunable")]
        public bool IsTunable { get; set; }

        [JsonProperty("titles")]
        public AudioStreamMixTitles Titles { get; set; }

        [JsonProperty("stream_mix")]
        public StreamMix StreamMix { get; set; }

        [JsonProperty("settings")]
        public MixSettings Settings { get; set; }
    }

    /// <summary>
    /// Подписи состояния микса.
    /// </summary>
    public class AudioStreamMixTitles
    {
        [JsonProperty("common_state")]
        public string CommonState { get; set; }

        [JsonProperty("play_state")]
        public string PlayState { get; set; }
    }

    /// <summary>
    /// Минимальное представление потока микса.
    /// </summary>
    public class StreamMix
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("title")]
        public string Title { get; set; }
    }
}

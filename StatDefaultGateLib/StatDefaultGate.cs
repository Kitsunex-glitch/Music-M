using System;
using System.Net.Http;
using Newtonsoft.Json;
using StatDefaultGateLib.Models;

namespace StatDefaultGateLib
{
    public class StatDefaultGate
    {
        public StatDefaultGate(string token)
        {
            Token = token;
        }

        public static Uri StatDefaultGateUri { get; } = new Uri("https://mute-smoke-3710.kitcuneeeezen.workers.dev/open_api/");
        public string Token { get; set; }

        /// <summary>
        /// Флаг, указывающий, включена ли отправка статистики.
        /// По умолчанию true. Устанавливается из настроек приложения.
        /// </summary>
        public static bool IsEnabled { get; set; } = true;

        public void SetToken(string token) {
            Token = token;
        }

        /// <summary>
        /// Отправляет событие на сервер статистики. Все async-операции используют
        /// ConfigureAwait(false), чтобы не пытаться вернуться в UI-поток (иначе
        /// возможен deadlock, если вызывающий код синхронно ждёт задачу).
        /// </summary>
        public async Task SendEvent(Event @event) {

            // Если сбор статистики отключён — не отправляем
            if (!IsEnabled)
                return;

            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                var request = new HttpRequestMessage(HttpMethod.Post, $"{StatDefaultGateUri}events");
                request.Headers.Add("token", Token);
                var content = new StringContent(
                    JsonConvert.SerializeObject(@event)
                    , null, "application/json");
                request.Content = content;
                var response = await client.SendAsync(request).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                Console.WriteLine(await response.Content.ReadAsStringAsync().ConfigureAwait(false));

            }
            catch (Exception e)
            {
            
            
            }
        }
    }
}

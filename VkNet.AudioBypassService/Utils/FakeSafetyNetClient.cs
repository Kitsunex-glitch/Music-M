using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using JetBrains.Annotations;
using ProtoBuf;
using VkNet.AudioBypassService.Models.Google;

namespace VkNet.AudioBypassService.Utils
{
    [UsedImplicitly]
    internal class FakeSafetyNetClient : IDisposable
    {
        // Массовое устройство 2023–2024: Samsung Galaxy A54 5G (SM-A546B), Android 14.
        // Один из самых продаваемых Android-смартфонов — легко «затеряться» в трафике.
        private const string GcmUserAgent =
            "Android-GCM/1.5 (Linux; U; Android 14; SM-A546B Build/UP1A.231005.007)";

        private const int MaxRetryAttempts = 3;
        private const int RetryDelayMs = 1000;

        // Общий бюджет времени на одну операцию CheckIn/Register с учётом всех попыток.
        private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(15);

        private readonly HttpClient _httpClient;

        public FakeSafetyNetClient()
        {
            // 1. Настраиваем обработчик с обходом проверки сертификата (на время тестов)
            var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (msg, cert, chain, errors) => true, // ⚠️ Только для тестов!
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                Proxy = null,
                UseProxy = false
            };

            // 2. Создаём HttpClient с правильными настройками
            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(30),
                BaseAddress = new Uri("https://android.clients.google.com")
            };

            // 3. Устанавливаем User-Agent (обходным путём)
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", GcmUserAgent);

            // 4. Принудительно включаем TLS 1.2/1.3
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13;
            ServicePointManager.DnsRefreshTimeout = 0;
            ServicePointManager.Expect100Continue = false;
        }

        public async Task<AndroidCheckinResponse> CheckIn(int retryCount = MaxRetryAttempts)
        {
            // Общий бюджет времени на все попытки — защита от «вечного» ожидания Google.
            using var timeoutCts = new CancellationTokenSource(OperationTimeout);
            System.Exception lastError = null;

            for (int attempt = 1; attempt <= retryCount; attempt++)
            {
                if (timeoutCts.IsCancellationRequested)
                    break;

                try
                {
                    // Согласованный европейский профиль (Германия, Vodafone DE):
                    // Locale/TimeZone/CellOperator/SimOperator — из одной страны,
                    // чтобы устройство выглядело правдоподобно.
                    var androidRequest = new AndroidCheckinRequest
                    {
                        Checkin = new AndroidCheckinProto
                        {
                            CellOperator = "26202",          // Vodafone DE
                            Roaming = "mobile:5G:",
                            SimOperator = "26202",           // совпадает с CellOperator → не роуминг
                            Type = DeviceType.DeviceAndroidOs
                        },
                        Digest = "1-929a0dca0eee55513280171a8585da7dcd3700f8", // не трогаем: завязан на подпись GMS
                        Locale = "de_DE",
                        // Случайный 64-битный LoggingId — уникальный фингерпринт на каждый запуск.
                        LoggingId = Random.Shared.NextInt64(long.MinValue, long.MaxValue),
                        // Валидный по формату 14-значный MEID (Samsung-префикс 35...).
                        Meid = GenerateRandomMeid(),
                        OtaCerts = { "71Q6Rn2DDZl1zPDVaaeEHItd+Yg=" }, // не трогаем: OTA-ключи
                        TimeZone = "Europe/Berlin",
                        Version = 3
                    };

                    using (var requestStream = new MemoryStream())
                    {
                        Serializer.Serialize(requestStream, androidRequest);
                        var content = new ByteArrayContent(requestStream.ToArray());
                        content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/x-protobuffer");

                        var response = await _httpClient
                            .PostAsync("https://android.clients.google.com/checkin", content, timeoutCts.Token)
                            .ConfigureAwait(false);

                        response.EnsureSuccessStatusCode();

                        using (var responseStream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false))
                        {
                            return Serializer.Deserialize<AndroidCheckinResponse>(responseStream);
                        }
                    }
                }
                catch (System.Exception ex) when (ex is not OperationCanceledException || !timeoutCts.IsCancellationRequested)
                {
                    lastError = ex;

                    if (attempt < retryCount)
                    {
                        try
                        {
                            await Task.Delay(RetryDelayMs * attempt, timeoutCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }
                }
            }

            throw new ApplicationException(
                $"CheckIn failed after {retryCount} attempts (timeout {OperationTimeout.TotalSeconds:0}s)", lastError);
        }

        public async Task<string> Register(AndroidCheckinResponse credentials, int retryCount = MaxRetryAttempts)
        {
            // Общий бюджет времени на все попытки — защита от «вечного» ожидания Google.
            using var timeoutCts = new CancellationTokenSource(OperationTimeout);
            System.Exception lastError = null;

            for (int attempt = 1; attempt <= retryCount; attempt++)
            {
                if (timeoutCts.IsCancellationRequested)
                    break;

                try
                {
                    var requestParams = GetRegisterRequestParams(RandomString.Generate(22), credentials.AndroidId.ToString());

                    using (var content = new FormUrlEncodedContent(requestParams))
                    using (var httpRequestMessage = new HttpRequestMessage(HttpMethod.Post, "https://android.clients.google.com/c2dm/register3"))
                    {
                        httpRequestMessage.Content = content;
                        httpRequestMessage.Headers.TryAddWithoutValidation("Authorization", $"AidLogin {credentials.AndroidId}:{credentials.SecurityToken}");

                        var response = await _httpClient.SendAsync(httpRequestMessage, timeoutCts.Token).ConfigureAwait(false);
                        response.EnsureSuccessStatusCode();

                        return await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                    }
                }
                catch (System.Exception ex) when (ex is not OperationCanceledException || !timeoutCts.IsCancellationRequested)
                {
                    lastError = ex;

                    if (attempt < retryCount)
                    {
                        try
                        {
                            await Task.Delay(RetryDelayMs * attempt, timeoutCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }
                }
            }

            throw new ApplicationException(
                $"Register failed after {retryCount} attempts (timeout {OperationTimeout.TotalSeconds:0}s)", lastError);
        }

        private Dictionary<string, string> GetRegisterRequestParams(string appId, string device)
        {
            return new Dictionary<string, string>
            {
                { "X-scope", "*" },
                { "X-subtype", "841415684880" },   // project number Google — не трогаем
                { "sender", "841415684880" },      // должен совпадать с X-subtype
                { "X-appid", appId },              // уже случайный
                { "app", "com.google.android.gms" }, // не трогаем
                { "device", device },
            };
        }

        /// <summary>
        /// Генерирует 14-значный MEID, похожий на реальный Samsung (префикс 35).
        /// Формат: 14 десятичных цифр — проходит базовую валидацию поля.
        /// </summary>
        private static string GenerateRandomMeid()
        {
            // Стартовая "35" — типичный TAC-префикс Samsung.
            var digits = new char[14];
            digits[0] = '3';
            digits[1] = '5';
            for (int i = 2; i < digits.Length; i++)
                digits[i] = (char)('0' + Random.Shared.Next(0, 10));
            return new string(digits);
        }

        public void Dispose()
        {
            _httpClient?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
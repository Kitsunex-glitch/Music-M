using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VkNet.Abstractions;
using VkNet.Abstractions.Utils;
using VkNet.AudioBypassService.Abstractions;
using VkNet.AudioBypassService.Abstractions.Categories;
using VkNet.AudioBypassService.Models.Auth;
using VkNet.AudioBypassService.Models.Ecosystem;
using VkNet.AudioBypassService.Utils;
using VkNet.Extensions.DependencyInjection;

namespace VkNet.AudioBypassService.Categories;

public class EcosystemCategory : IEcosystemCategory
{
    private readonly IVkApiInvoke _invoke;
    private readonly IVkTokenStore _tokenStore;
    private readonly IRestClient _restClient;
    private readonly IDeviceIdStore _deviceIdStore;

    public EcosystemCategory(IVkApiInvoke invoke, IVkTokenStore tokenStore, IRestClient restClient, IDeviceIdStore deviceIdStore)
    {
        _invoke = invoke;
        _tokenStore = tokenStore;
        _restClient = restClient;
        _deviceIdStore = deviceIdStore;
    }

    public Task<EcosystemSendOtpResponse> SendOtpSmsAsync(string sid)
    {
        return _invoke.CallAsync<EcosystemSendOtpResponse>("ecosystem.sendOtpSms", new()
        {
            { "sid", sid },
            { "api_id", VkAuthConfig.AppId }
        });
    }
    
    public Task<EcosystemSendOtpResponse> SendOtpPushAsync(string sid)
    {
        return _invoke.CallAsync<EcosystemSendOtpResponse>("ecosystem.sendOtpPush", new()
        {
            { "sid", sid },
            { "api_id", VkAuthConfig.AppId }
        });
    }
    
    public Task<EcosystemSendOtpResponse> SendOtpCallResetAsync(string sid)
    {
        return _invoke.CallAsync<EcosystemSendOtpResponse>("ecosystem.sendOtpCallReset", new()
        {
            { "sid", sid },
            { "api_id", VkAuthConfig.AppId }
        });
    }

    public Task<EcosystemCheckOtpResponse> CheckOtpAsync(string sid, LoginWay verificationMethod, string code)
    {
        return _invoke.CallAsync<EcosystemCheckOtpResponse>("ecosystem.checkOtp", new()
        {
            { "sid", sid },
            { "api_id", VkAuthConfig.AppId },
            { "verification_method", verificationMethod },
            { "code", code }
        });
    }

    public async Task<EcosystemGetVerificationMethodsResponse> GetVerificationMethodsAsync(string sid)
    {
        // Точное воспроизведение эталонного запроса оригинального клиента VK:
        //
        //   POST https://api.vk.ru/method/ecosystem.getVerificationMethods?v=5.291&client_id=2274003
        //   Content-Type: application/x-www-form-urlencoded
        //
        //   body: sid=<sid>&device_id=<device_id>&anonymous_token=<anonymous_token>
        //
        // Ключевое отличие от вызова через IVkApiInvoke: v и client_id идут
        // в query-string URL, а НЕ в теле. В теле ровно три параметра.
        //
        // Поэтому здесь мы НЕ используем _invoke (он бы добавил в тело v, lang,
        // device_id, access_token), а делаем прямой POST через IRestClient.
        var methodUrl =
            $"https://api.vk.ru/method/ecosystem.getVerificationMethods?v={VkAuthConfig.ApiVersion}&client_id={VkAuthConfig.AppIdString}";

        var deviceId = await _deviceIdStore.GetDeviceIdAsync();

        // Тело запроса — строго по эталону: sid, device_id, anonymous_token.
        var body = new Dictionary<string, string>
        {
            { "sid", sid },
            { "device_id", deviceId },
            { "anonymous_token", _tokenStore.Token }
        };

        // Логируем, что именно уходит в запрос (токен маскируем).
        Console.WriteLine("=== ecosystem.getVerificationMethods (REQUEST) ===");
        Console.WriteLine($"POST {methodUrl}");
        foreach (var kv in body)
        {
            var value = kv.Key == "anonymous_token"
                ? $"{kv.Value?[..Math.Min(kv.Value?.Length ?? 0, 20)]}..."
                : kv.Value;
            Console.WriteLine($"  {kv.Key} = {value}");
        }

        var httpResponse = await _restClient.PostAsync(
            new Uri(methodUrl),
            body,
            Encoding.UTF8);

        var rawJson = httpResponse.Value;

        Console.WriteLine("=== ecosystem.getVerificationMethods (RAW RESPONSE) ===");
        Console.WriteLine(rawJson);
        Console.WriteLine("=== END RAW RESPONSE ===");

        // Ответ VK обёрнут в { "response": { "methods": [...] } } или { "error": {...} }.
        var json = JObject.Parse(rawJson);

        if (json["error"] is { } error)
        {
            var errorCode = error["error_code"]?.Value<int>();
            var errorSubcode = error["error_subcode"]?.Value<int>();
            var errorMsg = error["error_msg"]?.ToString();
            var errorText = error["error_text"]?.ToString();

            // error_text — человекочитаемое сообщение от VK (например,
            // "Failed to sign in. Please try again later."), error_msg — короткое
            // техническое ("Invalid request"). Для UI предпочитаем error_text.
            var humanMessage = !string.IsNullOrWhiteSpace(errorText)
                ? errorText
                : !string.IsNullOrWhiteSpace(errorMsg)
                    ? errorMsg
                    : "Неизвестная ошибка VK";

            // Код 8 / subcode 1153 — VK просит повторить попытку позже.
            if (errorCode == 8 && errorSubcode == 1153)
            {
                humanMessage =
                    "VK временно не может выполнить вход (Failed to sign in). Попробуйте запросить список способов подтверждения позже.";
            }

            throw new InvalidOperationException(humanMessage);
        }

        var responseToken = json["response"];
        var response = responseToken?.ToObject<EcosystemGetVerificationMethodsResponse>(
            JsonSerializer.Create(new JsonSerializerSettings
            {
                ContractResolver = new Newtonsoft.Json.Serialization.DefaultContractResolver
                {
                    NamingStrategy = new Newtonsoft.Json.Serialization.SnakeCaseNamingStrategy()
                }
            }));

        return response;
    }
}

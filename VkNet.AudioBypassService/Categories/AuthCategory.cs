using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Net.Http;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using JetBrains.Annotations;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VkNet.Abstractions;
using VkNet.Abstractions.Core;
using VkNet.Abstractions.Utils;
using VkNet.AudioBypassService.Abstractions;
using VkNet.AudioBypassService.Models.Auth;
using VkNet.AudioBypassService.Utils;
using VkNet.Enums.Filters;
using VkNet.Extensions.DependencyInjection;
using VkNet.Utils;
using IAuthCategory = VkNet.AudioBypassService.Abstractions.Categories.IAuthCategory;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace VkNet.AudioBypassService.Categories;

public partial class AuthCategory : IAuthCategory
{
    private readonly IVkApiInvoke _apiInvoke;
    private readonly IRestClient _restClient;
    private readonly IVkTokenStore _tokenStore;
    private readonly IVkApiVersionManager _versionManager;
    private readonly IDeviceIdStore _deviceIdStore;
    private readonly ILanguageService _languageService;

    [CanBeNull] private string _anonToken;
    [CanBeNull] private string _authVerifyHash;

    public AuthCategory(IVkApiInvoke apiInvoke, IRestClient restClient, IVkTokenStore tokenStore,
        IVkApiVersionManager versionManager, IDeviceIdStore deviceIdStore, ILanguageService languageService)
    {
        _apiInvoke = apiInvoke;
        _restClient = restClient;
        _tokenStore = tokenStore;
        _versionManager = versionManager;
        _deviceIdStore = deviceIdStore;
        _languageService = languageService;
    }
    private static partial Regex AuthVerifyHashRegex();

    private static partial Regex AnonTokenRegex();
    private static partial Regex AnonTokenRegex()
    {
        return new Regex("\"anonymous_token\"\\:\\s?\"(?<token>[\\w\\.\\=\\-]*)\"\\,?", RegexOptions.Multiline);
    }

    private static partial Regex AuthVerifyHashRegex()
    {
        return new Regex("\"code_auth_verification_hash\"\\:\\s?\"(?<hash>[\\w\\.\\=\\-]*)\"\\,?", RegexOptions.Multiline);
    }

    /// <summary>
    /// Получает анонимный токен официальным способом (как в декомпилированном приложении VK):
    /// POST https://api.vk.ru/oauth/get_anonym_token с client_id/client_secret/device_id.
    /// </summary>
    private ValueTask<string> GetAnonTokenAsync() => GetAnonTokenAsync(VkAuthConfig.AppId);

    /// <summary>
    /// Получает анонимный токен для указанного <paramref name="clientId"/>.
    /// <para>
    /// Для QR-веб-потока (VK ID) используется <see cref="VkAuthConfig.QrClientId"/> = 2274003,
    /// при этом anonymous_token содержит внутри <c>"app_id":2274003</c> и работает именно
    /// с этим client_id.
    /// </para>
    /// </summary>
    private async ValueTask<string> GetAnonTokenAsync(ulong clientId)
    {
        var deviceId = await _deviceIdStore.GetDeviceIdAsync();

        var parameters = new VkParameters
        {
            { "client_id", clientId },
            { "api_id", clientId },
            { "client_secret", VkAuthConfig.ClientSecret },
            { "device_id", deviceId },
            { "https", true },
            { "lang", _languageService.GetLanguage()?.ToString() ?? "ru" },
            { "v", VkAuthConfig.QrApiVersion }
        };

        var response = await _restClient.PostAsync(VkAuthConfig.AnonymTokenUri, parameters, Encoding.UTF8);

        var obj = VkErrors.IfErrorThrowException(response.Value ?? response.Message);
        VkAuthErrors.IfErrorThrowException(obj);

        // Ответ get_anonym_token: { "token": "...", "expired_at": ... } (см. AnonymousTokenResponse).
        // На всякий случай поддерживаем и обёртку { "response": { ... } }.
        var payload = obj["response"] is { } inner ? (JObject)inner : obj;

        _authVerifyHash = payload.Value<string>("code_auth_verification_hash")
                          ?? obj.Value<string>("code_auth_verification_hash");

        var anon = payload.Value<string>("token")
                   ?? payload.Value<string>("anonymous_token")
                   ?? obj.Value<string>("token")
                   ?? obj.Value<string>("anonymous_token");

        return _anonToken = anon;
    }

    public Task<AuthValidateAccountResponse> ValidateAccountAsync(string login, bool forcePassword = false, bool passkeySupported = false, IEnumerable<LoginWay> loginWays = null)
    {
        return _apiInvoke.CallAsync<AuthValidateAccountResponse>("auth.validateAccount", new()
        {
            { "login", login },
            { "force_password", forcePassword },
            { "supported_ways", loginWays },
            { "flow_type", "auth_without_password" },
            { "api_id", VkAuthConfig.AppId },
            { "passkey_supported", passkeySupported }
        });
    }

    public Task<AuthValidatePhoneResponse> ValidatePhoneAsync(string phone, string sid, bool allowCallReset = true, IEnumerable<LoginWay> loginWays = null)
    {
        return _apiInvoke.CallAsync<AuthValidatePhoneResponse>("auth.validatePhone", new()
        {
            { "phone", phone },
            { "sid", sid },
            { "supported_ways", loginWays },
            { "flow_type", "tg_flow" },
            { "allow_callreset", allowCallReset }
        });
    }

    

    public async Task<string> connect_code_auth(string token, string uuid)
    {
        try
        {
    
            using (var client = new HttpClient())
            {
                // Финальный обмен super_app_token → access_token (веб-поток VK ID).
                // Точные параметры из реального запроса браузера:
                //   POST https://login.vk.ru/?act=connect_code_auth
                //   token=<super_app_token>, uuid, app_id=2274003,
                //   oauth_response_type=silent_token, to=aHR0cHM6Ly92ay5ydS8= (https://vk.ru/)
                var parameters = new Dictionary<string, string>
            {
                { "token", token },
                { "uuid", uuid },
                { "version", "1" },
                { "app_id", VkAuthConfig.QrClientIdString },
                { "flow_start_state", "" },
                { "is_external_carousel", "" },
                { "oauth_version", "" },
                { "sid", "" },
                { "oauth_force_hash", "0" },
                { "is_registration", "0" },
                { "oauth_response_type", "silent_token" },
                { "vkid_oauth_hash", "" },
                { "is_oauth_migrated_flow", "0" },
                { "oauth_state", "" },
                { "to", "aHR0cHM6Ly92ay5ydS8=" }
            };
           

                var content = new FormUrlEncodedContent(parameters);
                client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/58.0.3029.110 Safari/537.3");
                client.DefaultRequestHeaders.Add("Origin", "https://id.vk.ru");
                var response = await client.PostAsync("https://login.vk.ru/?act=connect_code_auth", content);
                response.EnsureSuccessStatusCode();
                var str = await response.Content.ReadAsStringAsync();



                System.Diagnostics.Debug.WriteLine($"=== connect_code_auth (RAW RESPONSE) === {str}");

                JObject jo = JObject.Parse(str);

                // Структура ответа (см. реальный веб-поток VK ID):
                // { "type":"okay",
                //   "data": { "response_type":"auth_token", "auth_info":{...},
                //             "token":"...", "ttl":600, "hash":"..." },
                //   "access_token": "vk1.a...." }
                // access_token лежит В КОРНЕ, а не внутри data!
                var accessToken = jo["access_token"]?.ToString()
                                  ?? jo["data"]?["access_token"]?.ToString();

                if (string.IsNullOrEmpty(accessToken))
                {
                    System.Diagnostics.Debug.WriteLine("=== connect_code_auth: access_token отсутствует в ответе ===");
                    return null;
                }

                // next_step_url есть не всегда (например, для веб-потока QR его может не быть).
                // Если он присутствует — делаем завершающий запрос, но не считаем его обязательным.
                var nextUrl = jo["data"]?["next_step_url"]?.ToString();
                if (!string.IsNullOrEmpty(nextUrl))
                {
                    try
                    {
                        var nextResponse = await client.GetAsync(nextUrl);
                        nextResponse.EnsureSuccessStatusCode();
                    }
                    catch (System.Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"[AuthCategory] connect_code_auth: next_step_url не выполнен: {ex.Message}");
                    }
                }

                return accessToken;
            }
        }
        catch (System.Exception ex)
        {
            // Логирование ошибки
            return null;
        }
    }

    /// <summary>
    /// Запрашивает QR-код для входа. В оригинале (декомпилированное приложение VK)
    /// вызывается штатным способом <c>auth.getAuthCode</c> через API-invoke, где
    /// <c>v</c>/<c>lang</c>/<c>device_id</c> добавляются автоматически, а anonymous_token
    /// передаётся параметром. Возвращает <c>auth_code</c>, <c>auth_hash</c>,
    /// <c>auth_hash_token</c>, <c>auth_url</c>, <c>qr_code_url</c>.
    /// </summary>
    public async Task<AuthCodeResponse> GetAuthCodeAsync(string deviceName, bool forceRegenerate = true)
    {
        try
        {
            // Анонимный токен обязателен: без него VK вернёт error.
            // QR-веб-поток (VK ID) использует client_id = 2274003, поэтому и anonymous_token
            // должен быть получен для него же (внутри токена "app_id":2274003).
            string token = _anonToken ?? await GetAnonTokenAsync(VkAuthConfig.QrClientId);

            if (string.IsNullOrEmpty(token))
                throw new InvalidOperationException("Не удалось получить анонимный токен VK для QR-входа.");

            // Точный набор параметров веб-потока VK ID (см. реальный запрос браузера):
            //   POST auth.getAuthCode?v=5.280&client_id=2274003
            //   body: device_name, auth_code_flow=0, verification_hash=, force_regenerate,
            //         anonymous_token, is_switcher_flow=
            var response = await _apiInvoke.CallAsync<AuthCodeResponse>(
                $"auth.getAuthCode?v={VkAuthConfig.QrApiVersion}&client_id={VkAuthConfig.QrClientIdString}", new()
            {
                { "anonymous_token", token },
                { "device_name", string.IsNullOrEmpty(deviceName) ? "Windows NT 10.0; Win64; x64" : deviceName },
                { "auth_code_flow", 0 },
                { "verification_hash", string.Empty },
                { "force_regenerate", forceRegenerate },
                { "is_switcher_flow", string.Empty }
            }, true);

            if (response is null)
                throw new InvalidOperationException("VK не вернул данные для QR-кода.");

            System.Diagnostics.Debug.WriteLine($"[AuthCategory] getAuthCode: auth_code={response.AuthCode}, " +
                              $"auth_hash={(string.IsNullOrEmpty(response.AuthHash) ? "нет" : "есть")}, " +
                              $"auth_url={(string.IsNullOrEmpty(response.AuthUrl) ? "нет" : "есть")}");

            response.Token = token;

            return response;
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AuthCategory] Ошибка GetAuthCodeAsync: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Проверяет статус QR-кода по <c>auth_code</c> (в оригинале — <c>auth.getAuthCodeStatus</c>).
    /// Используется для поллинга подтверждения входа.
    /// <para>
    /// В декомпилированном приложении VK (<c>em7.g</c>) к запросу добавляется
    /// <c>anonymous_token</c>, если он получен, иначе <c>client_id</c>+<c>client_secret</c>.
    /// Поэтому при отсутствии анонимного токена получаем его заранее.
    /// При подтверждении (status == 2) ответ содержит <c>access_token</c> и <c>user_id</c>.
    /// </para>
    /// </summary>
    public async Task<AuthCheckResponse> GetAuthCodeStatusAsync(string authCode)
    {
        // Гарантируем наличие анонимного токена — иначе VK вернёт "token required".
        if (string.IsNullOrEmpty(_anonToken))
            _anonToken = await GetAnonTokenAsync();

        return await _apiInvoke.CallAsync<AuthCheckResponse>("auth.getAuthCodeStatus", new()
        {
            { "auth_code", authCode },
            { "anonymous_token", _anonToken }
        }, true);
    }

    /// <summary>
    /// Отправляет код, который пользователь видит на телефоне, на проверку
    /// (<c>auth.validateAuthCode</c>). Вызывается с десктопа после сканирования QR.
    /// <para>
    /// Точный вызов веб-потока VK ID:
    /// <c>POST auth.validateAuthCode?v=5.280&client_id=2274003</c>
    /// с <c>auth_hash</c>, <c>validation_code</c> и <c>anonymous_token</c>.
    /// Ответ: <c>{"response":{"status":0}}</c> — успех, <c>{"status":1}</c> — неверный код.
    /// </para>
    /// </summary>
    public async Task<AuthCheckResponse> ValidateAuthCodeAsync(string authHash, string validationCode)
    {
        if (string.IsNullOrEmpty(_anonToken))
            _anonToken = await GetAnonTokenAsync(VkAuthConfig.QrClientId);

        System.Diagnostics.Debug.WriteLine($"=== auth.validateAuthCode (REQUEST) auth_hash={authHash}, code={validationCode} ===");

        var result = await _apiInvoke.CallAsync<AuthCheckResponse>(
            $"auth.validateAuthCode?v={VkAuthConfig.QrApiVersion}&client_id={VkAuthConfig.QrClientIdString}", new()
        {
            { "auth_hash", authHash },
            { "validation_code", validationCode },
            { "access_token", _anonToken }
        }, true);

        System.Diagnostics.Debug.WriteLine($"=== auth.validateAuthCode (RESULT) status={result?.Status} ===");

        return result;
    }

    /// <summary>
    /// Проверяет статус подтверждения QR-кода веб-потоком (<c>auth.checkAuthCode</c>).
    /// Используется, пока пользователь ещё не авторизован (в отличие от
    /// <c>auth.getAuthCodeStatus</c>, который требует уже авторизованного клиента и
    /// возвращает "Access denied" для гостя).
    /// <para>
    /// Совпадает с реальным веб-запросом VK ID:
    /// <c>POST auth.checkAuthCode</c> с <c>auth_hash</c>, <c>web_auth=1</c> и
    /// <c>anonymous_token</c>. При подтверждении ответ содержит <c>access_token</c>.
    /// </para>
    /// </summary>
    public async Task<AuthCheckResponse> CheckAuthCodeAsync(string authHash, string token)
    {
        // Если токен не передан — берём/получаем анонимный (иначе VK вернёт "token required").
        if (string.IsNullOrEmpty(token))
        {
            if (string.IsNullOrEmpty(_anonToken))
                _anonToken = await GetAnonTokenAsync(VkAuthConfig.QrClientId);

            token = _anonToken;
        }

        System.Diagnostics.Debug.WriteLine($"=== auth.checkAuthCode (REQUEST) auth_hash={authHash}, anon={(string.IsNullOrEmpty(token) ? "нет" : "есть")} ===");

        // Точный вызов веб-потока: auth.checkAuthCode?v=5.280&client_id=2274003
        var result = await _apiInvoke.CallAsync<AuthCheckResponse>(
            $"auth.checkAuthCode?v={VkAuthConfig.QrApiVersion}&client_id={VkAuthConfig.QrClientIdString}", new()
        {
            { "auth_hash", authHash },
            { "web_auth", 1 },
            { "anonymous_token", token }
        }, true);

        System.Diagnostics.Debug.WriteLine($"=== auth.checkAuthCode (RESULT) status={result?.Status}, " +
                                            $"super_app_token={(string.IsNullOrEmpty(result?.super_app_token) ? "нет" : "есть")}, " +
                                            $"access_token={(string.IsNullOrEmpty(result?.access_token) ? "нет" : "есть")}, " +
                                            $"user_id={result?.userID} ===");

        return result;
    }

    public async Task<TokenInfo> RefreshTokensAsync(string oldToken, string exchangeToken)
    {
        var response = await _apiInvoke.CallAsync<AuthRefreshTokensResponse>("auth.refreshTokens", new()
        {
            { "exchange_tokens", exchangeToken },
            { "scope", "all" },
            {"initiator", "expired_token"},
            {"active_index", 0},
            { "api_id", VkAuthConfig.AppId },
            { "client_id", VkAuthConfig.AppId },
            { "client_secret", VkAuthConfig.ClientSecret },
        }, true);
        
        return response.Success.Count > 0 ? response.Success[0].AccessToken : null;
    }
    
    /// <summary>
    /// Обновление токенов через OAuth endpoint, используемый в мобильном приложении VK
    /// </summary>
    /// <param name="refreshToken">Токен для обновления</param>
    /// <param name="deviceId">Идентификатор устройства</param>
    /// <returns>Новые токены доступа</returns>
    public async Task<VkConnectResponse> RefreshTokenAsync(string refreshToken, string deviceId)
    {
        var parameters = new VkParameters
        {
            { "device_id", deviceId },
            { "device_os", "android" },
            { "grant_type", "refresh_token" },
            { "refresh_token", refreshToken }
        };

        var response = await _restClient.PostAsync(VkAuthConfig.RefreshTokenUri, parameters, Encoding.UTF8);
        
        var obj = VkErrors.IfErrorThrowException(response.Value ?? response.Message);
        VkAuthErrors.IfErrorThrowException(obj);

        return obj.ToObject<VkConnectResponse>();
    }

    public Task<ExchangeTokenResponse> GetExchangeToken(UsersFields fields = null)
    {
        return _apiInvoke.CallAsync<ExchangeTokenResponse>("execute.getUserInfo", new()
        {
            { "func_v", 30 },
            { "androidVersion", 32 },
            { "androidManufacturer", "Music M" },
            { "androidModel", "Music M" },
            { "needExchangeToken", true },
            { "fields", fields }
        });
    }

    public async Task<PasskeyBeginResponse> BeginPasskeyAsync(string sid)
    {
        var response = await _restClient.PostAsync(new("https://api.vk.ru/oauth/passkey_begin"), new VkParameters
        {
            { "sid", sid },
            { "anonymous_token", _tokenStore.Token },
            { "v", _versionManager.Version },
            { "https", true }
        }, Encoding.UTF8);

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
        };
        
        return System.Text.Json.JsonSerializer.Deserialize<PasskeyBeginResponse>(response.Value, options);
    }
}
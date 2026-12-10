using System;

namespace VkNet.AudioBypassService.Utils;

/// <summary>
/// Единый конфиг авторизации, значения которого взяты строго из декомпилированного
/// официального Android-приложения VK (см. C:\MediaGet\vkdek\VK_AUTH_FLOW.md).
///
/// Источники значений:
///  - api_id / client_id  = 2274003            -> AndroidManifest.xml (meta-data api_id / com.vk.sdk.APP_ID)
///  - client_secret       = hHbZxrka2uZ6jB1inYsH -> AndroidManifest.xml (meta-data api_secret)
///  - api version         = 5.291               -> xsna/d14.d(), xsna/v350.d(), xsna/t350.d()
///  - oauth host          = api.vk.ru           -> xsna/l0q.b()
///  - token endpoint      = https://api.vk.ru/oauth/token -> xsna/l0q (oauth-хост + "/oauth/token")
///  - oauth2 endpoint     = https://id.vk.ru/oauth2/auth -> xsna/b06, xsna/cp (f0t0)
///  - anonym token        = https://api.vk.ru/oauth/get_anonym_token -> xsna/zi3
///  - redirect scheme     = vk2274003           -> AndroidManifest.xml
/// </summary>
public static class VkAuthConfig
{
    /// <summary>app_id / client_id / api_id официального Android-клиента VK.</summary>
    public const ulong AppId = 2274003;

    /// <summary>app_id / client_id / api_id официального Android-клиента VK (строкой).</summary>
    public const string AppIdString = "2274003";

    /// <summary>client_secret / api_secret официального Android-клиента VK.</summary>
    public const string ClientSecret = "hHbZxrka2uZ6jB1inYsH";

    // -------- QR web-flow (VK ID) --------
    //
    // QR-вход по коду идёт через веб-поток VK ID (id.vk.ru) и использует ДРУГОЙ app_id,
    // чем мобильный OAuth: client_id = 2274003 (супер-приложение/VK Me). Это видно из
    // реального запроса браузера:
    //   POST https://api.vk.ru/method/auth.getAuthCode?v=5.280&client_id=2274003
    // а anonymous_token содержит внутри "app_id":2274003.
    // auth_url из ответа имеет вид https://qr.vk.ru/ca?q=<auth_code> — именно он кодируется в QR.

    /// <summary>client_id веб-потока QR-входа (супер-приложение VK).</summary>
    public const ulong QrClientId = 2274003;

    /// <summary>client_id веб-потока QR-входа (строкой).</summary>
    public const string QrClientIdString = "2274003";

    /// <summary>Версия API, используемая веб-потоком QR-входа (VK ID).</summary>
    public const string QrApiVersion = "5.280";

    /// <summary>Версия API, используемая рантаймом приложения VK.</summary>
    public const string ApiVersion = "5.291";

    /// <summary>Версия API, зашитая в VKApiConfig SDK (для методов через SDK).</summary>
    public const string SdkApiVersion = "5.131";

    /// <summary>Базовый домен.</summary>
    public const string BaseDomain = "vk.ru";

    /// <summary>Хост API.</summary>
    public const string ApiHost = "api.vk.ru";

    /// <summary>Хост OAuth (старый).</summary>
    public const string OAuthHost = "api.vk.ru/oauth";

    /// <summary>Схема редиректа (custom tab scheme) официального клиента.</summary>
    public const string RedirectScheme = "vk2274003";

    /// <summary>redirect_uri официального Android-клиента.</summary>
    public const string RedirectUri = "vk2274003://vk.ru/blank.html";

    // -------- Endpoints --------

    /// <summary>Основной auth-endpoint мобильного приложения (обмен пароля/внешнего кода).</summary>
    ///
    /// Путь из декомпиляции официального приложения:
    ///   xsna/k46: super(xgb.b("https://", host, "/token"), ...) — где host =
    ///             sm21.f.d = debugOAuthTokenHost = l0q.getOauthHost() = "api.vk.ru/oauth"
    ///             (см. epe1.a: this.e = getOauthHost; l0q.d: "api."+sza1.b+"/oauth").
    /// Значит полный URL = https://api.vk.ru/oauth/token (С /oauth/!).
    ///
    /// ВАЖНО: параметры передаются В ТЕЛЕ как application/x-www-form-urlencoded
    /// (xsna/em7.i: okhttp RequestBody из query-строки с этим content-type),
    /// а НЕ в query string URL.
    public const string TokenEndpoint = "https://api.vk.ru/oauth/token";

    /// <summary>Синоним <see cref="TokenEndpoint"/> (историческое имя).</summary>
    public const string SuperAppTokenEndpoint = TokenEndpoint;

    /// <summary>VK ID OAuth2 endpoint (authorization_code / refresh_token / PKCE).</summary>
    public const string OAuth2Endpoint = "https://id.vk.ru/oauth2/auth";

    /// <summary>VK ID web-auth endpoint (Passkey / WebAuthn).</summary>
    public const string VkIdAuthEndpoint = "https://id.vk.ru/auth";

    /// <summary>Получение анонимного токена.</summary>
    public const string AnonymTokenEndpoint = "https://api.vk.ru/oauth/get_anonym_token";

    /// <summary>Endpoint обновления токенов (мобильный flow).</summary>
    public const string RefreshTokenEndpoint = "https://api.vk.ru/oauth/token";

    // -------- Идентификация клиента (User-Agent) --------
    //
    // VK отдаёт блоки каталога (catalog.getSection) или блок «приложение устарело»
    // в зависимости от версии приложения в User-Agent. Значение берётся из
    // com/vk/core/apps/BuildInfo (декомпиляция официального VK):
    //   BuildInfo.a() == BuildInfo.d + '-' + BuildInfo.e
    // где d — versionName, e — versionCode.
    //
    // versionCode 99999 — специальное значение «девелоперской» сборки: для него
    // VK не считает клиент устаревшим (в оригинале BuildInfo.e == 99999 трактуется
    // как debug/dev, см. xsna/hi3, xsna/vz0, xsna/yz3).

    /// <summary>versionName официального клиента VK (BuildInfo.d).</summary>
    public const string AppVersionName = "8.154";

    /// <summary>versionCode официального клиента VK (BuildInfo.e).</summary>
    public const int AppVersionCode = 99999;

    /// <summary>
    /// Полная строка версии клиента в формате VK: <c>versionName-versionCode</c>
    /// (эквивалент <c>BuildInfo.a()</c>). Используется в User-Agent.
    /// </summary>
    public static string AppVersionString => $"{AppVersionName}-{AppVersionCode}";

    // -------- Вспомогательные --------

    /// <summary>URI основного auth-endpoint.</summary>
    public static Uri TokenUri => new(TokenEndpoint);

    /// <summary>URI VK ID OAuth2 endpoint.</summary>
    public static Uri OAuth2Uri => new(OAuth2Endpoint);

    /// <summary>URI получения анонимного токена.</summary>
    public static Uri AnonymTokenUri => new(AnonymTokenEndpoint);

    /// <summary>URI обновления токенов.</summary>
    public static Uri RefreshTokenUri => new(RefreshTokenEndpoint);
}

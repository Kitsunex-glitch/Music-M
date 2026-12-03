using System;
using System.Collections.Generic;
using System.Text.Json;
using VK_UI3.DB;

namespace VK_UI3.Services.Yandex
{
    /// <summary>
    /// Хранит сессию Яндекс.Музыки в виде cookie (Session_id, sessionid2, yandex_login и т.д.).
    /// <para>
    /// ВАЖНО: веб-версия music.yandex.ru ходит в api.music.yandex.net не через
    /// <c>Authorization: OAuth</c>, а через cookie сессии домена <c>.yandex.ru</c>.
    /// Поэтому после логина в WebView2 мы забираем cookie и передаём их в HTTP-клиент
    /// так же, как это делает сайт.
    /// </para>
    /// <para>
    /// Набор cookie хранится как JSON в таблице настроек. Отдельный OAuth-токен
    /// (если когда-нибудь понадобится) можно передать через <see cref="SetOAuthToken"/>.
    /// </para>
    /// </summary>
    public class YandexAuthService
    {
        private const string CookieSettingKey = "YandexSessionCookies";
        private const string LoginSettingKey = "YandexLogin";
        private const string UidSettingKey = "YandexMultiAuthUid";
        private const string OAuthSettingKey = "YandexOAuthToken";

        private readonly object _lock = new();
        private Dictionary<string, string> _cookies;
        private string _login;
        private string _uid;
        private string _oauthToken;
        private bool _loaded;

        public event EventHandler SessionChanged;

        /// <summary>Есть ли сохранённая cookie-сессия (или OAuth-токен).</summary>
        public bool IsAuthorized
        {
            get
            {
                EnsureLoaded();
                lock (_lock)
                {
                    return HasSessionCookies() || !string.IsNullOrWhiteSpace(_oauthToken);
                }
            }
        }

        public string Login
        {
            get { EnsureLoaded(); lock (_lock) return _login; }
        }

        /// <summary>UID для заголовка x-yandex-music-multi-auth-user-id.</summary>
        public string MultiAuthUid
        {
            get { EnsureLoaded(); lock (_lock) return _uid; }
        }

        /// <summary>Снимок cookie (копия).</summary>
        public IReadOnlyDictionary<string, string> GetCookies()
        {
            EnsureLoaded();
            lock (_lock)
            {
                return _cookies == null
                    ? new Dictionary<string, string>()
                    : new Dictionary<string, string>(_cookies, StringComparer.OrdinalIgnoreCase);
            }
        }

        /// <summary>Строка Cookie для заголовка HTTP.</summary>
        public string GetCookieHeader()
        {
            var cookies = GetCookies();
            if (cookies.Count == 0)
                return null;

            var parts = new List<string>(cookies.Count);
            foreach (var kv in cookies)
                parts.Add($"{kv.Key}={kv.Value}");

            return string.Join("; ", parts);
        }

        public string GetOAuthToken()
        {
            EnsureLoaded();
            lock (_lock)
                return _oauthToken;
        }

        /// <summary>Значение заголовка Authorization, если задан OAuth-токен.</summary>
        public string GetAuthorizationHeader()
        {
            var token = GetOAuthToken();
            return string.IsNullOrWhiteSpace(token) ? null : "OAuth " + token;
        }

        /// <summary>
        /// Сохраняет cookie сессии из WebView2 (домен .yandex.ru / music.yandex.ru).
        /// </summary>
        public void SaveCookies(IEnumerable<KeyValuePair<string, string>> cookies)
        {
            if (cookies == null)
                return;

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in cookies)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null)
                    continue;

                // Пропускаем мусорные/технические cookie, которые не нужны для API.
                if (kv.Key.StartsWith("_ym", StringComparison.OrdinalIgnoreCase))
                    continue;

                map[kv.Key] = kv.Value;
            }

            string login = null;
            string uid = null;
            if (map.TryGetValue("yandex_login", out var l))
                login = l;

            // UID аккаунта музыки хранится в cookie L (в зашифрованном виде), а
            // для заголовка x-yandex-music-multi-auth-user-id он нужен открытым.
            // Если cookie L нет — UID уточняется отдельным запросом /account/about.
            if (map.TryGetValue("yandexuid", out var yu))
                uid = null; // yandexuid — не music uid, не используем

            lock (_lock)
            {
                _cookies = map;
                _login = login ?? _login;
                _uid = uid ?? _uid;
            }

            TryPersist();
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Сохраняет OAuth-токен (запасной путь).</summary>
        public void SetOAuthToken(string token)
        {
            var normalized = NormalizeToken(token);
            if (string.IsNullOrWhiteSpace(normalized))
                return;

            lock (_lock)
                _oauthToken = normalized;

            TryPersist();
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Обновляет UID/логин после проверки сессии.</summary>
        public void UpdateUserInfo(string login, string uid)
        {
            lock (_lock)
            {
                if (!string.IsNullOrWhiteSpace(login))
                    _login = login;
                if (!string.IsNullOrWhiteSpace(uid))
                    _uid = uid;
            }

            TryPersist();
        }

        /// <summary>Удаляет сессию.</summary>
        public void SignOut()
        {
            lock (_lock)
            {
                _cookies = null;
                _login = null;
                _uid = null;
                _oauthToken = null;
                _loaded = true;
            }

            try
            {
                SettingsTable.RemoveSetting(CookieSettingKey);
                SettingsTable.RemoveSetting(LoginSettingKey);
                SettingsTable.RemoveSetting(UidSettingKey);
                SettingsTable.RemoveSetting(OAuthSettingKey);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[YandexAuthService] Ошибка очистки: {ex.Message}");
            }

            SessionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Нормализует токен (снимает префикс "OAuth ", "oauth_token=").</summary>
        public static string NormalizeToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var value = raw.Trim().Trim('"');

            if (value.StartsWith("OAuth ", StringComparison.OrdinalIgnoreCase))
                value = value.Substring("OAuth ".Length).Trim();

            if (value.StartsWith("oauth_token=", StringComparison.OrdinalIgnoreCase))
                value = value.Substring("oauth_token=".Length);

            if (value.StartsWith("token=", StringComparison.OrdinalIgnoreCase))
                value = value.Substring("token=".Length);

            var amp = value.IndexOf('&');
            if (amp >= 0)
                value = value.Substring(0, amp);

            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        private bool HasSessionCookies()
        {
            if (_cookies == null || _cookies.Count == 0)
                return false;

            return _cookies.ContainsKey("Session_id") || _cookies.ContainsKey("sessionid2");
        }

        private void EnsureLoaded()
        {
            lock (_lock)
            {
                if (_loaded)
                    return;
                _loaded = true;
            }

            try
            {
                var json = SettingsTable.GetSetting(CookieSettingKey)?.settingValue;
                var login = SettingsTable.GetSetting(LoginSettingKey)?.settingValue;
                var uid = SettingsTable.GetSetting(UidSettingKey)?.settingValue;
                var oauth = SettingsTable.GetSetting(OAuthSettingKey)?.settingValue;

                Dictionary<string, string> cookies = null;
                if (!string.IsNullOrWhiteSpace(json))
                {
                    try
                    {
                        cookies = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                    }
                    catch (JsonException ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[YandexAuthService] Не удалось разобрать cookie: {ex.Message}");
                    }
                }

                lock (_lock)
                {
                    _cookies = cookies;
                    _login = login;
                    _uid = uid;
                    _oauthToken = NormalizeToken(oauth);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[YandexAuthService] Ошибка чтения сессии: {ex.Message}");
            }
        }

        private void TryPersist()
        {
            try
            {
                lock (_lock)
                {
                    if (_cookies != null && _cookies.Count > 0)
                        SettingsTable.SetSetting(CookieSettingKey, JsonSerializer.Serialize(_cookies));

                    if (!string.IsNullOrWhiteSpace(_login))
                        SettingsTable.SetSetting(LoginSettingKey, _login);

                    if (!string.IsNullOrWhiteSpace(_uid))
                        SettingsTable.SetSetting(UidSettingKey, _uid);

                    if (!string.IsNullOrWhiteSpace(_oauthToken))
                        SettingsTable.SetSetting(OAuthSettingKey, _oauthToken);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[YandexAuthService] Ошибка сохранения сессии: {ex.Message}");
            }
        }
    }
}

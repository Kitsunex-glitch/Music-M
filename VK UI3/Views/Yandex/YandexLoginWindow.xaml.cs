using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Web.WebView2.Core;
using VK_UI3.Helpers;
using VK_UI3.Services.Yandex;
using Windows.Graphics;

namespace VK_UI3.Views.Yandex
{
    /// <summary>
    /// Окно входа в Яндекс через WebView2.
    /// <para>
    /// Сценарий (как у веб-версии):
    /// <list type="number">
    /// <item>passport.yandex.ru/auth — пользователь вводит логин/пароль;</item>
    /// <item>после редиректа на music.yandex.ru забираем cookie домена .yandex.ru;</item>
    /// <item>сохраняем Session_id / sessionid2 / yandex_login и проверяем /account/about.</item>
    /// </list>
    /// OAuth-токен НЕ используется: сайт авторизует API cookie-сессией.
    /// </para>
    /// </summary>
    public sealed partial class YandexLoginWindow : Window
    {
        // client_id музыкального приложения (из AndroidManifest.xml:1378 оригинала).
        private const string MusicClientId = "23cabbbdc6cd418abb4b39c32c41195d";

        // OAuth implicit flow как в оригинале (Passport w0.l()):
        // oauth.yandex.ru/authorize?client_id=...&response_type=token -> #access_token=...
        private const string AuthUrl =
            "https://oauth.yandex.ru/authorize?response_type=token&client_id=" + MusicClientId +
            "&origin=yandex_music";

        // Fallback: обычный логин Passport с возвратом на сайт (cookie-сессия).
        private const string CookieAuthUrl =
            "https://passport.yandex.ru/auth?mode=add-user&retpath=https%3A%2F%2Fmusic.yandex.ru%2F";

        private const string MusicHost = "music.yandex.ru";
        private const string OAuthHost = "oauth.yandex.ru";

        private readonly YandexAuthService _authService;
        private readonly TaskCompletionSource<bool> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private bool _coreReady;
        private bool _saved;
        private bool _closed;
        private bool _busy;

        /// <summary>true — cookie-сессия сохранена и проверена.</summary>
        public Task<bool> Completion => _completion.Task;

        public YandexLoginWindow(YandexAuthService authService)
        {
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));

            InitializeComponent();
            Title = "Вход в Яндекс.Музыку";

            try
            {
                var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
                const int width = 540;
                const int height = 780;
                var x = area.WorkArea.X + (area.WorkArea.Width - width) / 2;
                var y = area.WorkArea.Y + (area.WorkArea.Height - height) / 2;
                AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
            }
            catch
            {
                // Позиционирование не критично.
            }

            Closed += YandexLoginWindow_Closed;

            if (Content is FrameworkElement root)
                root.Loaded += (_, _) => _ = InitializeWebViewAsync();
            else
                _ = InitializeWebViewAsync();
        }

        private async Task InitializeWebViewAsync()
        {
            if (_coreReady || _closed)
                return;

            try
            {
                var userDataFolder = AppDataPaths.GetFolder("WebView2-Yandex");
                var environment = await WebView2EnvironmentProvider.GetEnvironmentAsync(userDataFolder);

                if (_closed)
                    return;

                await WebView.EnsureCoreWebView2Async(environment);
                if (_closed)
                    return;

                _coreReady = true;

                var core = WebView.CoreWebView2;
                var settings = core.Settings;
                settings.AreDevToolsEnabled = true;
                settings.AreDefaultScriptDialogsEnabled = true;
                settings.IsPasswordAutosaveEnabled = true;
                settings.IsGeneralAutofillEnabled = true;
                settings.IsStatusBarEnabled = false;

                core.NavigationStarting += Core_NavigationStarting;
                core.NavigationCompleted += Core_NavigationCompleted;

                core.Navigate(AuthUrl);
            }
            catch (Exception ex)
            {
                SetStatus($"Не удалось запустить WebView2: {ex.Message}", isError: true);
                LoadingRing.IsActive = false;
            }
        }

        private void Core_NavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            LoadingRing.IsActive = true;
            SetStatus("Загрузка…");
        }

        private async void Core_NavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            LoadingRing.IsActive = false;

            if (!e.IsSuccess)
            {
                // ConnectionAborted при редиректах Passport — нормальное явление.
                if (e.WebErrorStatus != CoreWebView2WebErrorStatus.ConnectionAborted &&
                    e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                {
                    SetStatus($"Ошибка загрузки страницы ({e.WebErrorStatus})", isError: true);
                }
                return;
            }

            await TrySaveSessionAsync();
        }

        /// <summary>
        /// Проверяет URL на наличие OAuth-токена (как в оригинале) или cookie-сессии.
        /// Приоритет: <c>access_token</c> из фрагмента/квери oauth.yandex.ru.
        /// </summary>
        private async Task TrySaveSessionAsync()
        {
            if (_closed || _saved || _busy)
                return;

            var core = WebView.CoreWebView2;
            if (core == null)
                return;

            var url = core.Source;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return;

            // 1) OAuth implicit flow: токен приходит в #access_token=... или ?access_token=...
            var token = ExtractAccessToken(url);
            if (!string.IsNullOrWhiteSpace(token))
            {
                await SaveOAuthTokenAsync(token);
                return;
            }

            // 2) Fallback: cookie-сессия после логина на music.yandex.ru
            var isMusic = uri.Host.EndsWith(MusicHost, StringComparison.OrdinalIgnoreCase);
            if (!isMusic)
                return;

            await TrySaveCookieSessionAsync();
        }

        private async Task SaveOAuthTokenAsync(string token)
        {
            _busy = true;
            try
            {
                SetStatus("Токен получен. Проверяем…");
                _authService.SetOAuthToken(token);

                using var api = new YandexMusicApi(_authService);
                var profile = await api.GetAccountAsync();

                _authService.UpdateUserInfo(profile.DisplayName ?? _authService.Login, profile.Uid);

                _saved = true;
                _completion.TrySetResult(true);
                Close();
            }
            catch (YandexApiException apiEx)
            {
                SetStatus($"Токен сохранён, но проверка не прошла ({apiEx.StatusCode}): {apiEx.Message}", isError: true);
            }
            catch (Exception ex)
            {
                SetStatus($"Ошибка проверки токена: {ex.Message}", isError: true);
            }
            finally
            {
                _busy = false;
            }
        }

        private async Task TrySaveCookieSessionAsync()
        {
            _busy = true;
            try
            {
                var cookies = await CollectCookiesAsync();
                var hasSession = cookies.Any(c => c.Key == "Session_id" || c.Key == "sessionid2");
                if (!hasSession)
                {
                    SetStatus("Вход ещё не выполнен. Введите логин и пароль Яндекса.");
                    return;
                }

                SetStatus("Сессия найдена. Сохраняем и проверяем…");
                _authService.SaveCookies(cookies);

                using var api = new YandexMusicApi(_authService);
                var profile = await api.GetAccountAsync();

                _authService.UpdateUserInfo(profile.DisplayName ?? _authService.Login, profile.Uid);

                _saved = true;
                _completion.TrySetResult(true);
                Close();
            }
            catch (YandexApiException apiEx)
            {
                SetStatus($"Сессия сохранена, но проверка не прошла ({apiEx.StatusCode}): {apiEx.Message}", isError: true);
            }
            catch (Exception ex)
            {
                SetStatus($"Ошибка сохранения сессии: {ex.Message}", isError: true);
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>
        /// Достаёт <c>access_token</c> из URL редиректа OAuth
        /// (фрагмент <c>#access_token=...</c> или query <c>?access_token=...</c>).
        /// </summary>
        private static string ExtractAccessToken(string url)
        {
            if (string.IsNullOrEmpty(url))
                return null;

            var fragmentIndex = url.IndexOf('#');
            var queryIndex = url.IndexOf('?');

            var candidates = new List<string>();
            if (fragmentIndex >= 0 && fragmentIndex + 1 < url.Length)
                candidates.Add(url.Substring(fragmentIndex + 1));
            if (queryIndex >= 0)
            {
                var end = fragmentIndex > queryIndex ? fragmentIndex : url.Length;
                if (queryIndex + 1 < end)
                    candidates.Add(url.Substring(queryIndex + 1, end - queryIndex - 1));
            }

            foreach (var candidate in candidates)
            {
                foreach (var pair in candidate.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = pair.IndexOf('=');
                    if (eq <= 0)
                        continue;

                    if (pair.Substring(0, eq).Equals("access_token", StringComparison.OrdinalIgnoreCase))
                        return Uri.UnescapeDataString(pair.Substring(eq + 1));
                }
            }

            return null;
        }

        private async Task<List<KeyValuePair<string, string>>> CollectCookiesAsync()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var manager = WebView.CoreWebView2?.CookieManager;
                if (manager == null)
                    return new List<KeyValuePair<string, string>>();

                // Куки живут на .yandex.ru и на music.yandex.ru — собираем с обоих хостов.
                foreach (var url in new[] { "https://yandex.ru/", "https://music.yandex.ru/" })
                {
                    var cookies = await manager.GetCookiesAsync(url);
                    if (cookies == null)
                        continue;

                    foreach (var c in cookies)
                    {
                        if (!string.IsNullOrWhiteSpace(c.Name) && c.Value != null)
                            result[c.Name] = c.Value;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[YandexLogin] CollectCookies: {ex.Message}");
            }

            return result.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value)).ToList();
        }

        private void ApplyManualCookies_Click(object sender, RoutedEventArgs e)
        {
            var raw = ManualCookieBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                SetStatus("Вставьте OAuth-токен или строку cookie", isError: true);
                return;
            }

            // Если это похоже на токен (нет '=' в начале, либо начинается с y0_/OAuth) — сохраняем как OAuth.
            if (LooksLikeOAuthToken(raw))
            {
                var token = YandexAuthService.NormalizeToken(raw);
                if (string.IsNullOrWhiteSpace(token))
                {
                    SetStatus("Не удалось распознать токен", isError: true);
                    return;
                }

                _authService.SetOAuthToken(token);
                _ = VerifyAndCloseAsync();
                return;
            }

            // Иначе — строка cookie: "Session_id=...; sessionid2=...; yandex_login=..."
            var map = new List<KeyValuePair<string, string>>();
            foreach (var pair in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = pair.Split('=', 2);
                if (parts.Length != 2)
                    continue;
                map.Add(new KeyValuePair<string, string>(parts[0].Trim(), parts[1].Trim()));
            }

            if (map.Count == 0)
            {
                SetStatus("Не удалось разобрать строку cookie", isError: true);
                return;
            }

            _authService.SaveCookies(map);
            _ = VerifyAndCloseAsync();
        }

        private static bool LooksLikeOAuthToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var value = raw.Trim();
            if (value.StartsWith("OAuth ", StringComparison.OrdinalIgnoreCase))
                return true;
            if (value.StartsWith("y0_", StringComparison.Ordinal) ||
                value.StartsWith("oauth_token=", StringComparison.OrdinalIgnoreCase))
                return true;

            // Токен обычно без пробелов и без '='; строка cookie содержит 'name=value'.
            return !value.Contains('=') && !value.Contains(' ') && !value.Contains(';');
        }

        private async Task VerifyAndCloseAsync()
        {
            try
            {
                using var api = new YandexMusicApi(_authService);
                var profile = await api.GetAccountAsync();
                _authService.UpdateUserInfo(profile.DisplayName ?? _authService.Login, profile.Uid);
                _saved = true;
                _completion.TrySetResult(true);
                Close();
            }
            catch (Exception ex)
            {
                SetStatus($"Проверка не прошла: {ex.Message}", isError: true);
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_coreReady && WebView.CoreWebView2.CanGoBack)
                    WebView.CoreWebView2.GoBack();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[YandexLogin] Back: {ex.Message}");
            }
        }

        private void ReloadButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_coreReady)
                    WebView.CoreWebView2.Reload();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[YandexLogin] Reload: {ex.Message}");
            }
        }

        private void ReadTokenButton_Click(object sender, RoutedEventArgs e)
        {
            // Сначала пробуем вытащить токен/сессию из текущего URL, иначе — проверить уже сохранённое.
            _ = TrySaveSessionAsync();
            if (_authService.IsAuthorized)
                _ = VerifyAndCloseAsync();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            _completion.TrySetResult(false);
            Close();
        }

        private void YandexLoginWindow_Closed(object sender, WindowEventArgs args)
        {
            _closed = true;
            _completion.TrySetResult(_saved);

            try
            {
                if (_coreReady && WebView.CoreWebView2 != null)
                {
                    WebView.CoreWebView2.NavigationStarting -= Core_NavigationStarting;
                    WebView.CoreWebView2.NavigationCompleted -= Core_NavigationCompleted;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[YandexLogin] Close cleanup: {ex.Message}");
            }
        }

        private void SetStatus(string text, bool isError = false)
        {
            if (StatusText == null)
                return;

            StatusText.Text = text;
            StatusText.Foreground = isError
                ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.OrangeRed)
                : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        }
    }
}

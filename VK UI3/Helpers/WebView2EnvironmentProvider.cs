using System;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace VK_UI3.Helpers
{
    /// <summary>
    /// Поставщик общего окружения WebView2 для мини-приложений.
    /// <para>
    /// WebView2 не поддерживает создание нескольких окружений на одну и ту же папку
    /// пользовательских данных: повторный <see cref="CoreWebView2Environment.CreateWithOptionsAsync"/>
    /// на ту же папку падает с <c>winrt::hresult_error</c> (0x8007139F / 0x80070057 / 0x80070005),
    /// а это и есть причина падения на <c>EnsureCoreWebView2Async(environment)</c>
    /// при открытии второй вкладки мини-приложения.
    /// </para>
    /// <para>
    /// Поэтому окружение создаётся один раз и кэшируется. Все вкладки используют его,
    /// а также общий профиль — cookies и сессия VK остаются общими для мини-приложений.
    /// </para>
    /// </summary>
    public static class WebView2EnvironmentProvider
    {
        private static readonly object _lock = new();
        private static Task<CoreWebView2Environment> _environmentTask;

        /// <summary>Папка профиля, для которой создано текущее окружение.</summary>
        public static string CurrentUserDataFolder { get; private set; }

        /// <summary>
        /// Возвращает (создаёт при первом обращении) общее окружение WebView2.
        /// Параллельные вызовы получают одно и то же окружение.
        /// </summary>
        public static Task<CoreWebView2Environment> GetEnvironmentAsync(string userDataFolder)
        {
            if (string.IsNullOrWhiteSpace(userDataFolder))
                throw new ArgumentException("Не задана папка данных WebView2", nameof(userDataFolder));

            lock (_lock)
            {
                // Окружение уже создано для этой же папки — переиспользуем.
                if (_environmentTask != null &&
                    string.Equals(CurrentUserDataFolder, userDataFolder, StringComparison.OrdinalIgnoreCase))
                {
                    return _environmentTask;
                }

                CurrentUserDataFolder = userDataFolder;
                _environmentTask = CreateEnvironmentAsync(userDataFolder);
                return _environmentTask;
            }
        }

        private static async Task<CoreWebView2Environment> CreateEnvironmentAsync(string userDataFolder)
        {
            var options = new CoreWebView2EnvironmentOptions();

            try
            {
                return await CoreWebView2Environment.CreateWithOptionsAsync(null, userDataFolder, options);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[WebView2EnvironmentProvider] Не удалось создать окружение в '{userDataFolder}': {ex.GetType().Name}: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Сбрасывает кэш окружения (например, после очистки папки сессии).
        /// Само окружение при этом не уничтожается — это сделает рантайм,
        /// когда освободятся все WebView2, созданные на нём.
        /// </summary>
        public static void Reset()
        {
            lock (_lock)
            {
                _environmentTask = null;
                CurrentUserDataFolder = null;
            }
        }
    }
}

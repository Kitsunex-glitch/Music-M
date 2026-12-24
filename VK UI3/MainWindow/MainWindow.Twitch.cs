using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using VK_UI3.Views.Notification;
using Windows.Win32;
using Windows.Win32.Foundation;
using WinRT.Interop;

namespace VK_UI3
{
    /// <summary>
    /// Логика проверки статуса Twitch-стримеров и показа уведомлений о начале стрима.
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
        #region Twitch Live Status
        /// <summary>
        /// Запускает немедленную проверку статуса стримеров и настраивает периодический опрос раз в час.
        /// </summary>
        private void InitializeTwitchChecking()
        {
            // Гарантируем наличие иконки в трее, чтобы баллон о стриме мог быть показан
            // даже когда окно скрыто в трей или приложение работает в фоне.
            EnsureTrayIcon();

            // Немедленный запрос при запуске приложения
            _ = checkTwitchStatusAsync();

            // Периодический опрос раз в час
            if (_twitchCheckTimer == null)
            {
                _twitchCheckTimer = new Microsoft.UI.Xaml.DispatcherTimer();
                _twitchCheckTimer.Interval = TimeSpan.FromHours(1);
                _twitchCheckTimer.Tick += async (s, e) => await checkTwitchStatusAsync();
                _twitchCheckTimer.Start();
            }
        }

        /// <summary>
        /// Создаёт иконку в системном трее при необходимости, чтобы можно было
        /// показывать ненавязчивый баллон о начале стрима.
        /// </summary>
        private void EnsureTrayIcon()
        {
            try
            {
                CreateTrayIconIfNeeded();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка инициализации иконки в трее: {ex.Message}");
            }
        }

        /// <summary>
        /// Определяет, стоит ли показывать баллон в трее о начале стрима.
        /// Показываем только когда главное окно не на переднем плане (скрыто в трей,
        /// свёрнуто или находится за другими окнами), чтобы не дублировать внутренний
        /// Flyout и не отвлекать от работы/игры.
        /// </summary>
        private bool ShouldShowBalloon()
        {
            try
            {
                var hwnd = WindowNative.GetWindowHandle(this);
                if (hwnd == IntPtr.Zero)
                    return false;

                // Окно свёрнуто (в т.ч. скрыто в трей) — баллон показываем.
                if (IsIconic(hwnd))
                    return true;

                // Окно невидимо (скрыто) — баллон показываем.
                if (!IsWindowVisible(hwnd))
                    return true;

                // Окно видимо, но не является активным (за другими окнами) — баллон показываем.
                return GetForegroundWindow() != hwnd;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка проверки активности окна: {ex.Message}");
                // При ошибке предпочитаем показать баллон (надёжность охвата).
                return true;
            }
        }

        /// <summary>
        /// Проверяет статус всех стримеров и создаёт уведомление для каждого живого,
        /// по которому сегодня ещё не было уведомления.
        /// </summary>
        private async Task checkTwitchStatusAsync()
        {
            try
            {
                using var service = new Helpers.TwitchStatusService();
                var statuses = await service.GetStatusesAsync();
                if (statuses == null)
                    return;

                string today = DateTime.Now.ToString("yyyy-MM-dd");

                foreach (var status in statuses)
                {
                    try
                    {

                        // Логин стримера (используется для уникального ключа и ссылки на стрим)
                        string login = status.Login;
                        if (string.IsNullOrWhiteSpace(login))
                            continue;

                        // Пропускаем, если сегодня по этому стримеру уведомление уже создавалось
                        if (DB.TwitchNotifManager.HasBeenNotified(login, today))
                            continue;

                        // Отмечаем, что по стримеру уже было уведомление сегодня
                        DB.TwitchNotifManager.MarkAsNotified(login, today);

                        CreateTwitchLiveNotification(status);

                        // Показываем ненавязчивый баллон в трее, но только когда окно не
                        // на переднем плане (скрыто/свёрнуто/в фоне) — чтобы не дублировать
                        // внутренний Flyout и не отвлекать от работы/игры.
                        if (ShouldShowBalloon())
                            ShowTwitchBalloon(status);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Ошибка обработки стримера {status.Login ?? status.user}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка проверки статусов Twitch: {ex.Message}");
            }
        }

        /// <summary>
        /// Создаёт отдельное уведомление о том, что стример сейчас в эфире.
        /// </summary>
        private static void CreateTwitchLiveNotification(Helpers.TwitchStreamStatus status)
        {
            string displayName = status.DisplayName;
            string header = $"🔴 {displayName} сейчас в эфире";

            // Отдельный кастомный UI для уведомления о стриме
            var twitchControl = new Views.Notification.TwitchNotifController();
            twitchControl.SetStream(status);

            var notification = new Notification(
                twitchControl,
                header,
                $"Стример {displayName} сейчас в эфире!"
            );
            notification.Type = NotificationType.Standard;
        }

        /// <summary>
        /// Показывает уведомления о том, что стример в эфире: системное Windows-уведомление
        /// (Action Center) и, если оно недоступно, ненавязчивый баллон в системном трее.
        /// </summary>
        private void ShowTwitchBalloon(Helpers.TwitchStreamStatus status)
        {
            try
            {
                string displayName = status.DisplayName;
                string title = $"🔴 {displayName} сейчас в эфире";
                string text = !string.IsNullOrWhiteSpace(status.title)
                    ? status.title
                    : $"Стример {displayName} начал стрим на Twitch";

                // Основной канал — системное уведомление (сохраняется в Action Center,
                // видно даже когда окно скрыто). Если оно недоступно — резерв в виде баллона.
                bool shown = Helpers.TwitchWindowsNotificationService.Show(title, text, status.Login);

                if (!shown)
                {
                    EnsureTrayIcon();
                    _trayIconManager?.ShowBalloon(title, text);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка показа уведомления о стриме: {ex.Message}");
            }
        }
        #endregion
    }
}

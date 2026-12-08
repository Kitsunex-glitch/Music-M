using System;
using System.Diagnostics;
using DevWinUI;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace VK_UI3
{
    /// <summary>
    /// Обёртка над <see cref="DevWinUI.SystemTrayIcon"/> — иконкой в системном трее
    /// с поддержкой WinUI3-разметки (Flyout). Пришла на смену прежней реализации
    /// на Win32 <c>Shell_NotifyIcon</c>.
    ///
    /// Обязанности:
    /// <list type="bullet">
    /// <item>создание и управление видимостью иконки в трее;</item>
    /// <item>показ Flyout меню-плеера при правом клике (содержимое строится фабрикой,
    /// которую задаёт <see cref="MainWindow"/>);</item>
    /// <item>прокидывание события левого клика наружу;</item>
    /// <item>совместимый метод <see cref="ShowBalloon"/> — теперь через системные
    /// Windows-уведомления (Action Center), т.к. у SystemTrayIcon нет баллонов.</item>
    /// </list>
    /// </summary>
    public class TrayIconManager : IDisposable
    {
        /// <summary>Уникальный идентификатор иконки в трее.</summary>
        private const uint TrayIconId = 1;

        private readonly MainWindow _window;
        private SystemTrayIcon _trayIcon;
        private bool _disposed;

        /// <summary>Событие левого клика по иконке трея (обрабатывается в MainWindow).</summary>
        public event EventHandler LeftClick;

        /// <summary>
        /// Фабрика Flyout меню-плеера. Вызывается при каждом правом клике, чтобы
        /// построить свежее содержимое (актуальный трек, состояние воспроизведения).
        /// Если не задана — Flyout не показывается.
        /// </summary>
        public Func<FlyoutBase> ContextFlyoutFactory { get; set; }

        /// <summary>
        /// Создаёт иконку в трее. Использует иконку главного окна
        /// (либо стандартную иконку приложения как fallback).
        /// </summary>
        /// <param name="windowHandle">HWND главного окна (для получения иконки).</param>
        /// <param name="window">Главное окно приложения.</param>
        public TrayIconManager(IntPtr windowHandle, MainWindow window)
        {
            _window = window ?? throw new ArgumentNullException(nameof(window));

            var icon = WindowHelper.GetWindowIcon(windowHandle);
            _trayIcon = new SystemTrayIcon(TrayIconId, icon, "Music M");

            _trayIcon.LeftClick += OnTrayIconLeftClick;
            _trayIcon.RightClick += OnTrayIconRightClick;
            _trayIcon.IsVisible = true;
        }

        /// <summary>Текст всплывающей подсказки иконки.</summary>
        public string Tooltip
        {
            get => _trayIcon?.Tooltip;
            set
            {
                if (_trayIcon != null)
                    _trayIcon.Tooltip = value;
            }
        }

        /// <summary>
        /// Возвращает иконку в трей, если она была скрыта. Безопасно вызывать многократно.
        /// </summary>
        public void ShowTrayIconAgain()
        {
            if (_disposed || _trayIcon == null)
                return;

            try
            {
                _trayIcon.IsVisible = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Ошибка показа иконки в трее: {ex.Message}");
            }
        }

        /// <summary>Скрывает иконку из трея (не удаляя объект).</summary>
        public void HideTrayIcon()
        {
            if (_disposed || _trayIcon == null)
                return;

            try
            {
                _trayIcon.IsVisible = false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Ошибка скрытия иконки в трее: {ex.Message}");
            }
        }

        /// <summary>
        /// Показывает ненавязчивое уведомление пользователю.
        /// Реализовано через системные Windows-уведомления (Action Center), поскольку
        /// <see cref="SystemTrayIcon"/> не поддерживает баллоны-подсказки.
        /// Если системные уведомления недоступны — молча ничего не делает.
        /// </summary>
        public void ShowBalloon(string title, string text)
        {
            if (_disposed)
                return;

            try
            {
                Helpers.TwitchWindowsNotificationService.Show(title, text, null);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Ошибка показа уведомления из трея: {ex.Message}");
            }
        }

        private void OnTrayIconLeftClick(SystemTrayIcon sender, SystemTrayIconEventArgs args)
        {
            LeftClick?.Invoke(this, EventArgs.Empty);
        }

        private void OnTrayIconRightClick(SystemTrayIcon sender, SystemTrayIconEventArgs args)
        {
            // Строим свежий Flyout через фабрику и передаём его SystemTrayIcon,
            // который сам покажет его рядом с иконкой в трее.
            try
            {
                if (ContextFlyoutFactory != null)
                    args.Flyout = ContextFlyoutFactory();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Ошибка построения меню трея: {ex.Message}");
            }
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
                return;
            _disposed = true;

            if (disposing)
            {
                if (_trayIcon != null)
                {
                    _trayIcon.LeftClick -= OnTrayIconLeftClick;
                    _trayIcon.RightClick -= OnTrayIconRightClick;
                    try
                    {
                        _trayIcon.IsVisible = false;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Ошибка удаления иконки из трея: {ex.Message}");
                    }
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        ~TrayIconManager()
        {
            Dispose(false);
        }
    }
}

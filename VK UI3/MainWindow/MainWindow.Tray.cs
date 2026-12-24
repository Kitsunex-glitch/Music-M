using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinRT.Interop;

namespace VK_UI3
{
    /// <summary>
    /// Логика работы с системным треем и скрытием/показом окна в панели задач.
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
        #region Tray and Taskbar

        // Win32 API функции для управления стилями окна.
        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        // Константы стилей
        private const int GWL_EXSTYLE = -20;
        private const uint WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;

        private TrayIconManager _trayIconManager = null;

        public void HideFromTaskbar()
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero)
                return;

            var extendedStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            SetWindowLongPtr(hwnd, GWL_EXSTYLE,
                (IntPtr)(extendedStyle.ToInt64() | WS_EX_TOOLWINDOW));

            ShowWindow(hwnd, 0);
        }

        public void ShowWindowAgain()
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero)
                return;

            // Получаем текущие расширенные стили
            IntPtr extendedStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);

            // Убираем флаг WS_EX_TOOLWINDOW
            extendedStyle = (IntPtr)(extendedStyle.ToInt64() & ~WS_EX_TOOLWINDOW);

            // Опционально: добавляем WS_EX_APPWINDOW для явного указания на показ в панели задач
            extendedStyle = (IntPtr)(extendedStyle.ToInt64() | WS_EX_APPWINDOW);

            // Устанавливаем обновлённые стили
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, extendedStyle);

            var hWnd = WindowNative.GetWindowHandle(this);
            ShowWindow(hWnd, 5); // Показать окно
            _trayIconManager?.HideTrayIcon();
        }

        /// <summary>
        /// Создаёт иконку в трее при необходимости либо возвращает уже скрытую иконку.
        /// Настраивает обработчик левого клика (показать окно) и фабрику меню-плеера
        /// для правого клика.
        /// </summary>
        private void CreateTrayIconIfNeeded()
        {
            if (_trayIconManager == null)
            {
                var hwnd = WindowNative.GetWindowHandle(this);
                if (hwnd == IntPtr.Zero)
                    return;

                _trayIconManager = new TrayIconManager(hwnd, this);
                _trayIconManager.LeftClick += OnTrayIconLeftClick;
                _trayIconManager.ContextFlyoutFactory = BuildTrayContextFlyout;
            }
            else
            {
                _trayIconManager.ShowTrayIconAgain();
            }
        }

        /// <summary>Левый клик по иконке трея — показать и активировать главное окно.</summary>
        private void OnTrayIconLeftClick(object sender, EventArgs e)
        {
            try
            {
                ShowWindowAgain();
                Activate();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка показа окна из трея: {ex.Message}");
            }
        }

        /// <summary>
        /// Строит свежее меню-плеер для показа по правому клику на иконке трея.
        /// Создаёт <see cref="VK_UI3.Views.Tray.TrayPlayerFlyout"/>, подключает его к
        /// состоянию плеера и оборачивает в Flyout.
        /// </summary>
        private Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase BuildTrayContextFlyout()
        {
            var content = new VK_UI3.Views.Tray.TrayPlayerFlyout();
            content.OpenWindowRequested += (s, e) =>
            {
                ShowWindowAgain();
                Activate();
            };
            content.ExitRequested += (s, e) =>
            {
                justClose = true;
                DispatcherQueue.TryEnqueue(() => Application.Current.Exit());
            };

            var flyout = new Flyout
            {
                Content = content,
                Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top
            };

            // Подписываемся на открытие/закрытие, чтобы держать VM в курсе событий
            // плеера только пока меню показано.
            flyout.Opened += (s, e) => content.Attach();
            flyout.Closed += (s, e) => content.Detach();

            return flyout;
        }

        #endregion
    }
}

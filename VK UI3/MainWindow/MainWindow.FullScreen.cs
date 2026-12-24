using System;
using Microsoft.UI.Xaml.Controls;
using VK_UI3.Views.FullScreen;
using VK_UI3.Views.Tabs;

namespace VK_UI3
{
    /// <summary>
    /// Управление отдельным полноэкранным окном плеера и переносом текста песни
    /// между главным окном и плеером.
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
        #region FullScreen player

        /// <summary>Окно полноэкранного плеера сейчас открыто.</summary>
        public bool IsFullScreenPlayerActive => _isFullScreenPlayerActive;

        /// <summary>
        /// Открывает отдельное полноэкранное окно плеера (обложка + управление слева,
        /// текст песни / очередь справа). Главное окно продолжает работать.
        /// </summary>
        public void EnterFullScreenPlayer()
        {
            if (_isFullScreenPlayerActive)
                return;

            _fullScreenController ??= new FullScreenPlayerController();
            _fullScreenController.Exited -= FullScreenController_Exited;
            _fullScreenController.Exited += FullScreenController_Exited;

            _isFullScreenPlayerActive = true;
            _fullScreenController.Enter();
        }

        /// <summary>Закрывает окно полноэкранного плеера и возвращает текст песни в MainView.</summary>
        public void ExitFullScreenPlayer()
        {
            if (!_isFullScreenPlayerActive)
                return;

            _isFullScreenPlayerActive = false;
            _fullScreenController?.Exit();
        }

        private void FullScreenController_Exited(object sender, EventArgs e)
        {
            _isFullScreenPlayerActive = false;

            // Окно плеера закрылось системно (Alt+F4/крестик): переносим его вкладки
            // в главное окно и снимаем оболочку с регистрации, если контроллер этого
            // не сделал. Реестр сам вернёт активность главному окну.
            var fullScreenShell = TabShellRegistry.FullScreen;
            if (fullScreenShell != null)
            {
                TabShellRegistry.TransferFullScreenTabsToMain();
                TabShellRegistry.Unregister(fullScreenShell);
            }

            ShellState.ResetToMain();

            if (_fullScreenController != null)
                _fullScreenController.Exited -= FullScreenController_Exited;
        }

        /// <summary>Переносит LyricsPage из MainView в окно полноэкранного плеера.</summary>
        internal bool AttachLyricsToFullScreen(ContentControl host)
        {
            return _fullScreenController?.AttachLyrics(host) ?? false;
        }

        /// <summary>Возвращает LyricsPage из окна полноэкранного плеера в MainView.</summary>
        internal void DetachLyricsFromFullScreen(ContentControl host)
        {
            _fullScreenController?.DetachLyrics(host);
        }

        #endregion
    }
}

using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VK_UI3.DownloadTrack;
using VK_UI3.Views.Upload;

namespace VK_UI3
{
    /// <summary>
    /// Жизненный цикл главного окна: активация, снятие регистрации оболочки и
    /// обработка закрытия (трей, активные загрузки, самообновление).
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
        /// <summary>
        /// Главное окно получило фокус — оно становится активной оболочкой для навигации.
        /// </summary>
        private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            var isActive = args.WindowActivationState != WindowActivationState.Deactivated;

            VK_UI3.Views.MainView.mainView?.SetWindowActive(isActive);

            // Восстанавливаем позицию/размер окна однократно после первой активации —
            // MoveAndResize/Maximize корректно применяются только к активному окну.
            if (!_windowPlacementRestored)
            {
                _windowPlacementRestored = true;
                _windowPlacementService.Restore(m_AppWindow);
            }

            if (isActive)
                VK_UI3.Views.Tabs.TabShellRegistry.NotifyActivated(VK_UI3.Views.Tabs.TabShellRegistry.Main);

            // Однократно инициализируем интеграцию с Xbox Game Bar после активации окна.
            if (!_gameBarInitialized)
            {
                _gameBarInitialized = true;
                this.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
                {
                    try { await _gameBarIntegration.InitializeAsync(); }
                    catch { /* интеграция не должна ронять приложение */ }
                });
            }
        }

        /// <summary>Главное окно закрывается — снимаем оболочку с регистрации.</summary>
        private void MainWindow_UnregisterShell(object sender, WindowEventArgs args)
        {
            if (VK_UI3.Views.MainView.mainView is VK_UI3.Views.Tabs.ITabShell shell)
                VK_UI3.Views.Tabs.TabShellRegistry.Unregister(shell);

            // Снимаем подписки на долгоживущие (статические) события, чтобы они не
            // удерживали окно и его обработчики после закрытия.
            try
            {
                PlayListDownload.OnEndAllDownload -= OnEndAllDownload_Event;
                VK_UI3.Views.Tasks.TaskAction.tasks.CollectionChanged -= Tasks_CollectionChanged;
                VK_UI3.Views.Notification.Notification.Notifications.CollectionChanged -= Notifications_CollectionChanged;
                UploadTrack.UploadsTracks.CollectionChanged -= UploadsTracks_CollectionChanged;

                AnimatedButton.AnimationCompleted -= ResizeTabBar;
                DownLoadBTN.AnimationCompleted -= ResizeTabBar;
                BackBTN.AnimationCompleted -= ResizeTabBar;
                ProfilesBTN.AnimationCompleted -= ResizeTabBar;
                UploadBTN.AnimationCompleted -= ResizeTabBar;

                updateMica -= OnUpdateMica;

                // UISettings — системный объект, живущий дольше окна. Без отписки он
                // держал бы обработчик окна (утечка).
                if (_uiSettings != null)
                {
                    _uiSettings.ColorValuesChanged -= UI_ColorValuesChanged;
                    _uiSettings = null;
                }
            }
            catch { /* ignore */ }
        }

        private void MainWindow_CloseRequested(object sender, WindowEventArgs args)
        {
            // Сохраняем позицию/размер окна, чтобы восстановить их при следующем запуске.
            try { _windowPlacementService.Save(m_AppWindow); } catch { /* ignore */ }

            // Освобождаем соединение с виджетом Game Bar.
            try { _gameBarIntegration?.Dispose(); } catch { /* ignore */ }

            // Если приложение закрывается из-за обновления — игнорируем трей,
            // диалоги о загрузках и любые попытки отменить закрытие. Нужно
            // завершиться немедленно, чтобы установщик заменил файлы.
            if (IsUpdating)
            {
                try { _trayIconManager?.Dispose(); } catch { /* ignore */ }
                Application.Current.Exit();
                return;
            }

            // Если включено скрытие в трей, сразу прячем окно и не проверяем активные загрузки.
            var hideTray = DB.SettingsTable.GetSetting("hideTray");
            if (hideTray == null)
            {
                args.Handled = true;

                showDialogTrayAsync();
                return;
            }

            // Если принудительное закрытие (justClose) – завершаем приложение.
            if (justClose)
            {
                Application.Current.Exit();
                return;
            }
            if (hideTray.settingValue.Equals("1"))
            {
                args.Handled = true;
                CreateTrayIconIfNeeded();
                HideFromTaskbar();
                return;
            }
            // Если есть активные загрузки – предлагаем пользователю варианты.
            if (PlayListDownload.PlayListDownloads.Count != 0)
            {
                args.Handled = true;
                HandleCloseWithActiveDownloads();
                return;
            }

            // Если нет никаких особенностей – закрываем приложение.
            Application.Current.Exit();
        }

        private async Task showDialogTrayAsync()
        {
            var dialog = new ContentDialog
            {
                Title = "Спрятать окно в трей?",
                Content = "Укажите, как желаете, чтобы вело себя окно при закрытии?",
                PrimaryButtonText = "Закрывать",
                SecondaryButtonText = "Прятать в трей",
                CloseButtonText = "Отмена"
            };

            dialog.Resources["ContentDialogMaxWidth"] = double.PositiveInfinity;
            dialog.XamlRoot = this.Content.XamlRoot;

            var result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                DB.SettingsTable.SetSetting("hideTray", "0");
                Application.Current.Exit();
            }
            else if (result == ContentDialogResult.Secondary)
            {

                DB.SettingsTable.SetSetting("hideTray", "1");
                Application.Current.Exit();

            }
        }

        private async void HandleCloseWithActiveDownloads()
        {
            var dialog = new ContentDialog
            {
                Title = "Загрузка еще не завершена",
                Content = "Вы уверены, что хотите закрыть приложение, несмотря на активные загрузки?",
                PrimaryButtonText = "Да, закрыть",
                SecondaryButtonText = "Закрыть по завершению",
                CloseButtonText = "Отмена"
            };

            dialog.Resources["ContentDialogMaxWidth"] = double.PositiveInfinity;
            dialog.XamlRoot = this.Content.XamlRoot;

            var result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                // Закрываем приложение немедленно.
                justClose = true;
                Application.Current.Exit();
            }
            else if (result == ContentDialogResult.Secondary && !addClosed)
            {
                // Подписываемся на событие завершения всех загрузок, чтобы закрыть приложение после их окончания.
                addClosed = true;
                PlayListDownload.OnEndAllDownload += close;
            }
            // При выборе "Отмена" – ничего не делаем, окно остаётся открытым.
        }

        private void close(object sender, EventArgs e) => Application.Current.Exit();
    }
}

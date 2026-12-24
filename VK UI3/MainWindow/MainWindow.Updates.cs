using System;
using System.Reflection;
using System.Threading.Tasks;
using DevWinUI;
using Microsoft.UI.Dispatching;
using SetupLib;
using VK_UI3.DownloadTrack;
using VK_UI3.Helpers;
using VK_UI3.Views;
using VK_UI3.Views.Notification;
using Windows.Media;

namespace VK_UI3
{
    /// <summary>
    /// Проверка обновлений, загрузка FFmpeg и доступ к медиа-контролам.
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
        #region Updates and Downloads
        public async Task<bool> checkUpdate()
        {
            try
            {
                var assemblyVersion = Assembly.GetExecutingAssembly().GetName().Version;
                var currentVersion = $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}.{assemblyVersion.Revision}";
                var appUpdater = new AppUpdater(currentVersion);
                appUpdater.SelectedPackageType = Packaged.IsPackaged() ? PackageType.MSIX : PackageType.ZIP;
                var updateAvailable = await appUpdater.CheckForUpdates();

                if (updateAvailable && appUpdater._currentReleaseInfo != null)
                {
                    var requiredPackage = Packaged.IsPackaged() ? PackageType.MSIX : PackageType.ZIP;
                    if (!appUpdater._currentReleaseInfo.Assets.ContainsKey(requiredPackage))
                    {
                        return false;
                    }

                    dispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                        {
                            new Notification(new UpdatePage(appUpdater));
                            //ContentFrame.Navigate(typeof(UpdatePage), appUpdater, new DrillInNavigationTransitionInfo());
                        });
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                // Проверка обновления не должна ронять/подвешивать приложение при
                // сетевых ошибках, нестандартных тегах версий и т.п.
                System.Diagnostics.Debug.WriteLine($"[checkUpdate] Ошибка проверки обновлений: {ex.Message}");
                return false;
            }
        }

        internal async Task requstDownloadFFMpegAsync()
        {
            try
            {
                if (downloadFileWithProgress == null)
                {
                    downloadFileWithProgress = new DownloadFileWithProgress();
                }
                downloadFileWithProgress?.DownloadFile();
                MainWindow_showDownload();
            }
            catch (Exception e)
            {
                // Обработка ошибок
            }
        }

        internal SystemMediaTransportControls getCurrentView()
        {
            return SystemMediaTransportControls.GetForCurrentView();
        }
        #endregion
    }
}

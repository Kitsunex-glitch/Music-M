using System;
using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using VK_UI3.DownloadTrack;
using VK_UI3.Views.LoginWindow;
using VK_UI3.Views.Upload;

namespace VK_UI3
{
    /// <summary>
    /// Управление видимостью элементов тайтл-бара, обработчики кнопок и навигация.
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
        #region UI Controls Visibility
        public void backBTNShow() => BackBTN.ShowButton();
        public void backBTNHide() => BackBTN.HideButton();

        public void MainWindow_showRefresh()
        {
            AnimatedButton.ShowButton();
            UpdateTitleBarRegions();
        }

        public void MainWindow_hideRefresh()
        {
            AnimatedButton.HideButton();
            UpdateTitleBarRegions();
        }

        public void MainWindow_showDownload()
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                DownLoadBTN.ShowButton();
                DownLoadBTN.Flyout.ShowAt(DownLoadBTN);
                UpdateTitleBarRegions();
            });
        }

        public void MainWindow_hideDownload()
        {
            DownLoadBTN.HideButton();
            UpdateTitleBarRegions();
        }
        #endregion

        #region Event Handlers
        private void ContentFrame_Navigated(object sender, NavigationEventArgs e) => backBTNHide();

        private void OnEndAllDownload_Event(object sender, EventArgs e)
        {
            DownLoadBTN.Flyout.Hide();
            MainWindow_hideDownload();
        }

        private void Tasks_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (VK_UI3.Views.Tasks.TaskAction.tasks.Count == 0)
            {
                TasksBTN.HideButton();
                TasksBTN.Flyout.Hide();
            }
            else
            {
                TasksBTN.ShowButton();
                TasksBTN.Flyout.ShowAt(TasksBTN);
            }
        }

        private void UploadsTracks_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (sender is ObservableCollection<UploadTrack> traks)
            {
                if (traks.Count > 0)
                {
                    UploadBTN.ShowButton();
                    UploadBTN.Flyout.ShowAt(UploadBTN);
                }
                else
                {
                    UploadBTN.HideButton();
                    UploadBTN.Flyout.Hide();
                }
            }
        }

        private void Notifications_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (VK_UI3.Views.Notification.Notification.Notifications.Count == 0)
            {
                NotifList.Hide();
                NotifIndicator.Visibility = Visibility.Collapsed;
            }
            else
            {
                NotifList.ShowAt(TitIcon);
                NotifIndicator.Visibility = Visibility.Visible;
            }
        }
        #endregion

        #region Navigation
        public void GoLogin()
        {
            ContentFrame.Navigate(typeof(Login), this, new DrillInNavigationTransitionInfo());
        }
        #endregion

        #region Button Handlers
        public void ShowTaskFlyOut() => TasksBTN.Flyout.ShowAt(TasksBTN);

        public static void onRefreshClickedvoid()
        {
            MainWindow.mainWindow.RotationStoryboard.Begin();
            onRefreshClicked?.Invoke(null, EventArgs.Empty);
        }

        private void BackClick(object sender, RoutedEventArgs e)
        {
            ScaleStoryboardBackBTN.Begin();
            onBackClicked?.Invoke(this, EventArgs.Empty);
        }

        private void RefreshClick_Click(object sender, RoutedEventArgs e)
        {
            RotationStoryboard.Begin();
            onRefreshClicked?.Invoke(this, EventArgs.Empty);
        }

        private void DownLoadBTN_Click(object sender, RoutedEventArgs e)
        {
            onDownloadClicked?.RaiseEvent(this, EventArgs.Empty);
        }

        private void TitIcon_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            if (VK_UI3.Views.Notification.Notification.Notifications.Count > 0)
                NotifList.ShowAt(TitIcon);
        }
        #endregion
    }
}

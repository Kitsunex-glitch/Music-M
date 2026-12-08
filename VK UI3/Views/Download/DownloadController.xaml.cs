using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using System;
using System.Diagnostics;
using System.IO;
using VK_UI3.DownloadTrack;
using VK_UI3.Helpers.Animations;
using Microsoft.UI.Xaml.Automation;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace VK_UI3.Views.Download
{
    public sealed partial class DownloadController : UserControl
    {
        public DownloadController()
        {
            this.InitializeComponent();

            this.DataContextChanged += DownloadController_DataContextChanged;
            this.Loaded += DownloadController_Loaded;
            this.Unloaded += DownloadController_Unloaded;

        }

        private void DownloadController_Unloaded(object sender, RoutedEventArgs e)
        {
            if (playListDownload != null)
            {
                playListDownload.OnTrackDownloaded -= (OnTrackDownloaded_Event);
                playListDownload.onStatusUpdate -= (OnTrackDownloaded_Event);
                playListDownload.onTrackProgressUpdate -= (OnTrackProgressUpdate_Event);

            }
        }

        Helpers.Animations.AnimationsChangeFontIcon animationsChangeFontIcon = null;

        private void DownloadController_Loaded(object sender, RoutedEventArgs e)
        {
            if (animationsChangeFontIcon == null)
                animationsChangeFontIcon = new Helpers.Animations.AnimationsChangeFontIcon(PlayIcon, this.DispatcherQueue);
        }

        PlayListDownload playListDownload { get; set; }
        private void DownloadController_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (DataContext == null) return;
            if (playListDownload != null)
            {
                playListDownload.OnTrackDownloaded -= (OnTrackDownloaded_Event);
                playListDownload.onStatusUpdate -= (OnTrackDownloaded_Event);
                playListDownload.onTrackProgressUpdate -= (OnTrackProgressUpdate_Event);
            }
            playListDownload = (DataContext as PlayListDownload);
            if (playListDownload?.iVKGetAudio == null)
                return;
            DownloadTitle.Text = playListDownload.iVKGetAudio.name;

            if (DownloadTitle.Text.Length > 20)
            {
                DownloadTitle.Text = DownloadTitle.Text.Substring(0, 20) + "...";
            }


            playListDownload.OnTrackDownloaded += (OnTrackDownloaded_Event);
            playListDownload.onStatusUpdate += (OnTrackDownloaded_Event);
            playListDownload.onTrackProgressUpdate += (OnTrackProgressUpdate_Event);

            string original = playListDownload.path;
            if (original.Length > 20)
            {
                original = "..." + original.Substring(original.Length - 20);
            }
            pathText.Text = original + "\\...";
            updateUI();
        }

        private void OnTrackDownloaded_Event(object sender, EventArgs e)
        {
            updateUI();
        }

        private void OnTrackProgressUpdate_Event(object sender, EventArgs e)
        {
            updateTrackProgressUI();
        }

        private void updateTrackProgressUI()
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    if (playListDownload == null || trackProgressText == null)
                        return;

                    if (string.IsNullOrEmpty(playListDownload.currentTrackName))
                    {
                        trackProgressText.Text = "";
                        return;
                    }

                    trackProgressText.Text = $"{playListDownload.currentTrackName} — {playListDownload.currentTrackPercent}%";
                }
                catch { }
            });
        }

        private void updateUI()
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    if (animationsChangeFontIcon == null) { animationsChangeFontIcon = new AnimationsChangeFontIcon(PlayIcon, this.DispatcherQueue); }



                    if (playListDownload.isPause())
                    {
                        {
                            animationsChangeFontIcon.ChangeFontIconWithAnimation("\uF5B0");
                            if (!playListDownload.error)
                                DownloadProgressBar.ShowPaused = true;
                            // Уведомляем экранного диктора о состоянии паузы
                            var peer = FrameworkElementAutomationPeer.FromElement(PlayIcon);
                            if (peer != null)
                            {
                                peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                            }
                        }
                    }
                    else
                    {

                        animationsChangeFontIcon.ChangeFontIconWithAnimation("\uE769");

                        if (!playListDownload.error)
                            DownloadProgressBar.ShowPaused = false;
                        // Уведомляем экранного диктера о состоянии воспроизведения
                        var peer = FrameworkElementAutomationPeer.FromElement(PlayIcon);
                        if (peer != null)
                        {
                            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                        }
                    }
                    dx.Text = $"{playListDownload.downloaded}";
                    if (playListDownload.iVKGetAudio.countTracks != null && playListDownload.iVKGetAudio.countTracks != -1)
                    {
                        dx.Text += $" из {playListDownload.iVKGetAudio.countTracks}";
                    }



                    double totalTracks = (double)playListDownload.iVKGetAudio.countTracks;
                    double downloadedTracks = playListDownload.downloaded;
                    double percentageDownloaded = (downloadedTracks / totalTracks) * 100;

                    DownloadProgressBar.Value = Math.Round(percentageDownloaded);
                    // Объявляем об изменении значения прогресса для экранного диктора
                    var automationPeer = FrameworkElementAutomationPeer.FromElement(DownloadProgressBar);
                    if (automationPeer != null)
                    {
                        automationPeer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, Math.Round(percentageDownloaded) - 1, Math.Round(percentageDownloaded));
                    }

                    if (playListDownload.error)
                    {
                        DownloadProgressBar.ShowError = true;
                    }

                }
                catch { }
            });
        }

        private void UCcontrol_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (Directory.Exists(playListDownload.location))
            {
                Process.Start("explorer.exe", playListDownload.location);
            }
            else
            {

            }
        }

        private Flyout cancelConfirmFlyout;

        private void Cancel_clicked(object sender, RoutedEventArgs e)
        {
            if (playListDownload == null)
                return;

            // Показываем всплывающее подтверждение отмены загрузки.
            cancelConfirmFlyout ??= BuildCancelConfirmFlyout();

            if (sender is FrameworkElement target)
                cancelConfirmFlyout.ShowAt(target);
        }

        private Flyout BuildCancelConfirmFlyout()
        {
            var textBlock = new TextBlock
            {
                Text = "Отменить загрузку этого плейлиста? Текущий трек будет остановлен сразу.",
                MaxWidth = 300,
                TextWrapping = TextWrapping.Wrap
            };

            AutomationProperties.SetName(textBlock, "Подтверждение отмены загрузки");
            AutomationProperties.SetHelpText(textBlock, "Отменить загрузку этого плейлиста? Текущий трек будет остановлен сразу.");

            var panel = new StackPanel();
            panel.Children.Add(textBlock);

            var confirmButton = new Button
            {
                Margin = new Thickness(0, 15, 0, 0),
                Content = "Да, отменить"
            };

            AutomationProperties.SetName(confirmButton, "Подтвердить отмену загрузки");
            AutomationProperties.SetHelpText(confirmButton, "Подтверждает отмену загрузки плейлиста и немедленно останавливает текущий трек.");

            confirmButton.Click += (s, args) =>
            {
                cancelConfirmFlyout?.Hide();
                playListDownload?.Cancel();
            };

            panel.Children.Add(confirmButton);

            return new Flyout { Content = panel };
        }

        private void PlayPause_clicked(object sender, RoutedEventArgs e)
        {
            if (playListDownload.isPause())
            {
                playListDownload.Resume();
            }
            else
            {
                playListDownload.Pause();
            }
        }

        private void PlayPauseButton_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            // Уведомляем экранного диктера о текущем состоянии кнопки паузы при наведении
            var peer = FrameworkElementAutomationPeer.FromElement(PlayIcon);
            if (peer != null)
            {
                if (playListDownload.isPause())
                {
                    peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                }
                else
                {
                    peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                }
            }
        }
    }
}

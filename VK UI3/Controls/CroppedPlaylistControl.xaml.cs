using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using VK_UI3.Helpers.Animations;
using VK_UI3.Views;
using VK_UI3.VKs;
using VK_UI3.VKs.IVK;
using VkNet.Model.Attachments;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace VK_UI3.Controls
{
    /// <summary>
    /// Компактная плашка плейлиста (300x60) с большой обложкой и кнопкой воспроизведения.
    /// Аналог CroppedPlaylistControl из MusicX-WPF, адаптированный под WinUI 3 / VK UI3.
    /// Используется для плейлистов с несколькими обложками (layout list / entity_double_grid).
    /// </summary>
    public sealed partial class CroppedPlaylistControl : UserControl
    {
        public CroppedPlaylistControl()
        {
            this.InitializeComponent();

            this.Unloaded += CroppedPlaylistControl_Unloaded;
            this.Loaded += CroppedPlaylistControl_Loaded;

            DataContextChanged += CroppedPlaylistControl_DataContextChanged;
        }

        AudioPlaylist _PlayList { get; set; }
        IVKGetAudio iVKGetAudio = null;
        AnimationsChangeImage animationsChangeImage;
        AnimationsChangeFontIcon animationsChangeFontIcon;
        AnimationsChangeText titleAnim;

        private bool _nowPlay = false;

        private void CroppedPlaylistControl_Loaded(object sender, RoutedEventArgs e)
        {
            VK_UI3.Services.MediaPlayerService.oniVKUpdate += AudioPlayer_oniVKUpdate;
        }

        private void CroppedPlaylistControl_Unloaded(object sender, RoutedEventArgs e)
        {
            VK_UI3.Services.MediaPlayerService.oniVKUpdate -= AudioPlayer_oniVKUpdate;

            this.Unloaded -= CroppedPlaylistControl_Unloaded;
            this.Loaded -= CroppedPlaylistControl_Loaded;
            DataContextChanged -= CroppedPlaylistControl_DataContextChanged;
        }

        private void AudioPlayer_oniVKUpdate(object sender, EventArgs e)
        {
            updatePlayState();
        }

        private void CroppedPlaylistControl_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (DataContext == null) return;

            _PlayList = DataContext as AudioPlaylist;
            update();
        }

        public void update()
        {
            if (_PlayList == null) return;

            if (animationsChangeImage == null)
                animationsChangeImage = new AnimationsChangeImage(CoverImage, this.DispatcherQueue);
            if (animationsChangeFontIcon == null)
                animationsChangeFontIcon = new AnimationsChangeFontIcon(PlayIcon, this.DispatcherQueue);
            if (titleAnim == null)
                titleAnim = new AnimationsChangeText(Title, this.DispatcherQueue);

            titleAnim.ChangeTextWithAnimation(_PlayList.Title);

            // Обложка: сначала несколько обложек треков (Thumbs), иначе одиночная обложка.
            string cover = null;
            if (_PlayList.Thumbs != null && _PlayList.Thumbs.Count > 0)
            {
                var item = _PlayList.Thumbs[0];
                cover = item.Photo600 ?? item.Photo1200 ?? item.Photo300 ?? item.Photo34 ?? item.Photo270 ?? item.Photo135 ?? item.Photo68;
            }
            else if (_PlayList.Cover != null)
            {
                cover = _PlayList.Cover;
            }

            if (!string.IsNullOrEmpty(cover))
            {
                fadeOp.Opacity = 1;
                animationsChangeImage.ChangeImageWithAnimation(cover);
            }
            else
            {
                fadeOp.Opacity = 0;
            }

            updatePlayState();
        }

        public bool isThisPlayList_Now_Play
        {
            get
            {
                if (_PlayList == null || VK_UI3.Services.MediaPlayerService.iVKGetAudio == null)
                    return false;

                if (!(VK_UI3.Services.MediaPlayerService.iVKGetAudio is PlayListVK))
                    return false;

                var playlist = (VK_UI3.Services.MediaPlayerService.iVKGetAudio as PlayListVK).playlist;

                if (playlist == _PlayList)
                    return true;

                if (playlist.Id == _PlayList.Id && playlist.OwnerId == _PlayList.OwnerId && playlist.AccessKey == _PlayList.AccessKey)
                    return true;

                if (playlist.Original != null)
                {
                    if (playlist.Id == playlist.Original.PlaylistId && playlist.OwnerId == playlist.Original.OwnerId && playlist.AccessKey == playlist.Original.AccessKey)
                        return true;
                }

                return false;
            }
        }

        private void updatePlayState(bool prin = false, bool pause = false)
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                string icon = "\uE768"; // play

                if (isThisPlayList_Now_Play && VK_UI3.Services.MediaPlayerService.MediaPlayer.PlaybackSession.PlaybackState != Windows.Media.Playback.MediaPlaybackState.Paused)
                    icon = "\uE769"; // pause
                else if (prin)
                    icon = pause ? "\uE768" : "\uE769";

                _nowPlay = isThisPlayList_Now_Play;

                if (animationsChangeFontIcon != null)
                    animationsChangeFontIcon.ChangeFontIconWithAnimation(icon);
            });
        }

        private void UserControl_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            PlayBorder.Opacity = 1;
        }

        private void UserControl_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            PlayBorder.Opacity = 0.6;
        }

        private void PlayBorder_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            PlayBorder.Opacity = 1;
        }

        private void PlayBorder_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            PlayBorder.Opacity = 0.6;
        }

        private void OpenFullPlaylist(object sender, PointerRoutedEventArgs e)
        {
            if (_PlayList == null) return;

            if (iVKGetAudio == null)
                MainView.OpenPlayList(_PlayList);
            else
                MainView.OpenPlayList(iVKGetAudio);
        }

        private void PlayPlaylist(object sender, PointerRoutedEventArgs e)
        {
            e.Handled = true;
            if (_PlayList == null) return;

            if (isThisPlayList_Now_Play)
            {
                if (VK_UI3.Services.MediaPlayerService.MediaPlayer.PlaybackSession.PlaybackState != Windows.Media.Playback.MediaPlaybackState.Paused)
                {
                    VK_UI3.Services.MediaPlayerService.MediaPlayer.Pause();
                    updatePlayState(true, true);
                }
                else
                {
                    VK_UI3.Services.MediaPlayerService.MediaPlayer.Play();
                    updatePlayState(true, false);
                }
            }
            else
            {
                if (animationsChangeFontIcon != null)
                    animationsChangeFontIcon.ChangeFontIconWithAnimation("\uE916");
                Task.Run(async () =>
                {
                    iVKGetAudio = new PlayListVK(_PlayList, this.DispatcherQueue);
                    iVKGetAudio.PlayThis();
                });
            }
        }
    }
}

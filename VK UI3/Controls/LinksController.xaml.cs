using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using MusicX.Core.Models;
using MusicX.Core.Services;
using MusicX.Services;
using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using VK_UI3.Controllers;
using VK_UI3.Helpers;
using VK_UI3.Helpers.Animations;
using VK_UI3.Views;
using VK_UI3.VKs;
using VK_UI3.VKs.IVK;
using VkNet.Model.Attachments;
using Windows.Media.Playlists;
using static VK_UI3.Views.SectionView;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace VK_UI3.Controls
{
    public sealed partial class LinksController : UserControl
    {
        Helpers.Animations.AnimationsChangeImage AnimationsChangeImage;
        public LinksController()
        {
            this.InitializeComponent();
            AnimationsChangeImage = new AnimationsChangeImage(imageLink, this.DispatcherQueue);
          

            this.Unloaded += PlaylistControl_Unloaded;


            DataContextChanged += LinksController_DataContextChanged;


        }
        public bool setCOlorTheme { get; set; } = false;

        /// <summary>
        /// Горизонтальная раскладка ссылки (как FullLink в LinkControl из MusicX-WPF):
        /// иконка слева, текст справа. Используется для layout list / entity_double_grid.
        /// </summary>
        public bool FullLink { get; set; } = false;

        MusicX.Core.Models.Link link = null;
        private void LinksController_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (DataContext == null) return;
            if (DataContext is MusicX.Core.Models.Link linked)
            {
                if (link == linked) return;
                link = linked;
                imageLink.Source = null;

                applyFullLinkLayout();

                MainText.Text = link.Title;
                ToolTip toolTip = new ToolTip();
                toolTip.Content = $"{link.Title}";
                if (link.Subtitle == null || link.Subtitle == "") {
                    SecondText.Visibility = Visibility.Collapsed;
                }
                else
                {
                    SecondText.Visibility = Visibility.Visible;
                    SecondText.Text = link.Subtitle;
                    toolTip.Content += $"\n{link.Subtitle}";
                }


      
                ToolTipService.SetToolTip(this, toolTip);
              // bool setCOlorTheme = false;
              //  if (link.Title is "Недавнee" or "Плейлисты" or "Альбомы" or "Артисты и кураторы")
              //      setCOlorTheme = true;

                if (link.Meta.ContentType is "group" or "user" or "chat")
                {
                    if (link.Image is not (null or { Count: 0 }))
                    {
                        imageLink.Visibility = Visibility.Visible;
                        AnimationsChangeImage.ChangeImageWithAnimation(link.Image[1].Url, setColorTheme: setCOlorTheme);
                    }
                    else
                    {
                        imageLink.Visibility = Visibility.Collapsed;
                    }

                }
                else
                {
                    if (link.Image != null)
                    {
                        imageLink.Visibility = Visibility.Visible;
                        AnimationsChangeImage.ChangeImageWithAnimation(link.Image[0].Url, setColorTheme: setCOlorTheme);
                    }
                    else
                    {
                        imageLink.Visibility = Visibility.Collapsed;
                    
                    }

                }
               
            }
        }

        /// <summary>
        /// Перестраивает раскладку под горизонтальный режим FullLink (как в LinkControl из MusicX-WPF):
        /// иконка 50x50 слева, текст справа в одну строку. Для layout list / entity_double_grid.
        /// </summary>
        private void applyFullLinkLayout()
        {
            if (!FullLink) return;

            iconContainer.Width = 50;
            iconContainer.Height = 50;
            iconContainer.Margin = new Thickness(10);
            textPanel.Margin = new Thickness(10, 0, 10, 0);

            MainText.MaxWidth = double.PositiveInfinity;
            MainText.MaxHeight = double.PositiveInfinity;
            MainText.MaxLines = 1;

            SecondText.MaxWidth = double.PositiveInfinity;
            SecondText.MaxHeight = double.PositiveInfinity;
            SecondText.MaxLines = 1;
        }

      

        private void PlaylistControl_Unloaded(object sender, RoutedEventArgs e)
        {
            this.Unloaded -= PlaylistControl_Unloaded;
        }





        private async void Grid_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            
            try
            {

                switch (link.Meta.ContentType)
                {
                    case "" or null or "audio_recent" or "audio_followings":
                    {
                        var match = IsPodcstURL(link.Url);

                        if (match)
                        {
                            //var podcasts = await vkService.GetPodcastsAsync(Link.Url);
                            //await navigationService.OpenSection(podcasts.Catalog.DefaultSection, true);

                            return;
                        }

                        if (IsMiniAppUrl(link.Url, out var miniAppId))
                        {
                            var header = string.IsNullOrWhiteSpace(link.Title) ? "Мини-приложение" : link.Title;
                            await OpenMiniAppAsync(miniAppId, link.Url, header);
                            return;
                        }

                        // ураа костыль для "Настроить рекомендации"
                        var matchRecoms = IsConfugureRecomsUrl(link.Url);

                        if (matchRecoms)
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = link.Url,
                                UseShellExecute = true
                            });

                            return;
                        }

                        var music = await VK.vkService.GetAudioCatalogAsync(link.Url);
                        MainView.OpenSection(music.Catalog.DefaultSection);

                        return;
                    }
                    case "artist":
                    {
                        var url = new Uri(link.Url);

                        MainView.OpenSection(url.Segments.Last(), SectionType.Artist);
                        return;

                        break;
                    }
                    
                   // case "group" or "user" or "chat" when CustomSectionsService.CustomLinkRegex().IsMatch(link.Id):
                   // {
                   //     MainView.OpenSection(link.Id);
                   //     return;
                   // }

                    case "group" or "user" or "chat":
                    {
                        var match = IsUserProfileRegex(link.Url);
                        if (match)
                        {
                            var music = await VK.vkService.GetAudioCatalogAsync(link.Url);

                            MainView.OpenSection(music.Catalog.DefaultSection);

                            return;
                        }

                        Process.Start(new ProcessStartInfo
                        {
                            FileName = link.Url,
                            UseShellExecute = true
                        });
                        return;

                        break;
                    }
                    case "curator":
                    {
                        var curator = await VK.vkService.GetAudioCuratorAsync(link.Meta.TrackCode, link.Url);

                        MainView.OpenSection(curator.Catalog.DefaultSection);
                        return;

                        break;
                    }
                    case "audio_playlists" or "audio_albums":
                    {
                        var match = IsPlaylistUrl(link.Url);
                      

                        if (IsAlbumUrl(link.Url) || IsPlaylistUrl(link.Url))
                        {
                            var splited = link.Url.ToString().Split("/");
                            splited = splited.Last().Split("_");



                            MainView.OpenPlayList(
                                long.Parse(splited[1]),
                                long.Parse(splited[0]),
                                splited[2]
                                );

                            return;
                        }

                        var catalog = await VK.vkService.GetAudioCatalogAsync(link.Url);

                        MainView.OpenSection(catalog.Catalog.DefaultSection);
                        return;
                        break;
                    }
                    case "custom":
                    {
                        MainView.OpenSection(link.Meta.TrackCode);
                        return;

                        break;
                    }
                }


               

                if (link.Url.Equals("https://vk.ru/audio?catalog=my_audios"))
                {
                    MainView.OpenMyPage(SectionType.MyListAudio);
                    return;
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = link.Url,
                    UseShellExecute = true
                });

            }
            catch (Exception ex)
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = link.Url,
                        UseShellExecute = true
                    });
                }
                catch {  }
            }
        }


        /// <summary>
        /// Открывает мини-приложение: пробуем получить webview_url через API,
        /// иначе используем публичный адрес (мост поднимется сам).
        /// </summary>
        private static async Task OpenMiniAppAsync(string appId, string url, string header)
        {
            string webviewUrl = null;

            try
            {
                var miniAppResponse = await VK.vkService.GetMiniApp(appId, url);

                // webview_url для обычных мини-приложений; для игр он бывает null —
                // тогда используем EmbeddedUri.ViewUrl.
                webviewUrl = miniAppResponse?.Object?.WebviewUrl;
                if (string.IsNullOrEmpty(webviewUrl))
                    webviewUrl = miniAppResponse?.EmbeddedUri?.ViewUrl;
            }
            catch (System.Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[LinksController] GetMiniApp {appId} failed: {ex.Message}");
            }

            if (string.IsNullOrEmpty(webviewUrl))
                webviewUrl = url;

            MainView.OpenMiniApp(appId, webviewUrl, header);
        }

        static bool IsAlbumUrl(string url)
        {
            return Regex.IsMatch(url, @"https://vk\.com/music/(?:album|playlist)/(?<id>[\-\w]+)$");
        }

        static bool IsPodcstURL(string url)
        {
            return Regex.IsMatch(url, @"https://vk\.com/podcasts\?category=[0-9]+$");
        }

        static bool IsUserProfileRegex(string url)
        {
            return Regex.IsMatch(url, @"https://vk\.com/audios\-?[0-9]+$");
        }

        static bool IsMiniAppUrl(string url)
        {
            return VkMiniAppHelper.IsMiniAppUrl(url);
        }

        static bool IsMiniAppUrl(string url, out string appId)
        {
            return VkMiniAppHelper.TryGetMiniAppId(url, out appId);
        }

        static bool IsPlaylistUrl(string url)
        {
            return Regex.IsMatch(url, @"https://vk.ru/music/playlist/\d+_\d+_[a-z0-9]+$");
        }
        static bool IsConfugureRecomsUrl(string url)
        {
            return Regex.IsMatch(url, @"https://vk\.com/audio\?popup=recoms_onboarding+$");
        }

        private void Grid_PointerEntered(object sender, PointerRoutedEventArgs e)
        {

            if (link.Meta.ContentType is "group" or "user" or "chat")
            {
                if (!Regex.IsMatch(link.Id, CustomSectionsService.CustomLinkRegex) &&
                    !Regex.IsMatch(link.Url, "https://vk.ru/audios[0-9]+$"))
                {
                    HideLinkAnimation.Pause();
                    showLinkAnimation.Begin();
                }
            }


            HideAnimation.Pause();
            ShowAnimation.Begin();
        }

        private void Grid_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            showLinkAnimation.Pause();
            HideLinkAnimation.Begin();
            ShowAnimation.Pause();
            HideAnimation.Begin();
        }






    }
}

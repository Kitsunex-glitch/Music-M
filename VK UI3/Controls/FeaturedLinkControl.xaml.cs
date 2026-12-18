using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using MusicX.Core.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using VK_UI3.Helpers;
using VK_UI3.Helpers.Animations;
using VK_UI3.Views;
using VK_UI3.VKs;
using static VK_UI3.Views.SectionView;

namespace VK_UI3.Controls
{
    /// <summary>
    /// Карточка «featured»-ссылки (layout <c>featured_list</c>): крупная квадратная
    /// обложка с опциональной Lottie-анимацией («Итоги года») и подписями.
    /// Визуально повторяет плитки из блока быстрого доступа VK Музыки
    /// («Итоги 2026», «Мои треки», «Недавнее», «Во сне»).
    /// </summary>
    public sealed partial class FeaturedLinkControl : UserControl
    {
        private AnimationsChangeImage animationsChangeImage;
        private AnimationsChangeLottie animationsChangeLottie;

        private MusicX.Core.Models.Link link;

        /// <summary>Аниматоры изображений для карточек «веера» (создаются динамически).</summary>
        private readonly List<AnimationsChangeImage> fanAnimators = new();

        public FeaturedLinkControl()
        {
            this.InitializeComponent();

            animationsChangeImage = new AnimationsChangeImage(coverImage, this.DispatcherQueue);
            animationsChangeLottie = new AnimationsChangeLottie(animPlayer, LottieSource, this.DispatcherQueue);

            // handledEventsToo: true — чтобы получить тап даже если GridView/дочерний
            // элемент пометил событие обработанным (иначе первый клик «съедается»).
            this.AddHandler(TappedEvent, new TappedEventHandler(Root_Tapped), handledEventsToo: true);

            this.Unloaded += FeaturedLinkControl_Unloaded;
            DataContextChanged += FeaturedLinkControl_DataContextChanged;
        }

        private void FeaturedLinkControl_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (DataContext is not MusicX.Core.Models.Link linked) return;
            if (link == linked) return;

            link = linked;

            // Сброс предыдущего состояния (важно для переиспользуемых контейнеров).
            coverImage.Source = null;
            coverImage.Opacity = 0;
            animPlayer.Opacity = 0;
            ResetFan();

            MainText.Text = link.Title;

            if (string.IsNullOrEmpty(link.Subtitle))
            {
                SecondText.Visibility = Visibility.Collapsed;
            }
            else
            {
                SecondText.Visibility = Visibility.Visible;
                SecondText.Text = link.Subtitle;
            }

            var toolTip = new ToolTip
            {
                Content = string.IsNullOrEmpty(link.Subtitle)
                    ? $"{link.Title}"
                    : $"{link.Title}\n{link.Subtitle}"
            };
            ToolTipService.SetToolTip(this, toolTip);

            LoadCover();
        }

        /// <summary>
        /// Загружает обложку: Lottie-анимацию (если есть animation_url) либо картинку.
        /// </summary>
        private void LoadCover()
        {
            // 1. Приоритет — Lottie-анимация (например, «Итоги года»).
            if (!string.IsNullOrEmpty(link.AnimationUrl))
            {
                animPlayer.Visibility = Visibility.Visible;
                coverImage.Visibility = Visibility.Collapsed;
                ResetFan();
                animationsChangeLottie.ChangeImageWithAnimation(link.AnimationUrl);

                // Автозапуск анимации после загрузки источника.
                _ = PlayLottieWhenReady();
                return;
            }

            animPlayer.Visibility = Visibility.Collapsed;

            // 2. Обложка-«веер» (Мои треки, Недавнее): несколько картинок стопкой.
            var fanUrls = ResolveFanImageUrls();
            if (fanUrls.Count > 1)
            {
                ShowFan(fanUrls);
                return;
            }

            // 3. Одиночная статичная обложка.
            ResetFan();

            var imageUrl = ResolveImageUrl();
            if (!string.IsNullOrEmpty(imageUrl))
            {
                coverImage.Visibility = Visibility.Visible;
                animationsChangeImage.ChangeImageWithAnimation(imageUrl);
            }
            else
            {
                coverImage.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>
        /// Удаляет ранее созданные карточки «веера» и освобождает аниматоры.
        /// </summary>
        private void ResetFan()
        {
            fanHost.Children.Clear();
            fanAnimators.Clear();
        }

        /// <summary>
        /// Динамически строит «веер» из карточек по числу обложек:
        /// передняя — прямо по центру, остальные — сзади с нарастающим
        /// наклоном и уменьшением размера (эффект triple_rotated_right).
        /// </summary>
        private void ShowFan(IReadOnlyList<string> fanUrls)
        {
            ResetFan();

            // В режиме «веера» отдельная передняя обложка скрыта — все карточки
            // рисуются динамически в fanHost.
            coverImage.Visibility = Visibility.Collapsed;

            // Все карточки одинакового размера, раскрываются веером вправо.
            const double cardSize = 92;   // размер карточки
            const double step = 7;        // шаг наклона, градусы
            const double offsetX = 9;     // горизонтальный сдвиг за шаг (вправо)
            const double offsetY = 3;     // вертикальный сдвиг за шаг
            const double baseAngle = -6;  // общий наклон всего веера влево, градусы
            const double baseX = -4;      // общий сдвиг всего веера влево

            var count = Math.Min(fanUrls.Count, 4);

            // Рисуем от дальней карточки (верхний индекс) к передней (индекс 0),
            // чтобы передняя оказалась поверх остальных.
            for (var i = count - 1; i >= 0; i--)
            {
                var angle = baseAngle + step * i;
                var dx = baseX + offsetX * i;
                var dy = offsetY * i;

                var border = new Border
                {
                    Width = cardSize,
                    Height = cardSize,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["LayerFillColorAltBrush"],
                    CornerRadius = new CornerRadius(12),
                    RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
                    Opacity = 0,
                    IsHitTestVisible = false
                };

                // Наклон + сдвиг наружу (эффект веера triple_rotated_right).
                var transform = new Microsoft.UI.Xaml.Media.TransformGroup();
                transform.Children.Add(new Microsoft.UI.Xaml.Media.RotateTransform { Angle = angle });
                transform.Children.Add(new Microsoft.UI.Xaml.Media.TranslateTransform { X = dx, Y = dy });
                border.RenderTransform = transform;

                var img = new Microsoft.UI.Xaml.Controls.Image { Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill };
                border.Child = img;
                fanHost.Children.Add(border);

                // Аниматор с плавным появлением (как у основного изображения).
                var animator = new AnimationsChangeImage(img, this.DispatcherQueue);
                fanAnimators.Add(animator);
                animator.ChangeImageWithAnimation(fanUrls[i]);

                // Лёгкое проявление.
                var sb = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
                var fade = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
                {
                    From = 0,
                    To = 1,
                    Duration = TimeSpan.FromMilliseconds(300)
                };
                Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, border);
                Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(fade, "Opacity");
                sb.Children.Add(fade);
                sb.Begin();
            }
        }

        private async Task PlayLottieWhenReady()
        {
            // Небольшая задержка, чтобы LottieVisualSource успел получить источник.
            for (var i = 0; i < 20; i++)
            {
                await Task.Delay(50);
                try
                {
                    if (Player.Source != null)
                    {
                        Player.PlaybackRate = 1;
                        _ = Player.PlayAsync(fromProgress: 0, toProgress: 1, looped: true);
                        return;
                    }
                }
                catch
                {
                    // Игнорируем — плеер ещё не готов, повторим попытку.
                }
            }
        }

        /// <summary>
        /// Возвращает список URL обложек для «веера»: по одному (самому крупному)
        /// изображению на каждую вложенную обложку из <see cref="MusicX.Core.Models.Link.Images"/>.
        /// </summary>
        private List<string> ResolveFanImageUrls()
        {
            var urls = new List<string>();

            if (link.Images is { Count: > 0 })
            {
                foreach (var cover in link.Images)
                {
                    if (cover is { Count: > 0 })
                        urls.Add(cover.OrderByDescending(i => i.Width).First().Url);
                }
            }

            return urls;
        }

        /// <summary>
        /// Выбирает URL обложки: для ссылок-подборок (Мои треки/Недавнее) берётся
        /// изображение из набора <see cref="MusicX.Core.Models.Link.Images"/>, иначе — из Image.
        /// </summary>
        private string ResolveImageUrl()
        {
            // Набор "тройных" обложек: берём самое крупное изображение первой обложки.
            if (link.Images is { Count: > 0 })
            {
                var first = link.Images[0];
                if (first is { Count: > 0 })
                {
                    return first.OrderByDescending(i => i.Width).First().Url;
                }
            }

            if (link.Image is { Count: > 0 })
            {
                // Для обычных ссылок берём самое крупное изображение.
                return link.Image.OrderByDescending(i => i.Width).First().Url;
            }

            return null;
        }

        private void FeaturedLinkControl_Unloaded(object sender, RoutedEventArgs e)
        {
            this.Unloaded -= FeaturedLinkControl_Unloaded;
        }

        private void Root_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            HideAnimation.Pause();
            ShowAnimation.Begin();
        }

        private void Root_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            ShowAnimation.Pause();
            HideAnimation.Begin();
        }

        private async void Root_Tapped(object sender, TappedRoutedEventArgs e)
        {
            // Важно: берём ссылку из актуального DataContext, а не из кэшированного поля —
            // GridView переиспользует контейнеры, и поле может указывать на прошлую плитку.
            var current = DataContext as MusicX.Core.Models.Link ?? link;
            if (current == null) return;

            // Помечаем событие обработанным, чтобы GridView не перехватывал тап.
            e.Handled = true;

            try
            {
                await OpenLinkAsync(current);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[FeaturedLinkControl] Open failed: {ex.Message}");
                TryOpenInBrowser(current.Url);
            }
        }

        private async Task OpenLinkAsync(MusicX.Core.Models.Link target)
        {
            if (target == null) return;

            var url = target.Url;
            var contentType = target.Meta?.ContentType;

            // === Приоритет по URL (важно: проверяем до contentType-ветвления) ===

            // 1. «Мои треки» → личный список аудиозаписей пользователя.
            if (!string.IsNullOrEmpty(url) && url.Contains("catalog=my_audios"))
            {
                MainView.OpenMyPage(SectionType.MyListAudio);
                return;
            }

            // 2. Мини-приложение («Итоги года» vk.ru/appXXXX и др.).
            if (VkMiniAppHelper.TryGetMiniAppId(url, out var appId))
            {
                var header = string.IsNullOrWhiteSpace(target.Title) ? "Мини-приложение" : target.Title;
                string webviewUrl = null;

                try
                {
                    var miniAppResponse = await VK.vkService.GetMiniApp(appId, url);
                    webviewUrl = miniAppResponse?.Object?.WebviewUrl;
                    if (string.IsNullOrEmpty(webviewUrl))
                        webviewUrl = miniAppResponse?.EmbeddedUri?.ViewUrl;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[FeaturedLinkControl] GetMiniApp {appId} failed: {ex.Message}");
                }

                if (string.IsNullOrEmpty(webviewUrl))
                    webviewUrl = url;

                MainView.OpenMiniApp(appId, webviewUrl, header);
                return;
            }

            // 3. Прямая ссылка на альбом/плейлист (vk.ru/music/album|playlist/owner_id_key).
            if (IsPlaylistUrl(url) || IsAlbumUrl(url))
            {
                var splited = url.Split("/").Last().Split("_");
                if (splited.Length >= 3 &&
                    long.TryParse(splited[1], out var albumId) &&
                    long.TryParse(splited[0], out var ownerId))
                {
                    MainView.OpenPlayList(albumId, ownerId, splited[2]);
                    return;
                }
            }

            // === Далее — по типу контента ===

            switch (contentType)
            {
                // Профиль/сообщество: музыка сообщества открываем как раздел каталога.
                case "group" or "user" or "chat":
                {
                    if (Regex.IsMatch(url, @"https://vk\.(?:com|ru)/audios\-?[0-9]+$"))
                    {
                        var music = await VK.vkService.GetAudioCatalogAsync(url);
                        MainView.OpenSection(music.Catalog.DefaultSection);
                        return;
                    }
                    TryOpenInBrowser(url);
                    return;
                }

                // Плейлисты/альбомы без разобранного URL (например, ?section=recent).
                case "audio_playlists" or "audio_albums":
                {
                    var catalog = await VK.vkService.GetAudioCatalogAsync(url);
                    MainView.OpenSection(catalog.Catalog.DefaultSection);
                    return;
                }
            }

            // 4. Прочие ссылки на каталог аудио (vk.ru/audio...).
            if (!string.IsNullOrEmpty(url) && url.Contains("/audio"))
            {
                var music = await VK.vkService.GetAudioCatalogAsync(url);
                MainView.OpenSection(music.Catalog.DefaultSection);
                return;
            }

            TryOpenInBrowser(url);
        }

        private static void TryOpenInBrowser(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch
            {
                // ignore
            }
        }

        private static bool IsAlbumUrl(string url)
            => !string.IsNullOrEmpty(url) && Regex.IsMatch(url, @"https://vk\.(?:com|ru)/music/(?:album|playlist)/(?<id>[\-\w]+)");

        private static bool IsPlaylistUrl(string url)
            => !string.IsNullOrEmpty(url) && Regex.IsMatch(url, @"https://vk\.(?:com|ru)/music/playlist/\d+_\d+_[a-z0-9]+");
    }
}

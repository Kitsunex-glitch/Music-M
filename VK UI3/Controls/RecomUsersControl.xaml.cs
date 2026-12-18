using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using MusicX.Core.Models;
using System;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Linq;
using VK_UI3.Helpers;
using VK_UI3.Views;
using VK_UI3.VKs.IVK;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace VK_UI3.Controls
{
    public sealed partial class RecomUsersControl : UserControl
    {
        public static Windows.UI.Color GetColorFromHex(string hexaColor)
        {
            //get the color as System.Drawing.Color
            var clr = (System.Drawing.Color)new ColorConverter().ConvertFromString(hexaColor);

            //convert it to Windows.UI.Color
            return Windows.UI.Color.FromArgb(clr.A, clr.R, clr.G, clr.B);
        }
        public RecomUsersControl()
        {
            this.InitializeComponent();

            // Unloaded наступает и при переключении вкладок — подписку ставим в Loaded,
            // иначе после возврата на вкладку карточка перестанет обновляться.
            this.Loaded += RecomUsersControl_Loaded;
            this.Unloaded += RecomUsersControl_Unloaded;
        }

        private void RecomUsersControl_Loaded(object sender, RoutedEventArgs e)
        {
            this.DataContextChanged -= RecomUsersControl_DataContextChanged;
            this.DataContextChanged += RecomUsersControl_DataContextChanged;

            animationsChangeImage ??= new Helpers.Animations.AnimationsChangeImage(AvatarImage, this.DispatcherQueue);

            // При возврате на вкладку DataContext не меняется — применяем вручную.
            ApplyDataContext(force: false);
        }

        private void RecomUsersControl_Unloaded(object sender, RoutedEventArgs e)
        {
            this.DataContextChanged -= RecomUsersControl_DataContextChanged;
        }

        RecommendedPlaylist _PlayList;

        // Ключ уже применённого плейлиста — защита от повторного применения тех же данных.
        private string _appliedPlaylistKey;

        private void RecomUsersControl_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            ApplyDataContext(force: true);
        }

        /// <summary>
        /// Возвращает составной ключ плейлиста. Позволяет отличить реально новый плейлист
        /// от повторной установки того же самого DataContext (Id у RecommendedPlaylist
        /// может совпадать у разных плейлистов, поэтому учитываем ещё OwnerId и AccessKey).
        /// </summary>
        private static string GetPlaylistKey(RecommendedPlaylist pl)
        {
            if (pl == null) return null;

            var p = pl.Playlist;
            if (p != null)
                return $"{p.Id}:{p.OwnerId}:{p.AccessKey}";

            return $"{pl.Id}:{pl.OwnerId}";
        }

        /// <summary>
        /// Применяет DataContext. force=false — только если контент ещё не отрисован
        /// (повторная загрузка после возврата на вкладку).
        /// </summary>
        private void ApplyDataContext(bool force)
        {
            var pl = DataContext as RecommendedPlaylist;
            if (pl == null)
            {
                // Контейнер переиспользован под другой тип — сбрасываем состояние.
                _PlayList = null;
                _appliedPlaylistKey = null;
                photo = null;
                return;
            }

            var newKey = GetPlaylistKey(pl);

            // Защита от перевызова обновления теми же самыми данными:
            // если это тот же плейлист и контент уже отрисован — ничего не делаем,
            // независимо от force. Это не даёт повторно пересоздавать PlayListVK
            // и сбивать DataContext дочерних TrackControl.
            if (_PlayList != null
                && newKey == _appliedPlaylistKey
                && PercentsTXT.Text?.Length > 0)
                return;

            // force=false (возврат на вкладку) и контент уже отрисован для того же ключа — тоже пропускаем.
            if (!force && _PlayList != null && newKey == _appliedPlaylistKey)
                return;

            _PlayList = pl;
            _appliedPlaylistKey = newKey;

            // Сбрасываем кеш фото, чтобы аватар перерисовался в переиспользованном контейнере.
            photo = null;

            animationsChangeImage ??= new Helpers.Animations.AnimationsChangeImage(AvatarImage, this.DispatcherQueue);

            update();
        }
        Helpers.Animations.AnimationsChangeImage animationsChangeImage;
        PlayListVK playListVK = null;

        // Ключ плейлиста, для которого уже построен PlayListVK — чтобы не пересоздавать его
        // на каждом update() и не сбивать DataContext дочерних TrackControl.
        private string _playListVKKey;

        // Защита от повторного входа в update() (перевызов DataContext во время отрисовки).
        private bool _updating;

        Uri photo;
        ObservableCollection<ExtendedAudio> extendedAudios = new ObservableCollection<ExtendedAudio>();

        private void update()
        {
            if (_PlayList?.Playlist == null)
                return;

            // Перевызов update() во время выполнения (например, повторный DataContextChanged) — игнорируем.
            if (_updating)
                return;

            _updating = true;
            try
            {
                // PlayListVK пересоздаём только при фактической смене плейлиста.
                // Раньше он создавался всегда — из-за этого заново наполнялся listAudio
                // и пересобирался extendedAudios, что сбивало DataContext у TrackControl.
                if (playListVK == null || _playListVKKey != _appliedPlaylistKey)
                {
                    playListVK = new PlayListVK(_PlayList, DispatcherQueue);
                    _playListVKKey = _appliedPlaylistKey;
                }

                if (!string.IsNullOrWhiteSpace(_PlayList.Percentage) &&
                    double.TryParse(_PlayList.Percentage.Replace(".", ","), out var percentage))
                {
                    PercentsTXT.Text = Math.Round(percentage * 100) + "%";
                }

                PercentsDescrTXT.Text = _PlayList.PercentageTitle;
                PlayListNameTXT.Text = _PlayList.Playlist.Title ?? string.Empty;

                // Цвет градиента приходит с сервера и может быть пустым/невалидным.
                if (!string.IsNullOrWhiteSpace(_PlayList.Color))
                {
                    try
                    {
                        var color = GetColorFromHex(_PlayList.Color);
                        var transparent = color;
                        transparent.A = 50;

                        gradStart.Color = color;
                        gradStop.Color = transparent;
                    }
                    catch
                    {
                        // Некорректный цвет — оставляем предыдущий градиент.
                    }
                }


                // User.Photo — геттер, возвращающий любое доступное фото профиля.
                Uri ph = _PlayList.Playlist.userOwner?.Photo
                         ?? _PlayList.Playlist.groupOwner?.Photo100;
                if (ph != photo)
                {
                    AvatarImage.Opacity = 0;
                    photo = ph;
                }

                // Аватар загружаем только при наличии URL, иначе Image остаётся пустым.
                if (ph != null)
                    animationsChangeImage.ChangeImageWithAnimation(ph);


                UserNameTXT.Text = _PlayList.Playlist.OwnerName;

                SyncExtendedAudios(playListVK.listAudio);
            }
            finally
            {
                _updating = false;
            }
        }

        /// <summary>
        /// Синхронизирует список треков без сброса DataContext.
        /// Вместо Clear()+Add (что пересоздаёт контейнеры и сбивает DataContext
        /// у TrackControl) обновляем коллекцию in-place: удаляем лишние элементы с конца,
        /// обновляем совпадающие по ключу и добавляем только новые.
        /// Если состав треков идентичен — не трогаем коллекцию вообще.
        /// </summary>
        private void SyncExtendedAudios(System.Collections.Generic.IList<ExtendedAudio> source)
        {
            if (source == null)
                return;

            bool same = source.Count == extendedAudios.Count;
            if (same)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    if (!SameTrack(source[i], extendedAudios[i]))
                    {
                        same = false;
                        break;
                    }
                }
            }

            // Состав тот же — не пересобираем, DataContext треков не трогаем.
            if (same)
                return;

            // Обновляем совпадающие по ключу элементы, чтобы не менять ссылки (и DataContext).
            int common = Math.Min(source.Count, extendedAudios.Count);
            for (int i = 0; i < common; i++)
            {
                if (!SameTrack(source[i], extendedAudios[i]))
                    extendedAudios[i] = source[i];
            }

            // Удаляем лишние с конца.
            for (int i = extendedAudios.Count - 1; i >= source.Count; i--)
                extendedAudios.RemoveAt(i);

            // Добавляем недостающие в конец.
            for (int i = extendedAudios.Count; i < source.Count; i++)
                extendedAudios.Add(source[i]);
        }

        /// <summary>
        /// Сравнивает два трека по ключу (Id + OwnerId + AccessKey), а не по ссылке.
        /// </summary>
        private static bool SameTrack(ExtendedAudio a, ExtendedAudio b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a?.audio == null || b?.audio == null) return false;

            return a.audio.Id == b.audio.Id
                && a.audio.OwnerId == b.audio.OwnerId
                && a.audio.AccessKey == b.audio.AccessKey;
        }

        private void StackPanel_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (_PlayList?.Playlist == null)
                return;

            if (e.GetCurrentPoint(sender as UIElement).Properties.IsLeftButtonPressed)
            {
                MainView.OpenPlayList(_PlayList.Playlist);
            }
        }

        private void StackPanel_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            HideAnimation.Pause();
            ShowAnimation.Begin();
        }

        private void StackPanel_PointerExited(object sender, PointerRoutedEventArgs e)
        {

            ShowAnimation.Pause();
            HideAnimation.Begin();
        }
    }
}

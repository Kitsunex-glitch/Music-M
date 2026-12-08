using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using MusicX.Core.Exceptions.Boom;
using MusicX.Core.Models;
using System;
using System.Linq;
using System.Threading.Tasks;
using VK_UI3.DB;
using VK_UI3.Views.LoginWindow;
using VK_UI3.Views.Tabs;
using VK_UI3.Views.Share;
using VK_UI3.VKs;
using VK_UI3.VKs.IVK;
using VkNet.Model;
using VkNet.Model.Attachments;
using VkNet.Model.RequestParams;
using VkNet.Utils;
using static VK_UI3.Views.SectionView;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace VK_UI3.Views
{

    public class WaitParameters
    {
        public SectionType sectionType;
        public string SectionID;
        public Section section;
        public IVKGetAudio iVKGetAudio;
        public OpenedPlayList openedPlayList;
        public AudioPlaylist Playlist;
        public Object moreParams;
        public MainView mainView;
        public string searchText;
    }

    public sealed partial class WaitView : Microsoft.UI.Xaml.Controls.Page, IDisposable
    {
        public WaitView()
        {
            this.InitializeComponent();
            this.Loaded += WaitView_Loaded;
            this.Unloaded += WaitView_Unloaded;
        }

        private void WaitView_Loaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            // Загрузку запускает OnNavigatedTo (вместе с показом индикатора):
            // Loaded может не сработать при повторном показе кэшированной вкладки.
            MainWindow.onRefreshClicked -= MainWindow_onRefreshClicked;
            MainWindow.onRefreshClicked += MainWindow_onRefreshClicked;
        }

        WaitParameters waitParameters;

        private NavigationTransitionInfo GetNavigationTransitionInfo()
        {
            var setting = SettingsTable.GetSetting("disableNavigationAnimations");
            bool animationsDisabled = setting != null && setting.settingValue == "1";
            return animationsDisabled ? null : new DrillInNavigationTransitionInfo();
        }

        private void WaitView_Unloaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            MainWindow.onRefreshClicked -= MainWindow_onRefreshClicked;
            this.handlerContainer.Handler = null;
            // Подписку на Loaded НЕ снимаем: страница переиспользуется вкладкой,
            // и после возврата на неё загрузка должна работать снова.
        }


        private void MainWindow_onRefreshClicked(object sender, EventArgs e)
        {
            // Стек навигации теперь принадлежит вкладке: проверяем фрейм именно этой страницы,
            // а не активной вкладки (страница может жить в неактивной вкладке).
            var ownerFrame = this.Frame;
            if (ownerFrame == null || ownerFrame.Content != this)
            {
                return;
            }

            // Вкладка может принадлежать любому окну с вкладками (главное окно,
            // полноэкранный плеер, будущие окна) — обновляем страницу, только если
            // её вкладка активна в своей оболочке.
            if (!IsActiveTabOf(MainView.TabManagerInstance, ownerFrame) &&
                !IsActiveTabOf(TabShellRegistry.FullScreen?.Tabs, ownerFrame))
            {
                return;
            }

            ShowLoadingOverlay(true);
            LoadAsync();
        }

        /// <summary>Фрейм принадлежит активной вкладке указанного реестра.</summary>
        private static bool IsActiveTabOf(TabManager manager, Microsoft.UI.Xaml.Controls.Frame frame)
        {
            var active = manager?.ActiveTab;
            return active != null && active.ContentFrame?.frameCurrent?.Frame == frame;
        }

        /// <summary>
        /// Вкладка этой страницы живёт в главном окне.
        /// Панель поиска есть только у главного окна — остальные окна с вкладками
        /// (плеер и будущие окна) её не показывают.
        /// </summary>
        private bool IsTabHostedByMainWindow()
        {
            var ownerFrame = this.Frame;
            if (ownerFrame == null)
                return false;

            var mainTabs = MainView.TabManagerInstance;
            if (mainTabs == null)
                return false;

            // Достаточно найти фрейм среди вкладок главного окна (активных или нет).
            return mainTabs.FindByFrame(ownerFrame) != null;
        }

        /// <summary>Показывает/скрывает оверлей-индикатор загрузки на всю область вкладки.</summary>
        private void ShowLoadingOverlay(bool visible)
        {
            if (LoadingOverlay == null)
                return;

            LoadingOverlay.Visibility = visible ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        }




        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            // Без дублей: подписка не снималась при уходе со страницы.
            frameSection.Navigated -= FrameSection_Navigated;
            frameSection.Navigated += FrameSection_Navigated;

            var waitView = e.Parameter as WaitParameters;
            if (waitView == null)
            {
                ShowLoadingOverlay(false);
                return;
            }

            waitParameters = waitView;

            // Индикатор и загрузка запускаются вместе: LoadAsync гасит оверлей
            // в finally, поэтому «висящего» индикатора не будет.
            ShowLoadingOverlay(true);
            _ = LoadAsync();
        }

        private void FrameSection_Navigated(object sender, NavigationEventArgs e)
        {

            frameSection.BackStack.Clear();
        }

        private void FrameSection_Navigating(object sender, NavigatingCancelEventArgs e)
        {

        }

        private async Task LoadArtistSection(string artistId)
        {
            try
            {
                var artist = await VK.vkService.GetAudioArtistAsync(artistId);
                loadSection(artist.Catalog.DefaultSection);
            }
            catch (Exception ex)
            {
                throw ex;
            }
        }


        private async Task LoadUserCestion(string ownerID)
        {
            try
            {
                var artist = await VK.vkService.GetAudioUser(ownerID);
                loadSection(artist.Catalog.DefaultSection);
            }
            catch (Exception ex)
            {

                throw ex;
            }
        }

        private async Task LoadSearchSection(string query)
        {
            try
            {
                if (query == null)
                    return;

                var res = await VK.vkService.GetAudioSearchAsync(query);

                if (query == null)
                {

                    try
                    {
                        res.Catalog.Sections[0].Blocks[1].Suggestions = res.Suggestions;
                        // loadBlocks(res.Catalog.Sections[0].Blocks);
                        //   nowOpenSearchSug = true;
                    }
                    catch (Exception ex)
                    {
                        // frameSection.Navigate(typeof(SectionView), section, new DrillInNavigationTransitionInfo());
                        // loadBlocks(res.Catalog.Sections[0].Blocks);
                    }
                    frameSection.Navigate(typeof(SectionView), res.Catalog.Sections[0], GetNavigationTransitionInfo());
                    return;
                }

                // nowOpenSearchSug = false;

                loadSection(res.Catalog.DefaultSection);
            }
            catch (Exception ex)
            {

                throw ex;
            }
        }

        public class HandlerContainer
        {
            public EventHandler Handler { get; set; }

            public EventHandler HandlerException { get; set; }
           
        }
        HandlerContainer handlerContainer = new HandlerContainer();
        public async Task LoadAsync()
        {


            try
            {
                // Заголовок вкладки: сразу по параметрам (если название уже известно),
                // затем — после загрузки данных (плейлист, раздел VK).
                ApplyTabTitle();

                await (waitParameters.sectionType switch
                {
                    SectionType.None => loadSection(waitParameters.SectionID),
                    SectionType.Artist => LoadArtistSection(waitParameters.SectionID),
                    SectionType.UserSection => LoadUserCestion(waitParameters.SectionID),

                    SectionType.Search => string.IsNullOrEmpty(waitParameters.searchText) ?
                                             loadSection(waitParameters.SectionID) :
                                             LoadSearchSection(waitParameters.searchText),

                    SectionType.PlayList => LoadPlayList(handlerContainer),
                    SectionType.UserPlayListList => UserPlayListList(),
                    SectionType.MyListAudio => LoadMyAudioList(handlerContainer),
                    SectionType.ConversDialogs => LoadDialogs(),
                    SectionType.LoadFriends => LoadFriends(),
                    SectionType.CustomIVKGetAudio => LoadCustomiVKGetAudio(handlerContainer),
                    SectionType.WhatListening => Task.Run(() =>
                    {
                        this.DispatcherQueue.TryEnqueue(() =>
                        {
                            frameSection.Navigate(typeof(WhatListeningPage), null, GetNavigationTransitionInfo());
                        });
                    }),

                    _ => throw new ArgumentOutOfRangeException()
                });
                ;

                // Панель поиска есть только в главном окне: во вкладках других окон
                // (полноэкранного плеера, будущих окон с вкладками) её нет, поэтому
                // строку поиска трогаем, только если вкладка принадлежит главному окну.
                if (MainView.mainView != null && IsTabHostedByMainWindow())
                {
                    if (waitParameters.sectionType == SectionType.Search)
                    {
                        MainView.mainView.showSearch();
                    }
                    else
                    {
                        MainView.mainView.hideSearch();
                    }
                }
            }
            catch (Exception ex)
            {
                frameSection.Navigate(typeof(ErrorPage), ex, new DrillInNavigationTransitionInfo());
            }
            finally
            {
                // Контент загружен (или показана ошибка) — убираем индикатор.
                ShowLoadingOverlay(false);

                // Данные загрузились — уточняем название вкладки (например, имя плейлиста).
                ApplyTabTitle();
            }
        }

        /// <summary>
        /// Обновляет заголовок вкладки по открытому содержимому.
        /// Ручное переименование пользователем не перезаписывается.
        /// </summary>
        private void ApplyTabTitle()
        {
            try
            {
                var frame = this.Frame;
                if (frame == null)
                    return;

                var tab = MainView.TabManagerInstance?.FindByFrame(frame)
                          ?? TabShellRegistry.FullScreen?.Tabs?.FindByFrame(frame);

                if (tab == null || tab.IsPinned || tab.IsUserRenamed)
                    return;

                TabTitleResolver.Apply(tab, waitParameters);

                // Плейлист может догрузиться позже — подписываемся один раз.
                var source = waitParameters?.iVKGetAudio;
                if (source != null && !_nameUpdatesHooked)
                {
                    _nameUpdatesHooked = true;
                    source.onNameUpdated.AddHandler((_, _) =>
                        DispatcherQueue.TryEnqueue(ApplyTabTitle));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[WaitView] ApplyTabTitle failed: {ex.Message}");
            }
        }

        private bool _nameUpdatesHooked;



        private async Task LoadDialogs()
        {

            _ = Task.Run(async () =>
            {
                var parameters = new GetConversationsParams();
                parameters.Count = 50;
                parameters.Offset = 0;
                parameters.Extended = true;
                parameters.Fields = new string[] {
                "photo_max_orig",
                "online",
                "can_write_private_message"
            };

                var a = (await VK.api.Messages.GetConversationsAsync(parameters));

                ConversationsListParams conversationsListParams;
                if (waitParameters.moreParams != null && waitParameters.moreParams is ConversationsListParams paramss)
                    conversationsListParams = paramss;
                else
                    conversationsListParams = new();
                conversationsListParams.result = a;
                if (a.Count < 50)
                    conversationsListParams.itsAll = true;

                this.DispatcherQueue.TryEnqueue(() =>
                {
                    frameSection.Navigate(typeof(ConversationsList), conversationsListParams, new DrillInNavigationTransitionInfo());
                });
            });

        }

        private async Task LoadFriends()
        {

            await Task.Run(async () =>
            {
                var parameters = new VkParameters
            {
                { "count", 25 },
                { "fields", "can_see_audio,photo_50,online,online,photo_100,photo_200_orig,status,nickname,can_write_private_message"},
                { "offset", 0 },
                { "order", "name" }
            };

                var a = (await VK.api.CallAsync("friends.get", parameters)).ToVkCollectionOf<User>(
                    x => parameters["fields"] != null
                          ? x
                          : new User
                          {
                              Id = x
                          }
                    );
                FriendsListParametrs userPlayListParameters;
                if (waitParameters.moreParams != null && waitParameters.moreParams is FriendsListParametrs paramss)
                    userPlayListParameters = paramss;
                else
                    userPlayListParameters = new();
                if (a.Count < 25)
                    userPlayListParameters.itsAll = true;
                userPlayListParameters.friends = a;
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    frameSection.Navigate(typeof(FriendsList), userPlayListParameters, new DrillInNavigationTransitionInfo());
                });
            });
        }

        private async Task UserPlayListList()
        {
            await Task.Run(async () =>
            {
                var id = long.Parse(waitParameters.SectionID);
                var list = await VK.api.Audio.GetPlaylistsAsync(id, 100);
                UserPlayListParameters userPlayListParameters = new UserPlayListParameters();
                userPlayListParameters.VKaudioPlaylists = list;
                userPlayListParameters.UserId = id;
                userPlayListParameters.offset = 100;
                userPlayListParameters.LoadedAll = (list.Count != 100);
                userPlayListParameters.openedPlayList = waitParameters.openedPlayList;

                this.DispatcherQueue.TryEnqueue(() =>
                {
                    frameSection.Navigate(typeof(UserPlayList), userPlayListParameters, new DrillInNavigationTransitionInfo());
                });
            });
        }

        private async Task LoadPlayList(HandlerContainer handlerContainer)
        {
            await Task.Run(async () =>
            {
                if (waitParameters.iVKGetAudio == null)
                    waitParameters.iVKGetAudio = new PlayListVK(this.waitParameters.Playlist, this.DispatcherQueue);

                if (waitParameters.iVKGetAudio.listAudio.Count != 0)
                {
                    this.DispatcherQueue.TryEnqueue(() =>
                    {
                        frameSection.Navigate(typeof(PlayListPage), waitParameters.iVKGetAudio, new DrillInNavigationTransitionInfo());
                    });
                }
                else
                {

                    handlerContainer.Handler = (sender, e) =>
                        {
                            //    iVKGetAudio.onListUpdate.RemoveHandler(handlerContainer.Handler);
                            this.DispatcherQueue.TryEnqueue(async () =>
                            {
                                handlerContainer.Handler = null; // Освободить ссылку на обработчик
                                frameSection.Navigate(typeof(PlayListPage), waitParameters.iVKGetAudio, new DrillInNavigationTransitionInfo());
                            });
                            waitParameters.iVKGetAudio.onListUpdate -= (handlerContainer.Handler);
                        };
                    waitParameters.iVKGetAudio.onListUpdate += (handlerContainer.Handler);
                    if (!waitParameters.iVKGetAudio.getLoadedTracks)
                        waitParameters.iVKGetAudio.GetTracks();
                }
            });
        }

        private async Task LoadMyAudioList(HandlerContainer handlerContainer)
        {
            waitParameters.iVKGetAudio = new UserAudio(AccountsDB.activeAccount.id, this.DispatcherQueue);

            handlerContainer.Handler = (sender, e) =>
            {

                this.DispatcherQueue.TryEnqueue(async () =>
                {

                    handlerContainer.Handler = null;
                    frameSection.Navigate(typeof(PlayListPage), waitParameters.iVKGetAudio, new DrillInNavigationTransitionInfo());
                });
                waitParameters.iVKGetAudio.onListUpdate -= (handlerContainer.Handler);
                waitParameters.iVKGetAudio.onErrorLoad += (handlerContainer.HandlerException);
            };

            handlerContainer.HandlerException = (sender, e) =>
            {

                this.DispatcherQueue.TryEnqueue(async () =>
                {
                    handlerContainer.Handler = null;
                    frameSection.Navigate(typeof(ErrorPage), (e as ErrorLoad).exception.Message, new DrillInNavigationTransitionInfo());


                });
                waitParameters.iVKGetAudio.onListUpdate -= (handlerContainer.Handler);
                waitParameters.iVKGetAudio.onErrorLoad += (handlerContainer.HandlerException);
            };


            waitParameters.iVKGetAudio.onListUpdate += (handlerContainer.Handler);
            waitParameters.iVKGetAudio.onErrorLoad += (handlerContainer.HandlerException);

        }

        private async Task LoadCustomiVKGetAudio(HandlerContainer handlerContainer)
        {
            if (waitParameters.iVKGetAudio.listAudio.Count == 0)
            {
                handlerContainer.Handler = async (sender, e) =>
                {
                    this.DispatcherQueue.TryEnqueue(async () =>
                    {

                        handlerContainer.Handler = null;
                        frameSection.Navigate(typeof(PlayListPage), waitParameters.iVKGetAudio, new DrillInNavigationTransitionInfo());
                    });
                    waitParameters.iVKGetAudio.onListUpdate -= handlerContainer.Handler;
                };

                waitParameters.iVKGetAudio.GetTracks();
                waitParameters.iVKGetAudio.onListUpdate += handlerContainer.Handler;
            }
            else
            {
                this.DispatcherQueue.TryEnqueue(async () =>
                {
                    frameSection.Navigate(typeof(PlayListPage), waitParameters.iVKGetAudio, new DrillInNavigationTransitionInfo());
                });
            }
        }


        private async Task loadSection(string sectionID, bool showTitle = false)
        {
            await Task.Run(async () =>
            {
                try
                {
                    var sectin = await VK.vkService.GetSectionAsync(sectionID);
                    this.waitParameters.section = sectin.Section;
                    this.DispatcherQueue.TryEnqueue(() =>
                    {
                        frameSection.Navigate(typeof(SectionView), waitParameters.section, new DrillInNavigationTransitionInfo());
                    });
                }
                catch (VkNet.Exception.VkApiException ex) when (IsAccessDenied(ex))
                {
                    // VK вернул «Access denied». VkNet мапит код 15 на CannotBlacklistYourselfException
                    // (а также 500/201 и др. на *AccessDeniedException), но реальная причина —
                    // у токена нет доступа к этому разделу. Показываем понятное сообщение
                    // вместо «сырого» текста и указываем проблемный sectionID.
                    throw new InvalidOperationException(
                        $"Нет доступа к разделу «{sectionID}». " +
                        "Возможно, он недоступен для вашего аккаунта или у токена нет нужных прав. " +
                        $"Код ошибки VK: {ex.ErrorCode}.", ex);
                }
                // Прочие исключения пробрасываются как есть (без «throw ex», чтобы не портить стек).
            });
        }

        /// <summary>
        /// Определяет, является ли исключение VkNet «отказом в доступе» к разделу.
        /// <para>
        /// Проверяем и по коду ошибки (15 — общий Access denied, 500 — PermissionDenied,
        /// 201 — AudioAccessDenied), и по имени типа исключения (VkNet мапит один и тот же
        /// ответ на разные типы — CannotBlacklistYourselfException, AccessDeniedException,
        /// *AccessDeniedException), и по тексту «Access denied». Это надёжнее, чем только
        /// код, потому что у VkApiMethodInvokeException свойство ErrorCode — «new» и при
        /// обращении через базовый тип VkApiException может читаться как 0.
        /// </para>
        /// </summary>
        private static bool IsAccessDenied(System.Exception ex)
        {
            if (ex is VkNet.Exception.VkApiMethodInvokeException methodEx)
            {
                if (methodEx.ErrorCode is 15 or 500 or 201)
                    return true;
            }

            var typeName = ex.GetType().Name;
            if (typeName.Contains("AccessDenied", StringComparison.OrdinalIgnoreCase)
                || typeName.Contains("CannotBlacklistYourself", StringComparison.OrdinalIgnoreCase)
                || typeName.Contains("PermissionDenied", StringComparison.OrdinalIgnoreCase))
                return true;

            return ex.Message.Contains("Access denied", StringComparison.OrdinalIgnoreCase);
        }

        public void Dispose()
        {
            MainWindow.onRefreshClicked -= MainWindow_onRefreshClicked;
            this.handlerContainer.Handler = null;
        }
    }
}

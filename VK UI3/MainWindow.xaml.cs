#define SKIP_ERROR_PRONE_CODE
using DevWinUI;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using SetupLib;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using VK_UI3.DB;
using DevWinUI;

using VK_UI3.DownloadTrack;
using VK_UI3.Helpers;
using VK_UI3.Services;
using VK_UI3.Views;
using VK_UI3.Views.LoginWindow;
using VK_UI3.Views.Notification;
using VK_UI3.Views.Upload;
using VK_UI3.VKs;
using Windows.Foundation;
using Windows.Media;
using Windows.UI.ViewManagement;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using VK_UI3.Views.FullScreen;
using VK_UI3.Views.ModalsPages;
using VK_UI3.Views.Tabs;
using WinRT.Interop;

namespace VK_UI3
{
    public sealed partial class MainWindow : Microsoft.UI.Xaml.Window
    {
        #region Fields and Properties
        internal static HWND hvn;
        AppWindow m_AppWindow = null;
        public static MainWindow mainWindow;
        public static DispatcherQueue dispatcherQueue { get; private set; }
        public static Frame contentFrame;
        public static EventHandler updateMica;
        public static EventHandler onRefreshClicked;
        public EventHandler onBackClicked;
        public ConfettiService ConfettiService { get; private set; }
        public static WeakEventManager onDownloadClicked = new WeakEventManager();
        public static DownloadFileWithProgress downloadFileWithProgress = null;

        private Microsoft.Win32.SafeHandles.SafeFileHandle iIcon;

        private FullScreenPlayerController _fullScreenController;
        private bool _isFullScreenPlayerActive;

        /// <summary>Двусторонняя интеграция с виджетом Xbox Game Bar (может быть неактивна в Unpacked).</summary>
        private GameBarIntegrationService _gameBarIntegration;
        private bool _gameBarInitialized;

        private delegate IntPtr WinProc(HWND hWnd, uint Msg, WPARAM wParam, IntPtr lParam);
        private WinProc newWndProc = null;
        private IntPtr oldWndProc = IntPtr.Zero;
        private bool addClosed = false;
        public bool justClose = false;

        /// <summary>
        /// true, если приложение закрывается в рамках самообновления.
        /// В этом режиме нужно игнорировать логику трея, диалоги о загрузках
        /// и любые попытки отменить закрытие — приложение должно завершиться
        /// как можно быстрее, чтобы установщик смог заменить файлы.
        /// </summary>
        public static bool IsUpdating = false;
        private Microsoft.UI.Xaml.DispatcherTimer _twitchCheckTimer;
        #endregion

        #region Constants
        private const uint WM_GETMINMAXINFO = 0x0024;
        #endregion

        #region Initialization
        public MainWindow()
        {
            InitializeSystemIntegration();

            InitializeComponent();
            InitializeWindowProperties();
            InitializeEventHandlers();
            InitializeUIComponents();
            InitializeNavigation();
            MediaPlayerService.Initialize(this);

            // Интеграцию с Xbox Game Bar инициализируем ОТЛОЖЕННО — после того как
            // окно полностью активировано (см. MainWindow_Activated). Запуск WinRT/AppService
            // прямо в конструкторе окна приводит к падению XAML (0xC000027B).
            _gameBarIntegration = new GameBarIntegrationService();
        }

        private void InitializeWindowProperties()
        {
            m_AppWindow = this.AppWindow;
            mainWindow = this;
            contentFrame = ContentFrame;
            this.ExtendsContentIntoTitleBar = true;
            this.SetTitleBar(AppTitleBar);
        }

        private void InitializeEventHandlers()
        {
            this.Closed += MainWindow_CloseRequested;

            // Активное окно определяет, куда открываются вкладки (главное окно или плеер).
            this.Activated += MainWindow_Activated;
            this.Closed += MainWindow_UnregisterShell;

            AppTitleBar.Loaded += AppTitleBar_Loaded;
            AppTitleBar.SizeChanged += AppTitleBar_SizeChanged;
            ContentFrame.Navigated += ContentFrame_Navigated;

            PlayListDownload.OnEndAllDownload += OnEndAllDownload_Event;
            VK_UI3.Views.Tasks.TaskAction.tasks.CollectionChanged += Tasks_CollectionChanged;
            VK_UI3.Views.Notification.Notification.Notifications.CollectionChanged += Notifications_CollectionChanged;
            UploadTrack.UploadsTracks.CollectionChanged += UploadsTracks_CollectionChanged;

            AnimatedButton.AnimationCompleted += ResizeTabBar;
            DownLoadBTN.AnimationCompleted += ResizeTabBar;
            BackBTN.AnimationCompleted += ResizeTabBar;
            ProfilesBTN.AnimationCompleted += ResizeTabBar;
            UploadBTN.AnimationCompleted += ResizeTabBar;

        }

        /// <summary>
        /// Главное окно получило фокус — оно становится активной оболочкой для навигации.
        /// </summary>
        private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            var isActive = args.WindowActivationState != WindowActivationState.Deactivated;

            VK_UI3.Views.MainView.mainView?.SetWindowActive(isActive);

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

        private UISettings _uiSettings;

        // Win32 API функции
        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);


        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        // Константы стилей
        private const int GWL_EXSTYLE = -20;
        private const uint WS_EX_TOOLWINDOW = 0x00000080;

        private TrayIconManager _trayIconManager = null;
        public void HideFromTaskbar()
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero)
                return;

            var extendedStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            SetWindowLongPtr(hwnd, GWL_EXSTYLE,
                (IntPtr)(extendedStyle.ToInt64() | WS_EX_TOOLWINDOW));

            ShowWindow(hwnd, 0);
        }
        private const int WS_EX_APPWINDOW = 0x00040000;

        public void ShowWindowAgain()
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero)
                return;

            // Получаем текущие расширенные стили
            IntPtr extendedStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);

            // Убираем флаг WS_EX_TOOLWINDOW
            extendedStyle = (IntPtr)(extendedStyle.ToInt64() & ~WS_EX_TOOLWINDOW);

            // Опционально: добавляем WS_EX_APPWINDOW для явного указания на показ в панели задач
            extendedStyle = (IntPtr)(extendedStyle.ToInt64() | WS_EX_APPWINDOW);

            // Устанавливаем обновлённые стили
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, extendedStyle);

            var hWnd = WindowNative.GetWindowHandle(this);
            ShowWindow(hWnd, 5); // Показать окно
            _trayIconManager?.HideTrayIcon();
        }




        private void SetRegionsForCustomTitleBar()
        {
            // Specify the interactive regions of the title bar.
            if (AppTitleBar.XamlRoot == null)
                return;
            double scaleAdjustment = AppTitleBar.XamlRoot.RasterizationScale;
            var nonClientInputSrc = InputNonClientPointerSource.GetForWindowId(m_AppWindow.Id);


            // Получите все дочерние элементы StackPanel
            var children = AppTitleBar.Children;

            // Создайте список для хранения прямоугольников каждого элемента
            List<Windows.Graphics.RectInt32> rects = new List<Windows.Graphics.RectInt32>();

            foreach (var child in children)
            {
                var frameworkElement = child as FrameworkElement;
                // Пропустите TitIcon и AppTitle
                if (frameworkElement.Name == "TitIcon" || frameworkElement.Name == "AppTitle")
                    continue;

                // Получите границы каждого элемента
                var transform = child.TransformToVisual(null);
                var bounds = transform.TransformBounds(new Rect(0, 0, frameworkElement.ActualWidth, frameworkElement.ActualHeight));

                // Преобразуйте координаты DPI

                var rect = new Windows.Graphics.RectInt32(
                    _X: (int)Math.Round(bounds.X * scaleAdjustment),
                    _Y: (int)Math.Round(bounds.Y * scaleAdjustment),
                    _Width: (int)Math.Round(bounds.Width * scaleAdjustment),
                    _Height: (int)Math.Round(bounds.Height * scaleAdjustment)
                );

                // Добавьте прямоугольник в список
                rects.Add(rect);
            }

            // Установите области, которые будут прозрачными для кликов мыши
            nonClientInputSrc.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());


        }

        private void ResizeTabBar()
        {
            SetRegionsForCustomTitleBar();
        }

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
        internal bool AttachLyricsToFullScreen(Microsoft.UI.Xaml.Controls.ContentControl host)
        {
            return _fullScreenController?.AttachLyrics(host) ?? false;
        }

        /// <summary>Возвращает LyricsPage из окна полноэкранного плеера в MainView.</summary>
        internal void DetachLyricsFromFullScreen(Microsoft.UI.Xaml.Controls.ContentControl host)
        {
            _fullScreenController?.DetachLyrics(host);
        }

        #endregion

        private void InitializeUIComponents()
        {
            VK.api.RequestsPerSecond = 150;
            CheckMica();
            updateMica += OnUpdateMica;

            AppWindowTitleBar m_TitleBar = m_AppWindow.TitleBar;
            m_TitleBar.ButtonForegroundColor = (Application.Current.RequestedTheme == ApplicationTheme.Dark)
                ? Colors.White : Colors.Black;

            _uiSettings = new UISettings();
            _uiSettings.ColorValuesChanged += UI_ColorValuesChanged;
        }

        private void InitializeSystemIntegration()
        {
            
            dispatcherQueue = this.DispatcherQueue;
            SubClassing();

            // Инициализируем сервис горячих клавиш после создания оконной процедуры
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd != IntPtr.Zero)
            {
                HotkeyService.Initialize(hwnd, this.DispatcherQueue);
            }

            string assetsPath;
            try
            {
                 assetsPath = Windows.ApplicationModel.Package.Current.InstalledLocation.Path;
            }
            catch (InvalidOperationException)
            {
                assetsPath = Path.Combine(AppContext.BaseDirectory, "Assets");
            }
            string iconPath = Path.Combine(assetsPath, "icon.ico");
            LoadIcon(iconPath);

            hvn = (HWND)WinRT.Interop.WindowNative.GetWindowHandle(this);
        }

        private void InitializeNavigation()
        {
            if (SettingsTable.GetSetting("createShortcut") is null)
            {
               _= ShortcutManager.CreateDesktopShortcutAsync();
                SettingsTable.SetSetting("createShortcut", "1");

                if (!Packaged.IsPackaged())
                {
                   _= ShortcutManager.CreateStartMenuShortcutAsync();
                }
            }

            var navigationInfo = new NavigationInfo { SourcePageType = this };
            if (AccountsDB.GetAllAccounts().Count == 0)
            {
                GoLogin();
            }
            else
            {
                ContentFrame.Navigate(typeof(MainView), navigationInfo, new DrillInNavigationTransitionInfo());
            }
        }

        #endregion

        #region Window Management
        private void MainWindow_CloseRequested(object sender, WindowEventArgs args)
        {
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
        #endregion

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

        #region Title Bar and Regions Management
        private void AppTitleBar_Loaded(object sender, RoutedEventArgs e)
        {
            if (ExtendsContentIntoTitleBar)
            {
                MainWindow_hideDownload();
                MainWindow_hideRefresh();
                backBTNHide();
                UploadBTN.HideButton();
                UpdateTitleBarRegions();
            }
#if !DEBUG
            checkUpdate();
#endif
            checkNotifications();
            InitializeTwitchChecking();

            // Инициализация конфетти (снег тоже работает через ConfettiCannon,
            // поэтому сервис должен существовать ДО InitializeSnow).
            ConfettiService = new ConfettiService(ConfettiCanon);
            ConfettiService.Initialize();

            // Запуск снега (FireSnow) после создания сервиса.
            InitializeSnow();

            // Проверка версии и запуск приветственного конфетти при обновлении
            CheckVersionAndFireConfetti();
        }

        private void CheckVersionAndFireConfetti()
        {
            try
            {
                var assemblyVersion = Assembly.GetExecutingAssembly().GetName().Version;
                var currentVersion = $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}.{assemblyVersion.Revision}";

                var savedVersion = SettingsTable.GetSetting("appVersion");
                if (savedVersion == null || savedVersion.settingValue != currentVersion)
                {
                    SettingsTable.SetSetting("appVersion", currentVersion);

                    // Разовая миграция настроек FFMPEG на быстрые значения по умолчанию
                    // (старые дефолты буфера/флагов вызывали долгий старт воспроизведения).
                    VK_UI3.Services.FfmpegSettingsManager.ApplyPerformanceMigration();

                    // Если конфетти включено, запускаем приветственный салют
                    if (ConfettiService != null)
                    {
                        ConfettiService.FireSchoolPrideConfetti();
                    }
                }
            }
            catch
            {
                // Игнорируем ошибки при проверке версии
            }
        }

        private async void checkNotifications()
        {
            try
            {
                var not = new Helpers.NotificationsGetter();
                var notifs = await not.GetNotificationsAsync();

                foreach (var item in notifs)
                {
                    try
                    {
                        // Преобразуем кнопки из нового формата
                        var buttons = new List<ButtonNotification>();
                        if (item.Buttons != null && item.Buttons.Count > 0)
                        {
                            foreach (var btn in item.Buttons)
                            {
                                buttons.Add(CreateButtonNotification(btn));
                            }
                        }
                        // Для обратной совместимости: если есть Links, но нет Buttons
                        else if (item.Links != null && item.Links.Count > 0)
                        {
                            foreach (var link in item.Links)
                            {
                                buttons.Add(CreateButtonNotification(link));
                            }
                        }

                        // Создаем поле ввода, если есть
                        InputField inputField = null;
                        if (item.Input != null)
                        {
                            inputField = new InputField(
                                item.Input.Type,
                                item.Input.Placeholder,
                                item.Input.Required,
                                item.Input.MaxLength,
                                ""
                            );
                        }

                        // Определяем, нужно ли показывать до ответа
                        bool showUntilAnswered = item.Type == NotificationType.Survey && item.ShowUntilAnswered;

                        // Создаем уведомление
                        if (item.Type == NotificationType.Survey)
                        {
                            new Notification(
                                item.Header,
                                item.Message,
                                buttons,
                                inputField,
                                showUntilAnswered,
                                item.DismissButton,
                                item.Id
                            );
                        }
                        else
                        {
                            // Стандартное уведомление (для обратной совместимости используем старый конструктор)
                            // Но поддерживаем список кнопок
                            var notification = new Notification(item.Header, item.Message);
                            notification.Type = NotificationType.Standard;
                            notification.Buttons.AddRange(buttons);
                            if (inputField != null)
                                notification.InputField = inputField;
                            // Если есть ID, устанавливаем SurveyId (может быть полезно для отслеживания)
                            if (item.Id > 0)
                                notification.SurveyId = item.Id;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Ошибка создания уведомления: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка загрузки уведомлений: {ex.Message}");
            }
        }

        private ButtonNotification CreateButtonNotification(NotificationLink link)
        {
            // Используем новый конструктор с ActionType.Url
            return new ButtonNotification(
                link.Name,
                ButtonActionType.Url,
                link.Url,
                true // закрыть уведомление после нажатия
            );
        }

        private ButtonNotification CreateButtonNotification(NotificationButton button)
        {
            // Используем конструктор с ActionType и ActionValue
            // closeNotification = true, чтобы уведомление закрывалось после нажатия
            return new ButtonNotification(
                button.Text,
                button.Action,
                button.Value,
                true
            );
        }

        #region Twitch Live Status
        /// <summary>
        /// Запускает немедленную проверку статуса стримеров и настраивает периодический опрос раз в час.
        /// </summary>
        private void InitializeTwitchChecking()
        {
            // Гарантируем наличие иконки в трее, чтобы баллон о стриме мог быть показан
            // даже когда окно скрыто в трей или приложение работает в фоне.
            EnsureTrayIcon();

            // Немедленный запрос при запуске приложения
            _ = checkTwitchStatusAsync();

            // Периодический опрос раз в час
            if (_twitchCheckTimer == null)
            {
                _twitchCheckTimer = new Microsoft.UI.Xaml.DispatcherTimer();
                _twitchCheckTimer.Interval = TimeSpan.FromHours(1);
                _twitchCheckTimer.Tick += async (s, e) => await checkTwitchStatusAsync();
                _twitchCheckTimer.Start();
            }
        }

        /// <summary>
        /// Создаёт иконку в системном трее при необходимости, чтобы можно было
        /// показывать ненавязчивый баллон о начале стрима.
        /// </summary>
        private void EnsureTrayIcon()
        {
            try
            {
                CreateTrayIconIfNeeded();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка инициализации иконки в трее: {ex.Message}");
            }
        }

        /// <summary>
        /// Создаёт иконку в трее при необходимости либо возвращает уже скрытую иконку.
        /// Настраивает обработчик левого клика (показать окно) и фабрику меню-плеера
        /// для правого клика.
        /// </summary>
        private void CreateTrayIconIfNeeded()
        {
            if (_trayIconManager == null)
            {
                var hwnd = WindowNative.GetWindowHandle(this);
                if (hwnd == IntPtr.Zero)
                    return;

                _trayIconManager = new TrayIconManager(hwnd, this);
                _trayIconManager.LeftClick += OnTrayIconLeftClick;
                _trayIconManager.ContextFlyoutFactory = BuildTrayContextFlyout;
            }
            else
            {
                _trayIconManager.ShowTrayIconAgain();
            }
        }

        /// <summary>Левый клик по иконке трея — показать и активировать главное окно.</summary>
        private void OnTrayIconLeftClick(object sender, EventArgs e)
        {
            try
            {
                ShowWindowAgain();
                Activate();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка показа окна из трея: {ex.Message}");
            }
        }

        /// <summary>
        /// Строит свежее меню-плеер для показа по правому клику на иконке трея.
        /// Создаёт <see cref="VK_UI3.Views.Tray.TrayPlayerFlyout"/>, подключает его к
        /// состоянию плеера и оборачивает в Flyout.
        /// </summary>
        private Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase BuildTrayContextFlyout()
        {
            var content = new VK_UI3.Views.Tray.TrayPlayerFlyout();
            content.OpenWindowRequested += (s, e) =>
            {
                ShowWindowAgain();
                Activate();
            };
            content.ExitRequested += (s, e) =>
            {
                justClose = true;
                DispatcherQueue.TryEnqueue(() => Application.Current.Exit());
            };

            var flyout = new Flyout
            {
                Content = content,
                Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top
            };

            // Подписываемся на открытие/закрытие, чтобы держать VM в курсе событий
            // плеера только пока меню показано.
            flyout.Opened += (s, e) => content.Attach();
            flyout.Closed += (s, e) => content.Detach();

            return flyout;
        }

        /// <summary>
        /// Определяет, стоит ли показывать баллон в трее о начале стрима.
        /// Показываем только когда главное окно не на переднем плане (скрыто в трей,
        /// свёрнуто или находится за другими окнами), чтобы не дублировать внутренний
        /// Flyout и не отвлекать от работы/игры.
        /// </summary>
        private bool ShouldShowBalloon()
        {
            try
            {
                var hwnd = WindowNative.GetWindowHandle(this);
                if (hwnd == IntPtr.Zero)
                    return false;

                // Окно свёрнуто (в т.ч. скрыто в трей) — баллон показываем.
                if (IsIconic(hwnd))
                    return true;

                // Окно невидимо (скрыто) — баллон показываем.
                if (!IsWindowVisible(hwnd))
                    return true;

                // Окно видимо, но не является активным (за другими окнами) — баллон показываем.
                return GetForegroundWindow() != hwnd;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка проверки активности окна: {ex.Message}");
                // При ошибке предпочитаем показать баллон (надёжность охвата).
                return true;
            }
        }

        /// <summary>
        /// Проверяет статус всех стримеров и создаёт уведомление для каждого живого,
        /// по которому сегодня ещё не было уведомления.
        /// </summary>
        private async Task checkTwitchStatusAsync()
        {
            try
            {
                using var service = new Helpers.TwitchStatusService();
                var statuses = await service.GetStatusesAsync();
                if (statuses == null)
                    return;

                string today = DateTime.Now.ToString("yyyy-MM-dd");

                foreach (var status in statuses)
                {
                    try
                    {

                        // Логин стримера (используется для уникального ключа и ссылки на стрим)
                        string login = status.Login;
                        if (string.IsNullOrWhiteSpace(login))
                            continue;

                        // Пропускаем, если сегодня по этому стримеру уведомление уже создавалось
                        if (DB.TwitchNotifManager.HasBeenNotified(login, today))
                            continue;

                        // Отмечаем, что по стримеру уже было уведомление сегодня
                        DB.TwitchNotifManager.MarkAsNotified(login, today);

                        CreateTwitchLiveNotification(status);

                        // Показываем ненавязчивый баллон в трее, но только когда окно не
                        // на переднем плане (скрыто/свёрнуто/в фоне) — чтобы не дублировать
                        // внутренний Flyout и не отвлекать от работы/игры.
                        if (ShouldShowBalloon())
                            ShowTwitchBalloon(status);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Ошибка обработки стримера {status.Login ?? status.user}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка проверки статусов Twitch: {ex.Message}");
            }
        }

        /// <summary>
        /// Создаёт отдельное уведомление о том, что стример сейчас в эфире.
        /// </summary>
        private static void CreateTwitchLiveNotification(Helpers.TwitchStreamStatus status)
        {
            string displayName = status.DisplayName;
            string header = $"🔴 {displayName} сейчас в эфире";

            // Отдельный кастомный UI для уведомления о стриме
            var twitchControl = new Views.Notification.TwitchNotifController();
            twitchControl.SetStream(status);

            var notification = new Notification(
                twitchControl,
                header,
                $"Стример {displayName} сейчас в эфире!"
            );
            notification.Type = NotificationType.Standard;
        }

        /// <summary>
        /// Показывает уведомления о том, что стример в эфире: системное Windows-уведомление
        /// (Action Center) и, если оно недоступно, ненавязчивый баллон в системном трее.
        /// </summary>
        private void ShowTwitchBalloon(Helpers.TwitchStreamStatus status)
        {
            try
            {
                string displayName = status.DisplayName;
                string title = $"🔴 {displayName} сейчас в эфире";
                string text = !string.IsNullOrWhiteSpace(status.title)
                    ? status.title
                    : $"Стример {displayName} начал стрим на Twitch";

                // Основной канал — системное уведомление (сохраняется в Action Center,
                // видно даже когда окно скрыто). Если оно недоступно — резерв в виде баллона.
                bool shown = Helpers.TwitchWindowsNotificationService.Show(title, text, status.Login);

                if (!shown)
                {
                    EnsureTrayIcon();
                    _trayIconManager?.ShowBalloon(title, text);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка показа уведомления о стриме: {ex.Message}");
            }
        }
        #endregion

        #region Snow (реализован через ConfettiCannon.FireSnow)
        /// <summary>
        /// Включает/выключает «снег». Снег реализован бесконечным вылетом частиц
        /// ConfettiCannon (FireSnow), управляемым настройками снежинок.
        /// </summary>
        public bool IsSnowEnabled { get; private set; }

        private void InitializeSnow()
        {
            // В новогодний период снег включается автоматически (и получает
            // праздничный вид), но только если пользователь не отключил его
            // вручную в ЭТОМ новогоднем сезоне. В следующий новогодний период
            // сезон сменится, и снег снова включится автоматически.
            if (IsNewYearPeriod())
            {
                if (IsSnowDismissedForCurrentSeason())
                {
                    // Пользователь вручную выключил снег в текущем сезоне —
                    // уважаем выбор и не включаем автоматически.
                    StopSnow();
                    return;
                }

                ApplyNewYearDefaults();
                StartSnow();
                return;
            }

            var enabledSnowSetting = SettingsTable.GetSetting("snowflakesEnabled");

            if (enabledSnowSetting == null)
            {
                InitializeSnowBySeason();
                return;
            }

            if (enabledSnowSetting.settingValue == "1")
            {
                StartSnow();
            }
            else
            {
                StopSnow();
            }
        }

        /// <summary>
        /// Ключ настройки, в котором хранится идентификатор новогоднего сезона,
        /// в котором пользователь вручную отключил снег. Пока сезон совпадает,
        /// снег не включается автоматически; со сменой сезона — включается снова.
        /// </summary>
        private const string SnowDismissedSeasonSettingKey = "snowflakesDismissedSeason";

        /// <summary>
        /// Идентификатор текущего новогоднего сезона. Уникален для каждого
        /// новогоднего периода, поэтому при переходе на следующий период
        /// значение меняется и ручное отключение «сбрасывается».
        /// Новогодний период охватывает декабрь и январь, поэтому для января
        /// сезоном считается предыдущий календарный год.
        /// </summary>
        private static string GetCurrentSeasonId()
        {
            var now = DateTime.Now;
            int seasonYear = now.Month == 1 ? now.Year - 1 : now.Year;
            return $"newyear-{seasonYear}";
        }

        /// <summary>
        /// Проверяет, отключил ли пользователь снег вручную в текущем
        /// новогоднем сезоне.
        /// </summary>
        private static bool IsSnowDismissedForCurrentSeason()
        {
            var dismissed = SettingsTable.GetSetting(SnowDismissedSeasonSettingKey);
            return dismissed != null && dismissed.settingValue == GetCurrentSeasonId();
        }

        /// <summary>
        /// Отмечает, что пользователь вручную выключил снег в текущем новогоднем
        /// сезоне. Вызывается из настроек при снятии галочки «Включить снежинки».
        /// Вне новогоднего периода ничего не записывает, чтобы не влиять на
        /// следующий новогодний сезон.
        /// </summary>
        public void MarkSnowDismissedForCurrentSeason()
        {
            if (IsNewYearPeriod())
                SettingsTable.SetSetting(SnowDismissedSeasonSettingKey, GetCurrentSeasonId());
        }

        /// <summary>
        /// Сбрасывает отметку о ручном отключении снега для текущего сезона.
        /// Вызывается при повторном включении галочки «Включить снежинки».
        /// </summary>
        public void ClearSnowDismissedForCurrentSeason()
        {
            SettingsTable.SetSetting(SnowDismissedSeasonSettingKey, string.Empty);
        }

        /// <summary>
        /// Новогодний период: с 15 декабря по 15 января включительно.
        /// </summary>
        private static bool IsNewYearPeriod()
        {
            var now = DateTime.Now;
            if (now.Month == 12)
                return now.Day >= 15;
            if (now.Month == 1)
                return now.Day <= 15;
            return false;
        }

        /// <summary>
        /// Настраивает праздничные значения для Нового года (если пользователь
        /// ещё не задавал свои): включает снег, ставит зимний/рождественский
        /// пресет цветов и переменчивый ветер.
        /// </summary>
        private void ApplyNewYearDefaults()
        {
            // Включаем снег в настройках, чтобы состояние отражалось в UI.
            SettingsTable.SetSetting("snowflakesEnabled", "1");

            // Праздничная палитра «Рождество», если пользователь не выбрал свою.
            var preset = SettingsTable.GetSetting("snowflakesColorPreset");
            if (preset == null || string.IsNullOrEmpty(preset.settingValue))
                SettingsTable.SetSetting("snowflakesColorPreset", "Рождество");

            // Переменчивый ветер — снег красиво кружит.
            var wind = SettingsTable.GetSetting("snowflakesWindVariability");
            if (wind == null)
                SettingsTable.SetSetting("snowflakesWindVariability", "1");
        }

        private void InitializeSnowBySeason()
        {
            int currentMonth = DateTime.Now.Month;
            bool isWinter = currentMonth == 12 || currentMonth == 1 || currentMonth == 2;

            if (isWinter)
            {
                StartSnow();
            }
        }

        /// <summary>Запускает бесконечный снег (FireSnow) через ConfettiService.</summary>
        public void StartSnow()
        {
            IsSnowEnabled = true;
            ConfettiService?.StartSnowContinuousMode();
        }

        /// <summary>Останавливает снег (FireSnow) и убирает уже летящие снежинки.</summary>
        public void StopSnow()
        {
            IsSnowEnabled = false;
            ConfettiService?.StopSnowContinuousMode();
            // Полностью очищаем экран от уже созданных снежинок.
            ConfettiService?.ClearSnow();
        }

        /// <summary>
        /// Применяет изменившиеся настройки снега (количество/радуга/цвет) на лету:
        /// параметры читаются заново при каждом вылете частиц, поэтому достаточно
        /// перезапустить режим, если он активен.
        /// </summary>
        public void RefreshSnow()
        {
            if (IsSnowEnabled)
                ConfettiService?.StartSnowContinuousMode();
        }

        #endregion

        private void AppTitleBar_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (ExtendsContentIntoTitleBar)
                UpdateTitleBarRegions();
        }

        private void UpdateTitleBarRegions()
        {
            if (AppTitleBar.XamlRoot == null)
                return;

            double scaleAdjustment = AppTitleBar.XamlRoot.RasterizationScale;
            var nonClientInputSrc = InputNonClientPointerSource.GetForWindowId(m_AppWindow.Id);
            var children = AppTitleBar.Children;
            var rects = new List<Windows.Graphics.RectInt32>();

            foreach (var child in children)
            {
                if (child is not FrameworkElement frameworkElement)
                    continue;
                if (frameworkElement.Name == "TitIcon" || frameworkElement.Name == "AppTitle")
                    continue;

                var transform = child.TransformToVisual(null);
                var bounds = transform.TransformBounds(new Rect(0, 0, frameworkElement.ActualWidth, frameworkElement.ActualHeight));

                rects.Add(new Windows.Graphics.RectInt32(
                    _X: (int)Math.Round(bounds.X * scaleAdjustment),
                    _Y: (int)Math.Round(bounds.Y * scaleAdjustment),
                    _Width: (int)Math.Round(bounds.Width * scaleAdjustment),
                    _Height: (int)Math.Round(bounds.Height * scaleAdjustment)
                ));
            }

            nonClientInputSrc.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
        }
        #endregion

        #region Event Handlers
        private void ContentFrame_Navigated(object sender, NavigationEventArgs e) => backBTNHide();

        private void OnEndAllDownload_Event(object sender, EventArgs e)
        {
            DownLoadBTN.Flyout.Hide();
            MainWindow_hideDownload();
        }

        private void OnUpdateMica(object sender, EventArgs e) => CheckMica();

        private void UI_ColorValuesChanged(UISettings sender, object args)
        {
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.High, () =>
            {
                AppWindowTitleBar m_TitleBar = m_AppWindow.TitleBar;
                m_TitleBar.ButtonForegroundColor = (Application.Current.RequestedTheme == ApplicationTheme.Dark)
                    ? Colors.White : Colors.Black;
            });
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

        #region System Integration
        private void LoadIcon(string aIconName)
        {
            string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, aIconName);
            var hwnd = new HWND(WinRT.Interop.WindowNative.GetWindowHandle(this));
            iIcon = PInvoke.LoadImage(null, iconPath, GDI_IMAGE_TYPE.IMAGE_ICON, 128, 128, IMAGE_FLAGS.LR_LOADFROMFILE);
            PInvoke.SendMessage(hwnd, PInvoke.WM_SETICON, new WPARAM(0), new LPARAM(iIcon.DangerousGetHandle()));
        }

        private void SubClassing()
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                throw new InvalidOperationException($"Failed to get window handler: error code {error}");
            }

            newWndProc = new(NewWindowProc);
            oldWndProc = SetWindowLong((HWND)hwnd, WINDOW_LONG_PTR_INDEX.GWL_WNDPROC, Marshal.GetFunctionPointerForDelegate(newWndProc));

            if (oldWndProc == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                throw new InvalidOperationException($"Failed to set GWL_WNDPROC: error code {error}");
            }
        }

        private const uint WM_HOTKEY = 0x0312;
        private const uint WM_APPCOMMAND = 0x0319;

        private IntPtr NewWindowProc(HWND hWnd, uint Msg, WPARAM wParam, IntPtr lParam)
        {
            if (Msg == WM_HOTKEY)
            {
                int hotkeyId = (int)(wParam.Value);

                // Передаём в HotkeyService (пользовательские горячие клавиши)
                HotkeyService.Instance?.HandleHotkeyPressed(hotkeyId);
                return IntPtr.Zero;
            }

            if (Msg == WM_APPCOMMAND)
            {
                // Медиа-клавиши обрабатываются через MediaPlayerService.
                // WM_APPCOMMAND приходит, когда окно в фокусе.
                // Когда окно свёрнуто - SystemMediaTransportControls обрабатывает глобально.
                const int APPCOMMAND_MASK = 0xF000;
                int cmd = (int)((lParam.ToInt64() >> 16) & 0xFFFF) & ~APPCOMMAND_MASK;
                MediaPlayerService.HandleAppCommand(cmd);
                return IntPtr.Zero;
            }

            if (Msg == WM_GETMINMAXINFO)
            {
                var dpi = PInvoke.GetDpiForWindow(hWnd);
                float scalingFactor = (float)dpi / 96;

                var minMaxInfo = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                minMaxInfo.ptMinTrackSize.x = (int)(700 * scalingFactor);
                minMaxInfo.ptMinTrackSize.y = (int)(500 * scalingFactor);
                Marshal.StructureToPtr(minMaxInfo, lParam, true);
            }

            WNDPROC oldWndProcDelegate = (WNDPROC)Marshal.GetDelegateForFunctionPointer(oldWndProc, typeof(WNDPROC));
            return PInvoke.CallWindowProc(oldWndProcDelegate, hWnd, Msg, wParam, lParam);
        }

        private static IntPtr SetWindowLong(HWND hWnd, WINDOW_LONG_PTR_INDEX nIndex, IntPtr newProc)
        {
            if (Environment.Is64BitOperatingSystem)
            {
#if X64
                return PInvoke.SetWindowLongPtr(hWnd, nIndex, newProc);
#endif
            }
            return new IntPtr(PInvoke.SetWindowLong(hWnd, nIndex, newProc.ToInt32()));
        }
        #endregion

        #region Background and Theme
        private void CheckMica()
        {
            var set = SettingsTable.GetSetting("backDrop");
            string backdropKey = set?.settingValue ?? "acrylic_default";

            // Migration from old binary format ("1" meant Mica BaseAlt)
            if (backdropKey == "1")
            {
                backdropKey = "mica_basealt";
                SettingsTable.SetSetting("backDrop", "mica_basealt");
            }

            switch (backdropKey)
            {
                case "null":
                    if (SystemBackdrop != null)
                        SystemBackdrop = null;
                    break;

                case "mica_base":
                    if (!(SystemBackdrop is MicaBackdrop) ||
                        (SystemBackdrop is MicaBackdrop mica && mica.Kind != MicaKind.Base))
                        SystemBackdrop = new MicaBackdrop() { Kind = MicaKind.Base };
                    break;

                case "mica_basealt":
                    if (!(SystemBackdrop is MicaBackdrop) ||
                        (SystemBackdrop is MicaBackdrop micaAlt && micaAlt.Kind != MicaKind.BaseAlt))
                        SystemBackdrop = new MicaBackdrop() { Kind = MicaKind.BaseAlt };
                    break;

                case "acrylic_default":
                    if (!(SystemBackdrop is DesktopAcrylicBackdrop))
                        SystemBackdrop = new DesktopAcrylicBackdrop();
                    break;

                case "transparent":
                    if (!(SystemBackdrop is TransparentBackdrop))
                        SystemBackdrop = new TransparentBackdrop();
                    break;

                default:
                    if (!(SystemBackdrop is DesktopAcrylicBackdrop))
                        SystemBackdrop = new DesktopAcrylicBackdrop();
                    break;
            }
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

        #region Structs for Window Processing
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }
        #endregion
    }
}
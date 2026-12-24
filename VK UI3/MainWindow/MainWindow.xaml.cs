#define SKIP_ERROR_PRONE_CODE
using DevWinUI;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using SetupLib;
using System;
using System.IO;
using System.Threading.Tasks;
using VK_UI3.DB;
using VK_UI3.DownloadTrack;
using VK_UI3.Helpers;
using VK_UI3.Services;
using VK_UI3.Views;
using VK_UI3.Views.Notification;
using VK_UI3.Views.Upload;
using VK_UI3.VKs;
using Windows.UI.ViewManagement;
using Windows.Win32.Foundation;
using VK_UI3.Views.FullScreen;
using VK_UI3.Views.Tabs;
using WinRT.Interop;

namespace VK_UI3
{
    /// <summary>
    /// Главное окно приложения Music M.
    ///
    /// Реализация разделена на partial-файлы по зонам ответственности:
    /// <list type="bullet">
    /// <item><see cref="MainWindow.Lifecycle.cs"/> — жизненный цикл, закрытие, диалоги;</item>
    /// <item><see cref="MainWindow.TitleBar.cs"/> — кастомный заголовок и его интерактивные области;</item>
    /// <item><see cref="MainWindow.Tray.cs"/> — системный трей и панель задач;</item>
    /// <item><see cref="MainWindow.WindowProc.cs"/> — Win32 subclassing и системные сообщения;</item>
    /// <item><see cref="MainWindow.Theme.cs"/> — фон окна и системная тема;</item>
    /// <item><see cref="MainWindow.Twitch.cs"/> — уведомления о стримах Twitch;</item>
    /// <item><see cref="MainWindow.Snow.cs"/> — новогодний «снег»;</item>
    /// <item><see cref="MainWindow.Notifications.cs"/> — внутренние уведомления;</item>
    /// <item><see cref="MainWindow.FullScreen.cs"/> — отдельное окно полноэкранного плеера;</item>
    /// <item><see cref="MainWindow.Updates.cs"/> — проверка обновлений и загрузка FFmpeg;</item>
    /// <item><see cref="MainWindow.Controls.cs"/> — элементы управления тайтл-бара и навигация.</item>
    /// </list>
    /// </summary>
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

        private UISettings _uiSettings;

        /// <summary>Сервис сохранения/восстановления положения и размера окна.</summary>
        private readonly WindowPlacementService _windowPlacementService = new WindowPlacementService();

        /// <summary>Восстановление геометрии окна выполняем один раз после активации.</summary>
        private bool _windowPlacementRestored;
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
                _ = ShortcutManager.CreateDesktopShortcutAsync();
                SettingsTable.SetSetting("createShortcut", "1");

                if (!Packaged.IsPackaged())
                {
                    _ = ShortcutManager.CreateStartMenuShortcutAsync();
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
    }
}

using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Numerics;
using VK_UI3.DB;
using VK_UI3.Helpers;
using VK_UI3.Helpers.Animations;
using VK_UI3.Services;
using VK_UI3.Services.Theme;
using VK_UI3.Views.ModalsPages;
using VK_UI3.Views.Tabs;
using Windows.Graphics;
using Windows.System;
using static VK_UI3.Views.SectionView;

namespace VK_UI3.Views.FullScreen
{
    /// <summary>
    /// Отдельное окно полноэкранного плеера.
    /// Левая половина: обложка + метаданные + управление.
    /// Правая половина: переключение между текстом песни и очередью треков с анимацией.
    /// Состояние воспроизведения общее — используется статический <see cref="MediaPlayerService"/>.
    /// </summary>
    public sealed partial class FullScreenPlayerWindow : Window
    {
        private readonly FullScreenPlayerViewModel _viewModel = new FullScreenPlayerViewModel();
        private readonly FullScreenAutoHideBehavior _autoHide = new FullScreenAutoHideBehavior();

        private AnimationsChangeImage _backgroundImageAnimator;
        private AnimationsChangeImage _coverImageAnimator;
        // Анимация смены текста — как changeText/changeText2 в AudioPlayer.xaml.cs.
        private AnimationsChangeText _titleAnimator;
        private AnimationsChangeText _artistAnimator;

        private bool _isQueueShown;
        private bool _isClosing;

        // ---- Палитра обложки ----
        // Поколение применения палитры: новая палитра отменяет незавершённые анимации цветов.
        private uint _paletteGeneration;
        // URL обложки, для которой сейчас актуален анализ (защита от «поздних» результатов).
        private string _paletteCoverUrl;
        // Обложка, для которой уже запущен анализ (ImageOpened приходит несколько раз).
        private string _analyzingCoverUrl;
        // Обложка, для которой палитра уже применена (повторно не применяем).
        private string _lastAppliedPaletteUrl;
        // Обложка, для которой уже обновлены картинки (защита от лишних анимаций).
        private string _lastVisualsCoverUrl;
        private bool _isAnalyzerAttached;
        // Кисти, которые перекрашиваются вместе с палитрой (создаются один раз).
        private SolidColorBrush _titleBrush;
        private SolidColorBrush _artistBrush;
        private SolidColorBrush _scrimBrush;
        private SolidColorBrush _coverBorderBrush;
        // Фон окна — градиент из палитры.
        private LinearGradientBrush _windowBackgroundBrush;

        // ---- Левое меню ----
        private bool _menuHidesWithOverlay = true;

        // ---- Вкладки ----
        private const string TabsSettingKey = "fullscreenOpenedTabs";
        // Защита от рекурсии: синхронизация SourceCombo с самой страницей текста.
        private bool _syncingSourceCombo;
        // Собственный экземпляр страницы текста для этого окна (не переносим из MainView).
        private LyricsPage _ownLyricsPage;
        // Индекс источника текста, который нужно применить к вновь создаваемой странице
        // (при пересоздании страницы после возврата на вкладку).
        private int? _pendingLyricsSourceIndex;
        // Защита от рекурсии: SetSelectedSection меняет choosen, что снова вызывает onChangeSelected.
        private bool _syncingSwitcher;
        // Composition-анимации переключения разделов (Storyboard в коде без TargetName в WinUI 3
        // бросает "Animation target not specified"). Активный batch держим, чтобы прервать
        // предыдущую анимацию при быстром переключении вкладок.
        private CompositionScopedBatch _activeSwapBatch;

        public FullScreenPlayerWindow()
        {
            this.InitializeComponent();

            // Кастомная шапка не нужна — окно целиком контент (полноэкранный режим).
            this.ExtendsContentIntoTitleBar = true;
            this.SetTitleBar(null);

            HookUpControls();

            // Аниматоры создаём ДО подписки на PropertyChanged: _viewModel.Attach()
            // вызывает RefreshTrackInfo() и сразу шлёт Thumbnail, а ApplyTrackVisuals
            // без готовых аниматоров не сможет показать обложку (и запомнит URL
            // как «уже применённый»).
            EnsureVisualAnimators();

            // Перенос сцены возможен только когда закреплённая вкладка уже создана
            // в визуальном дереве TabView: до загрузки контейнер вкладки ещё не существует.
            TabHost.Loaded += (s, e) => AttachStageToPinnedTab();

            // Оболочке нужен владелец окна для BringToFront (в WinUI 3 нет Window.Current).
            TabHost.SetOwnerWindow(this);

            // Активное окно определяет, куда открываются вкладки.
            this.Activated += FullScreenPlayerWindow_Activated;

            _viewModel.PropertyChanged += ViewModel_PropertyChanged;

            RootGrid.KeyDown += RootGrid_KeyDown;
            RootGrid.Loaded += RootGrid_Loaded;

            // Antigravity перекрыт другими элементами и не получает pointer-события
            // напрямую. Транслируем координаты указателя с RootGrid, слушая события
            // даже уже обработанные (handledEventsToo: true), чтобы частицы
            // реагировали на наведение/клик по всей поверхности окна.
            RootGrid.AddHandler(
                Microsoft.UI.Xaml.UIElement.PointerMovedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler(RootGrid_AntigravityPointerMoved),
                handledEventsToo: true);
            RootGrid.AddHandler(
                Microsoft.UI.Xaml.UIElement.PointerExitedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler(RootGrid_AntigravityPointerExited),
                handledEventsToo: true);
            RootGrid.AddHandler(
                Microsoft.UI.Xaml.UIElement.PointerPressedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler(RootGrid_AntigravityPointerPressed),
                handledEventsToo: true);

            // Левое меню: разделы открываются вкладками этого окна.
            if (NavMenu != null)
            {
                NavMenu.Navigated += NavMenu_Navigated;
                NavMenu.PaneOpenChanged += NavMenu_PaneOpenChanged;
            }

            this.Closed += FullScreenPlayerWindow_Closed;
        }

        /// <summary>
        /// Окно плеера получило фокус — навигация начинает открывать вкладки здесь.
        /// При потере фокуса (например, пользователь вернулся в главное окно) активной
        /// станет та оболочка, чьё окно активировалось, — здесь ничего не меняем.
        /// </summary>
        private void FullScreenPlayerWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            var isActive = args.WindowActivationState != WindowActivationState.Deactivated;

            TabHost.SetWindowActive(isActive);

            if (isActive && TabHost is VK_UI3.Views.Tabs.ITabShell shell)
                VK_UI3.Views.Tabs.TabShellRegistry.NotifyActivated(shell);

            // При потере фокуса возвращаем системный курсор (он мог быть скрыт
            // автоскрытием оверлея), а при активации — перечитываем настройки
            // Antigravity, чтобы изменения из окна настроек применялись без
            // переоткрытия полноэкранного плеера.
            if (!isActive)
            {
                RestoreSystemCursor();
            }
            else
            {
                ApplyAntigravitySettings();
            }
        }

        /// <summary>
        /// Переносит сцену «текст песни / очередь» в закреплённую вкладку хоста вкладок.
        /// Экземпляры LyricsPage/QueuePane сохраняются (репарент, а не пересоздание).
        /// </summary>
        private void AttachStageToPinnedTab()
        {
            if (StageGrid == null)
                return;

            var pinnedRoot = TabHost?.PinnedContent as Panel;
            if (pinnedRoot == null)
            {
                // Вкладка ещё не подключена к дереву — пробуем на следующем проходе диспетчера.
                DispatcherQueue.TryEnqueue(AttachStageToPinnedTab);
                return;
            }

            if (!ReferenceEquals(StageGrid.Parent, pinnedRoot))
            {
                // Сначала полностью убираем сцену из текущего дерева — WinUI не позволяет
                // добавить элемент, у которого уже есть родитель (COMException 0x800F1000).
                DetachFromParent(StageGrid);

                try
                {
                    pinnedRoot.Children.Add(StageGrid);
                }
                catch (System.Runtime.InteropServices.COMException ex)
                {
                    // Контейнер вкладки ещё не активирован — повторим после загрузки.
                    System.Diagnostics.Debug.WriteLine($"[FullScreenPlayerWindow] Attach stage postponed: {ex.Message}");
                    DispatcherQueue.TryEnqueue(AttachStageToPinnedTab);
                    return;
                }
            }

            // В дереве сцена была скрыта (чтобы не перекрывать ленту до переноса) — показываем.
            StageGrid.Visibility = Visibility.Visible;
            StageGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
            StageGrid.VerticalAlignment = VerticalAlignment.Stretch;

            TabHost.ActiveTabChanged -= TabHost_ActiveTabChanged;
            TabHost.ActiveTabChanged += TabHost_ActiveTabChanged;
        }

        /// <summary>Отвязывает элемент от любого родителя (Grid/Panel/ContentControl).</summary>
        private static void DetachFromParent(FrameworkElement element)
        {
            switch (element.Parent)
            {
                case Panel panel:
                    panel.Children.Remove(element);
                    break;
                case ContentControl contentControl when ReferenceEquals(contentControl.Content, element):
                    contentControl.Content = null;
                    break;
                case ContentPresenter presenter when ReferenceEquals(presenter.Content, element):
                    presenter.Content = null;
                    break;
            }
        }

        /// <summary>
        /// Переключатель «Текст/Очередь» (innexGridCh) и шапка живут внутри закреплённой
        /// вкладки, поэтому при уходе на другую вкладку они просто не видны вместе с её
        /// содержимым — прятать их отдельно не нужно. Здесь управляем только синхронизацией текста.
        /// </summary>
        private void TabHost_ActiveTabChanged(object sender, TabEntry e)
        {
            // Пункт левого меню подсвечивается по активной вкладке
            // (на закреплённой «Текст и очередь» выделения нет).
            if (TabHost?.IsPinnedActive == true)
                NavMenu?.ClearSelection();
            else if (e?.Key != null)
                NavMenu?.SyncSelection(e.Key);

            if (TabHost?.IsPinnedActive == true)
            {
                // Возврат на «Текст и очередь»: Win2D-канвас внутри скрытой вкладки теряет
                // device и после показа не рисует строки. Надёжнее пересоздать страницу
                // текста целиком, чем латать жизненный цикл CanvasControl.
                if (!_isQueueShown)
                    RecreateLyricsPage();

                return;
            }

            // Уход на другую вкладку — останавливаем таймер/загрузку текста.
            _ownLyricsPage?.Disable();
        }

        /// <summary>
        /// Оверлей показан/скрыт (автоскрытие по бездействию мыши) — лента вкладок
        /// уезжает и возвращается вместе с ним.
        /// </summary>
        private void AutoHide_VisibilityChanged(object sender, bool visible)
        {
            TabHost?.SetOverlayVisible(visible);

            // Левое меню следует за оверлеем: при бездействии мыши уезжает за край,
            // при движении — возвращается рейкой иконок.
            if (_menuHidesWithOverlay)
                NavMenu?.SetRailVisible(visible);

            // Элементы скрыты -> Antigravity переходит в режим линии-осциллограммы,
            // а курсор прячется. При показе — наоборот. Учитываем настройку.
            if (AntigravityBackground != null)
                AntigravityBackground.LineMode = _antigravityLineEnabled && !visible;

            _hideCursor = !visible;
            if (visible)
            {
                // Возвращаем системный курсор.
                SetCursor(LoadCursor(IntPtr.Zero, IDC_ARROW));
            }
            else
            {
                // Прячем курсор.
                SetCursor(IntPtr.Zero);
            }
        }

        // ---- Скрытие курсора (WinUI 3 не умеет это через ProtectedCursor) ----
        private bool _hideCursor;

        private static readonly IntPtr IDC_ARROW = new IntPtr(32512);

        [DllImport("user32.dll")]
        private static extern IntPtr SetCursor(IntPtr hCursor);

        [DllImport("user32.dll")]
        private static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);

        /// <summary>Возвращает системный курсор (после скрытия автоскрытием оверлея).</summary>
        private void RestoreSystemCursor()
        {
            _hideCursor = false;
            SetCursor(LoadCursor(IntPtr.Zero, IDC_ARROW));
        }

        /// <summary>Меню развернулось — держим оверлей видимым, пока пользователь в нём.</summary>
        private void NavMenu_PaneOpenChanged(object sender, bool isOpen)
        {
            if (isOpen)
                _autoHide.BlockAutoHide();
            else
                _autoHide.UnblockAutoHide();
        }

        /// <summary>Пункт меню нажат — обновляем выделение и подсвечиваем оверлей.</summary>
        private void NavMenu_Navigated(object sender, EventArgs e)
        {
            SyncMenuSelection();
            _autoHide.WakeUp();
        }

        /// <summary>Окно закрывается пользователем (кнопка, Esc, системное закрытие).</summary>
        public event EventHandler CloseRequested;

        /// <summary>Оболочка вкладок этого окна (регистрируется в <see cref="TabShellRegistry"/>).</summary>
        public ITabShell TabShellHost => TabHost;

        #region Lifecycle

        /// <summary>
        /// Показывает окно в полноэкранном режиме, подписывается на состояние и создаёт
        /// собственную страницу текста. Вызывать в UI-потоке главного окна.
        /// </summary>
        public void ActivateFullScreen()
        {
            var appWindow = this.AppWindow;
            if (appWindow != null)
            {
                // Показываем на мониторе, где находится главное окно, и разворачиваем на весь экран.
                TryMoveToMainDisplay(appWindow);
                appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            }

            this.Activate();

            _viewModel.Attach();

            EnsureVisualAnimators();

            ApplyTrackVisuals();
            UpdateTexts();

            // ВАЖНО: НЕ переносим LyricsPage из MainView. BetterLyric построен на Win2D
            // CanvasAnimatedControl, который нельзя перенести в другое окно — он теряет
            // device и перестаёт рисовать (текст пропадал и в MainView, и здесь).
            // Создаём собственный экземпляр страницы для этого окна; состояние берётся
            // из MediaPlayerService (PlayingTrack + позиция), поэтому синхронизация общая.
            EnsureOwnLyricsPage();
            LyricsPlaceholder.Visibility = Visibility.Collapsed;
            SyncSourceCombo();

            // Текст песни активен только пока открыт раздел «Текст» — иначе таймер
            // и загрузка текста не должны работать.
            if (_ownLyricsPage != null)
            {
                if (_isQueueShown)
                    _ownLyricsPage.Disable();
                else
                    _ownLyricsPage.Enable();
            }

            _autoHide.Initialize(RootGrid, Controls);

            // Палитра обложки применяется только после загрузки обложки
            // (см. ApplyTrackVisuals / CoverImage_ImageOpened).
            EnsureAnalyzerAttached();

            // ВАЖНО: лента вкладок НЕ является целью автоскрытия (fade) — она не должна
            // становиться прозрачной. Но прятаться/показываться она должна тем же
            // механизмом, что и остальной оверлей: подписываемся на его видимость и
            // сдвигаем ленту вверх/вниз синхронно с панелью управления.
            // При единственной вкладке лента не выезжает никогда
            // (см. FullScreenTabHost.SetOverlayVisible).
            _autoHide.VisibilityChanged -= AutoHide_VisibilityChanged;
            _autoHide.VisibilityChanged += AutoHide_VisibilityChanged;

            // Шапка закреплённой вкладки (переключатель «Текст/Очередь» — innexGridCh
            // и действия над текстом) переносится в стек вкладки вместе со сценой и живёт
            // вместе с оверлеем: появляется при движении мыши, гаснет и «схлопывается» по таймауту.
            // (Кнопка выхода теперь только в панели управления внизу.)
            _autoHide.AddTarget(LyricsActionsPanel);
            _autoHide.AddTarget(SectionsSwitcher);
            _autoHide.AddCollapsible(RightPaneHeader);

            // Акриловые подложки под панелью вкладок и меню разделов гаснут вместе
            // с оверлеем: иначе при бездействии мыши остаются «плашки» поверх текста.
            //
            // Для меню берём не саму подложку, а общий контейнер (NavMenuHost):
            // он уезжает за край вместе с NavMenu (см. FullScreenNavMenu.SetRailVisible),
            // поэтому акрил не остаётся висеть в раскладке и не «обрезается» краем окна.
            _autoHide.AddTarget(backgroundFullScreenTabHost);
            _autoHide.AddTarget(NavMenuHost);

            _autoHide.Start();

            // Antigravity: пауза анимации, когда плеер не играет (экономия CPU/батареи).
            HookAntigravityPlaybackState();

            // Стартовое состояние оверлея — лента вкладок подстраивается сразу,
            // без ожидания первого события видимости.
            TabHost?.SetOverlayVisible(!_autoHide.IsHidden);

            // Левое меню живёт в том же оверлее: видно при движении мыши,
            // уезжает вместе с панелью управления.
            NavMenu?.SetRailVisible(!_autoHide.IsHidden);

            // Вкладки из прошлой сессии НЕ восстанавливаются: при каждом открытии
            // полноэкранного плеера остаётся только закреплённая вкладка
            // «Текст и очередь», остальные пользователь открывает сам.

            RootGrid.Focus(FocusState.Programmatic);
        }

        /// <summary>Освобождает ресурсы окна. Экземпляр LyricsPage этого окна уничтожается вместе с ним.</summary>
        public void Cleanup()
        {
            // Вкладки окна не сохраняются: каждое открытие плеера начинается
            // с одной закреплённой вкладки «Текст и очередь».

            _autoHide.VisibilityChanged -= AutoHide_VisibilityChanged;
            _autoHide.Detach();
            UnhookAntigravityPlaybackState();
            RestoreSystemCursor();
            _viewModel.Detach();

            if (_isAnalyzerAttached)
            {
                CoverColorAnalyzer.AnalyzerUpdated -= CoverColorAnalyzer_AnalyzerUpdated;
                _isAnalyzerAttached = false;
            }

            if (NavMenu != null)
            {
                NavMenu.Navigated -= NavMenu_Navigated;
                NavMenu.PaneOpenChanged -= NavMenu_PaneOpenChanged;
            }

            // Останавливаем синхронизацию собственной страницы и отпускаем хост.
            if (_ownLyricsPage != null)
            {
                _ownLyricsPage.PropertyChanged -= OnLyricsPagePropertyChanged;
                _ownLyricsPage.Disable();
                _ownLyricsPage = null;
            }

            LyricsHost.Content = null;
        }

        /// <summary>
        /// Создаёт собственный <see cref="LyricsPage"/> для полноэкранного окна (один раз),
        /// переводит его в полноэкранный вид и помещает в <see cref="LyricsHost"/>.
        /// </summary>
        private void EnsureOwnLyricsPage()
        {
            if (_ownLyricsPage != null)
            {
                if (!ReferenceEquals(LyricsHost.Content, _ownLyricsPage))
                    LyricsHost.Content = _ownLyricsPage;
                return;
            }

            CreateLyricsPageCore();
        }

        /// <summary>
        /// Создаёт новый экземпляр <see cref="LyricsPage"/>, помещает его в хост и включает
        /// синхронизацию. Возвращает страницу (null — если создать не удалось).
        /// </summary>
        private LyricsPage CreateLyricsPageCore()
        {
            var page = new LyricsPage();
            page.SetFullScreenMode(true);

            // Источник текста, выбранный пользователем в окне плеера, переносим в новую
            // страницу до первого показа — иначе он сбросился бы на значение из настроек.
            if (_pendingLyricsSourceIndex is int sourceIndex)
                page.SetLyricsSource(sourceIndex);

            // Показываем фактический источник текста (Auto может выбрать другой сервис).
            page.PropertyChanged += OnLyricsPagePropertyChanged;

            _ownLyricsPage = page;
            LyricsHost.Content = page;

            // Текст песни сразу красится под обложку (страница пересоздаётся при
            // переключении разделов, поэтому палитру применяем при каждом создании).
            page.ApplyCoverPalette(CoverPaletteService.Current);

            UpdateSourceIndicator();

            return page;
        }

        /// <summary>Обновляет индикатор источника текста при изменении его на странице.</summary>
        private void OnLyricsPagePropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LyricsPage.SourceName))
                UpdateSourceIndicator();
        }

        /// <summary>Показывает фактический источник загруженного текста в шапке окна.</summary>
        private void UpdateSourceIndicator()
        {
            if (SourceIndicator == null || SourceIndicatorText == null)
                return;

            var name = _ownLyricsPage?.SourceName;

            if (string.IsNullOrWhiteSpace(name))
            {
                SourceIndicator.Visibility = Visibility.Collapsed;
                return;
            }

            SourceIndicatorText.Text = name;
            SourceIndicator.Visibility = Visibility.Visible;
        }

        /// <summary>
        /// Полностью пересоздаёт страницу текста. Win2D-канвас после скрытия вкладки
        /// теряет device, и повторный показ ничего не рисует; новый экземпляр стартует
        /// «с нуля» и гарантированно показывает текст.
        /// </summary>
        private void RecreateLyricsPage()
        {
            // Запоминаем выбор источника, чтобы он не потерялся при пересоздании.
            _pendingLyricsSourceIndex = _ownLyricsPage?.LyricsSourceIndex;

            if (_ownLyricsPage != null)
            {
                _ownLyricsPage.PropertyChanged -= OnLyricsPagePropertyChanged;
                _ownLyricsPage.Disable();
                _ownLyricsPage = null;
            }

            LyricsHost.Content = null;

            var page = CreateLyricsPageCore();
            page?.Enable();

            SyncSourceCombo();
        }

        /// <summary>
        /// Перемещает окно на монитор главного окна перед разворотом в полный экран.
        /// </summary>
        private void TryMoveToMainDisplay(AppWindow appWindow)
        {
            try
            {
                var mainWindow = MainWindow.mainWindow;
                if (mainWindow?.AppWindow == null)
                    return;

                var displayArea = DisplayArea.GetFromWindowId(mainWindow.AppWindow.Id, DisplayAreaFallback.Primary);
                if (displayArea != null)
                    appWindow.MoveAndResize(displayArea.WorkArea);
            }
            catch
            {
                // Геометрия не критична — окно всё равно развернётся в FullScreen.
            }
        }

        private void RootGrid_Loaded(object sender, RoutedEventArgs e)
        {
            RootGrid.Focus(FocusState.Programmatic);
        }

        private void FullScreenPlayerWindow_Closed(object sender, WindowEventArgs args)
        {
            if (_isClosing)
                return;

            _isClosing = true;
            Cleanup();
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region Lyrics actions (source / settings)

        /// <summary>Заполняет список источников и выравнивает его по текущему выбору страницы.</summary>
        private void SyncSourceCombo()
        {
            if (SourceCombo == null)
                return;

            _syncingSourceCombo = true;
            try
            {
                if (SourceCombo.Items.Count == 0)
                {
                    foreach (var name in LyricsPage.LyricsSourceNames)
                        SourceCombo.Items.Add(name);
                }

                SourceCombo.SelectedIndex = _ownLyricsPage?.LyricsSourceIndex ?? 0;
            }
            finally
            {
                _syncingSourceCombo = false;
            }
        }

        private void SourceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_syncingSourceCombo || SourceCombo.SelectedIndex < 0)
                return;

            // Страница сама перезагрузит текст и сохранит выбор в настройках.
            _ownLyricsPage?.SetLyricsSource(SourceCombo.SelectedIndex);
        }

        private void LyricsSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            // Настройки живут внутри страницы текста — открываем их на весь экран.
            ShowLyricsTab();
            _ownLyricsPage?.OpenSettingsPane();
        }

        #endregion

        #region Controls wiring

        private void HookUpControls()
        {
            Controls.Initialize(_viewModel);
            Controls.LyricsRequested += (s, e) => ShowLyricsTab();
            Controls.MoreRequested += (s, e) => ShowTrackContextMenu(Controls);
            Controls.CloseRequested += (s, e) => RequestClose();

            QueuePane.QueueLoaded += (s, e) => ScrollQueueToPlayingTrack();

            // Переключатель разделов: индекс 0 — «Текст песни», 1 — «Очередь».
            SectionsSwitcher.onChangeSelected += SectionsSwitcher_OnChangeSelected;

            FlyOutControl.Opened += FlyOutControl_Opened;
            FlyOutControl.Closed += FlyOutControl_Closed;
        }

        private void SectionsSwitcher_OnChangeSelected(object sender, EventArgs e)
        {
            if (SectionsSwitcher.choosen == 1)
                ShowQueueTab();
            else
                ShowLyricsTab();
        }

        /// <summary>Запрос на закрытие окна (обрабатывается владельцем — контроллером).</summary>
        private void RequestClose()
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region Input

        /// <summary>
        /// Транслирует позицию указателя в Antigravity (он перекрыт другими
        /// элементами и не получает pointer-события сам). Координаты переводятся
        /// из системы RootGrid в систему контрола.
        /// </summary>
        private void RootGrid_AntigravityPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (AntigravityBackground == null) return;
            try
            {
                var pos = e.GetCurrentPoint(RootGrid).Position;

                // П.7: курсор прячем только когда элементы скрыты И указатель НЕ над
                // панелью управления (иначе пользователь не найдёт кнопки).
                if (_hideCursor && !IsPointerOverControls(pos))
                    SetCursor(IntPtr.Zero);
                else if (_hideCursor)
                    SetCursor(LoadCursor(IntPtr.Zero, IDC_ARROW));

                var transform = RootGrid.TransformToVisual(AntigravityBackground);
                var local = transform.TransformPoint(pos);
                AntigravityBackground.ExternalPointerMove(local);
            }
            catch
            {
                // Трансформация недоступна (контрол не в дереве) — игнорируем.
            }
        }

        /// <summary>Указатель (в координатах RootGrid) находится над панелью управления.</summary>
        private bool IsPointerOverControls(Windows.Foundation.Point posInRootGrid)
        {
            try
            {
                if (Controls == null) return false;
                var t = RootGrid.TransformToVisual(Controls);
                var local = t.TransformPoint(posInRootGrid);
                return local.X >= 0 && local.Y >= 0
                    && local.X <= Controls.ActualWidth && local.Y <= Controls.ActualHeight;
            }
            catch
            {
                return false;
            }
        }

        private void RootGrid_AntigravityPointerExited(object sender, PointerRoutedEventArgs e)
        {
            AntigravityBackground?.ExternalPointerExit();
        }

        private void RootGrid_AntigravityPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            AntigravityBackground?.ExternalPointerClick();
        }

        /// <summary>Подписка на состояние плеера для паузы Antigravity.</summary>
        private void HookAntigravityPlaybackState()
        {
            ApplyAntigravitySettings();

            // Настройки Antigravity меняются в окне настроек — подписываемся на
            // уведомления, чтобы режим линии применялся сразу, без переоткрытия окна.
            VK_UI3.Visualization.Antigravity.AntigravitySettingsStore.Changed -= OnAntigravitySettingsChanged;
            VK_UI3.Visualization.Antigravity.AntigravitySettingsStore.Changed += OnAntigravitySettingsChanged;

            var player = VK_UI3.Services.MediaPlayerService.MediaPlayer;
            if (player?.PlaybackSession == null) return;

            player.PlaybackSession.PlaybackStateChanged -= PlaybackSession_AntigravityStateChanged;
            player.PlaybackSession.PlaybackStateChanged += PlaybackSession_AntigravityStateChanged;
            UpdateAntigravityPause();
        }

        /// <summary>Разрешён ли режим линии-осциллограммы (настройка).</summary>
        private bool _antigravityLineEnabled = true;

        /// <summary>
        /// Применяет пользовательские настройки Antigravity (раздел настроек) к фону.
        /// </summary>
        private void ApplyAntigravitySettings()
        {
            if (AntigravityBackground == null) return;

            var snapshot = VK_UI3.Visualization.Antigravity.AntigravitySettingsStore.Read();
            AntigravityBackground.ApplySettings(snapshot);

            // Режим линии учитывает настройку + текущее состояние оверлея.
            _antigravityLineEnabled = snapshot.LineMode;
            AntigravityBackground.LineMode = _antigravityLineEnabled && _autoHide.IsHidden;
        }

        /// <summary>
        /// Настройки Antigravity изменились: контрол применит их сам (он тоже
        /// подписан на уведомления), а окно обновит режим линии под состояние оверлея.
        /// </summary>
        private void OnAntigravitySettingsChanged(object? sender, VK_UI3.Visualization.Antigravity.AntigravitySettingsSnapshot snapshot)
        {
            if (AntigravityBackground == null) return;

            _antigravityLineEnabled = snapshot.LineMode;
            AntigravityBackground.LineMode = _antigravityLineEnabled && _autoHide.IsHidden;
        }

        private void UnhookAntigravityPlaybackState()
        {
            VK_UI3.Visualization.Antigravity.AntigravitySettingsStore.Changed -= OnAntigravitySettingsChanged;

            var player = VK_UI3.Services.MediaPlayerService.MediaPlayer;
            if (player?.PlaybackSession == null) return;

            player.PlaybackSession.PlaybackStateChanged -= PlaybackSession_AntigravityStateChanged;
        }

        private void PlaybackSession_AntigravityStateChanged(Windows.Media.Playback.MediaPlaybackSession sender, object args)
        {
            UpdateAntigravityPause();
        }

        /// <summary>
        /// Antigravity анимируется только когда плеер играет. На паузе/остановке —
        /// анимация останавливается (частицы «замирают»), экономится CPU.
        /// </summary>
        private void UpdateAntigravityPause()
        {
            if (AntigravityBackground == null) return;

            var session = VK_UI3.Services.MediaPlayerService.MediaPlayer?.PlaybackSession;
            bool playing = session?.PlaybackState == Windows.Media.Playback.MediaPlaybackState.Playing;

            // PlaybackStateChanged приходит из потока MediaPlayer (MTA), а IsPaused —
            // DependencyProperty, которую можно менять только в UI-потоке.
            var dispatcher = DispatcherQueue;
            if (dispatcher == null || dispatcher.HasThreadAccess)
            {
                AntigravityBackground.IsPaused = !playing;
            }
            else
            {
                dispatcher.TryEnqueue(() =>
                {
                    if (AntigravityBackground != null)
                        AntigravityBackground.IsPaused = !playing;
                });
            }
        }

        private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            var ctrl = Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

            // Alt+M — меню разделов: показать рейку и развернуть/свернуть панель.
            if (e.Key == VirtualKey.M && ctrl)
            {
                // TogglePane сам показывает рейку, если она была скрыта, —
                // повторный SetRailVisible здесь давал двойное переключение.
                NavMenu?.TogglePane();
                _autoHide.WakeUp();
                e.Handled = true;
                return;
            }

            switch (e.Key)
            {
                case VirtualKey.Escape:
                    // Развёрнутое меню сворачивается в рейку первым, окно не трогаем.
                    if (NavMenu?.IsPaneOpen == true)
                    {
                        NavMenu.SetPaneOpen(false);
                        e.Handled = true;
                        break;
                    }

                    // Esc на обычной вкладке закрывает её (как в браузере);
                    // на закреплённой — прежнее поведение: очередь → текст → выход.
                    if (TabHost != null && !TabHost.IsPinnedActive)
                    {
                        var active = TabHost.Manager?.ActiveTab;
                        if (active != null && !active.IsPinned)
                            TabHost.CloseRegularTab(active);
                    }
                    else if (_isQueueShown)
                    {
                        ShowLyricsTab();
                    }
                    else
                    {
                        RequestClose();
                    }
                    e.Handled = true;
                    break;

                case VirtualKey.Space:
                    _ = MediaPlayerService.TogglePlayPause();
                    _autoHide.WakeUp();
                    e.Handled = true;
                    break;

                case VirtualKey.Left:
                    MediaPlayerService.SeekBy(-5);
                    _autoHide.WakeUp();
                    e.Handled = true;
                    break;

                case VirtualKey.Right:
                    MediaPlayerService.SeekBy(5);
                    _autoHide.WakeUp();
                    e.Handled = true;
                    break;

                default:
                    _autoHide.WakeUp();
                    break;
            }
        }

        #endregion

        #region ViewModel sync

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(FullScreenPlayerViewModel.Title):
                case nameof(FullScreenPlayerViewModel.Artist):
                    UpdateTexts();
                    break;
                case nameof(FullScreenPlayerViewModel.Thumbnail):
                    ApplyTrackVisuals();
                    break;
            }

            // Смена трека: если открыт раздел очереди — прокручиваем список к играющему треку.
            if (e.PropertyName is nameof(FullScreenPlayerViewModel.Title)
                or nameof(FullScreenPlayerViewModel.Artist)
                or nameof(FullScreenPlayerViewModel.Thumbnail))
            {
                ScrollQueueToPlayingTrack();
            }
        }

        /// <summary>
        /// Прокручивает очередь к текущему треку. Использует ту же логику, что и PlayListPage:
        /// ContainerFromIndex + ChangeView по вертикальному смещению контейнера.
        /// </summary>
        private void ScrollQueueToPlayingTrack()
        {
            if (!_isQueueShown)
                return;

            // Отложенная прокрутка — контейнеры списка должны успеть виртуализироваться.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!_isQueueShown)
                    return;

                var listView = FindDescendant<ListView>(QueuePane);
                var source = MediaPlayerService.iVKGetAudio;
                var track = MediaPlayerService.PlayingTrack;

                if (listView == null || source?.listAudio == null || track?.audio == null)
                    return;

                var index = -1;
                for (int i = 0; i < source.listAudio.Count; i++)
                {
                    var a = source.listAudio[i]?.audio;
                    if (a != null && a.Id == track.audio.Id && a.OwnerId == track.audio.OwnerId)
                    {
                        index = i;
                        break;
                    }
                }

                if (index < 0)
                    index = (int)(source.currentTrack ?? -1);

                if (index < 0)
                    return;

                try
                {
                    if (listView.ContainerFromIndex(index) is ListViewItem container)
                    {
                        var scrollViewer = FindDescendant<ScrollViewer>(listView);
                        var transform = container.TransformToVisual(listView);
                        var position = transform.TransformPoint(new Windows.Foundation.Point(0, 0));

                        if (scrollViewer != null)
                        {
                            scrollViewer.ChangeView(
                                null,
                                scrollViewer.VerticalOffset + position.Y - scrollViewer.ViewportHeight / 3,
                                null);
                        }
                    }
                    else
                    {
                        // Контейнер ещё не создан — используем ScrollIntoView.
                        listView.ScrollIntoView(source.listAudio[index], ScrollIntoViewAlignment.Leading);
                    }
                }
                catch
                {
                    // Прокрутка не критична для работы плеера.
                }
            });
        }

        private static T FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null)
                return null;

            var count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match)
                    return match;

                var nested = FindDescendant<T>(child);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        private void UpdateTexts()
        {
            // Смена текста с анимацией (fade), как changeText2/changeText в AudioPlayer.
            if (_titleAnimator != null)
                _titleAnimator.ChangeTextWithAnimation(_viewModel.Title ?? string.Empty);
            else
                TrackTitle.Text = _viewModel.Title;

            if (_artistAnimator != null)
                _artistAnimator.ChangeTextWithAnimation(_viewModel.Artist ?? string.Empty);
            else
                TrackArtist.Text = _viewModel.Artist;

            var name = string.IsNullOrEmpty(_viewModel.Artist)
                ? _viewModel.Title
                : $"{_viewModel.Artist} — {_viewModel.Title}";
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(RootGrid, name);
        }

        /// <summary>
        /// Создаёт аниматоры текста и картинок (идемпотентно). Вызывается из конструктора
        /// и в <see cref="ActivateFullScreen"/>: к моменту первого события ViewModel
        /// все элементы окна уже должны быть доступны.
        /// </summary>
        private void EnsureVisualAnimators()
        {
            _backgroundImageAnimator ??= new AnimationsChangeImage(WindowBackgroundImage, DispatcherQueue);
            _coverImageAnimator ??= new AnimationsChangeImage(CoverImage, DispatcherQueue);
            _titleAnimator ??= new AnimationsChangeText(TrackTitle, DispatcherQueue);
            _artistAnimator ??= new AnimationsChangeText(TrackArtist, DispatcherQueue);
        }

        private void ApplyTrackVisuals()
        {
            var thumb = _viewModel.Thumbnail;

            // Аниматоры ещё не созданы (окно не активировано) — URL НЕ запоминаем,
            // чтобы при следующем вызове (после ActivateFullScreen) картинка применилась.
            if (_coverImageAnimator == null)
                return;

            // Пустой URL при известном треке — у трека НЕТ обложки: очищаем картинку,
            // чтобы не оставалась обложка предыдущего трека. Если трека нет вовсе
            // (окно открыто без воспроизведения) — картинку не трогаем.
            if (string.IsNullOrEmpty(thumb))
            {
                if (!string.IsNullOrEmpty(_viewModel.Title))
                {
                    ClearCoverImages();

                    // Обложки нет — палитру предыдущего трека тоже убираем: иначе окно
                    // остаётся в цветах прошлой обложки, хотя картинка уже пустая.
                    // Анализировать нечего, поэтому берём нейтральную палитру.
                    ApplyPalette(CoverPalette.Default, animate: true, coverUrl: null);
                }
                return;
            }

            if (string.Equals(thumb, _lastVisualsCoverUrl, StringComparison.Ordinal))
                return;

            _lastVisualsCoverUrl = thumb;

            // Первое открытие окна (или пустая обложка в Image): ставим картинку сразу,
            // без fade-out. Иначе анимация сначала делает элемент прозрачным и окно
            // остаётся пустым до окончания загрузки/анимации.
            if (!HasVisibleImage(CoverImage))
            {
                SetImageImmediately(_coverImageAnimator, CoverImage, thumb);
                SetImageImmediately(_backgroundImageAnimator, WindowBackgroundImage, thumb);
            }
            else
            {
                _backgroundImageAnimator?.ChangeImageWithAnimation(thumb);
                _coverImageAnimator?.ChangeImageWithAnimation(thumb);
            }

            // Палитра обложки: анализ запускается ТОЛЬКО здесь — при смене обложки.
            // Готовая палитра (из кэша) применяется сразу, иначе — сразу применяем
            // текущую (не оставляя серое окно), а уточним после анализа.
            if (CoverPaletteService.GetCached(thumb) is { } cached)
            {
                ApplyPalette(cached, animate: true, coverUrl: thumb);
                return;
            }

            _paletteCoverUrl = thumb;

            // Обложки нет в кэше палитры: чтобы окно НЕ оставалось в цветах прошлого
            // трека (это выглядит как «палитра не обновилась»), сразу откатываемся
            // к нейтральной палитре. После завершения анализа цвета уточнятся.
            ApplyPalette(CoverPalette.Default, animate: true, coverUrl: thumb);

            EnsureAnalyzerAttached();

            // Если обложка уже отрисована (картинка из кэша изображений), анализ
            // запускаем немедленно — иначе палитра обновится только по ImageOpened,
            // которого при повторном использовании того же Image может не быть.
            if (CoverImage?.Source != null)
                _ = AnalyzeCoverAsync();
        }

        /// <summary>
        /// Очищает обложки трека (у трека нет картинки): остаётся только иконка-заглушка
        /// в рамке обложки, фоновая обложка скрывается.
        /// </summary>
        private void ClearCoverImages()
        {
            if (string.IsNullOrEmpty(_lastVisualsCoverUrl) && !HasVisibleImage(CoverImage))
                return;

            _lastVisualsCoverUrl = null;
            _paletteCoverUrl = null;

            try
            {
                CoverImage.Source = null;
                WindowBackgroundImage.Source = null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FullScreenPlayerWindow] Очистка обложки не удалась: {ex.Message}");
            }
        }

        /// <summary>В Image уже есть загруженное изображение.</summary>
        private static bool HasVisibleImage(Image image)
            => image?.Source is BitmapImage bitmap
               && bitmap.PixelWidth > 0
               && bitmap.PixelHeight > 0;

        /// <summary>
        /// Ставит изображение сразу, без анимации появления: обложка видна
        /// с первого кадра открытия окна. Загрузка — через аниматор, но без fade-out.
        /// </summary>
        private static void SetImageImmediately(AnimationsChangeImage animator, Image image, string url)
        {
            if (image == null)
                return;

            if (string.IsNullOrEmpty(url))
            {
                image.Source = null;
                return;
            }

            // Аниматор ставит Source асинхронно; при отсутствии предыдущей картинки
            // он сразу выставит Opacity = 1 (см. AnimationsChangeImage.UpdateImage).
            image.Opacity = 1;
            animator?.ChangeImageWithAnimation(url);
        }

        #endregion

        #region Palette (цвета под обложку трека)

        /// <summary>Палитра для текущего трека: из кэша по URL обложки или нейтральная.</summary>
        private CoverPalette ResolvePaletteForTrack()
        {
            var thumb = _viewModel?.Thumbnail;
            return CoverPaletteService.GetCached(thumb) ?? CoverPaletteService.Current ?? CoverPalette.Default;
        }

        /// <summary>
        /// Перезапускает анализ обложки для нового трека. Анализ идёт в
        /// <c>ColorAnalyzer</c> (DevWinUI) по <see cref="CoverImage"/>; результат приходит
        /// в <see cref="CoverColorAnalyzer_AnalyzerUpdated"/>.
        /// </summary>
        private void RequestPaletteUpdate(string coverUrl)
        {
            if (string.IsNullOrEmpty(coverUrl))
                return;

            // Уже есть готовая палитра — анализ не нужен.
            if (CoverPaletteService.GetCached(coverUrl) != null)
                return;

            _paletteCoverUrl = coverUrl;
            EnsureAnalyzerAttached();

            // Обложка могла ещё не загрузиться в Image — анализ запустится из ImageOpened.
            if (CoverImage?.Source == null)
                return;

            _ = AnalyzeCoverAsync();
        }

        private void EnsureAnalyzerAttached()
        {
            if (_isAnalyzerAttached || CoverColorAnalyzer == null)
                return;

            CoverColorAnalyzer.AnalyzerUpdated += CoverColorAnalyzer_AnalyzerUpdated;
            _isAnalyzerAttached = true;
        }

        /// <summary>Обложка догрузилась — самое время её проанализировать.</summary>
        private void CoverImage_ImageOpened(object sender, RoutedEventArgs e)
        {
            // ImageOpened приходит и для фоновой обложки, и при повторной установке
            // одного и того же источника — анализ нужен только один раз на URL.
            var thumb = _viewModel?.Thumbnail;
            if (string.IsNullOrEmpty(thumb))
                return;

            if (CoverPaletteService.GetCached(thumb) is { } cached)
            {
                if (!string.Equals(_lastAppliedPaletteUrl, thumb, StringComparison.Ordinal))
                {
                    ApplyPalette(cached, animate: true, coverUrl: thumb);
                }
                return;
            }

            if (string.Equals(thumb, _analyzingCoverUrl, StringComparison.Ordinal))
                return;

            _analyzingCoverUrl = thumb;
            _paletteCoverUrl = thumb;
            _ = AnalyzeCoverAsync();
        }

        /// <summary>
        /// Анализ обложки с небольшой задержкой: при быстром переключении треков
        /// анализируется только последняя обложка.
        /// </summary>
        private async System.Threading.Tasks.Task AnalyzeCoverAsync()
        {
            var coverUrl = _viewModel?.Thumbnail;
            if (string.IsNullOrEmpty(coverUrl))
                return;

            await System.Threading.Tasks.Task.Delay(180);

            // Пока ждали — трек сменился или палитра уже появилась.
            if (!string.Equals(coverUrl, _viewModel?.Thumbnail, StringComparison.Ordinal))
                return;

            if (CoverPaletteService.GetCached(coverUrl) != null)
                return;

            try
            {
                // RenderTargetBitmap не умеет рендерить элемент нулевого размера.
                if (CoverImage == null || CoverImage.ActualWidth < 1 || CoverImage.ActualHeight < 1)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[Palette] Обложка ещё без размера ({CoverImage?.ActualWidth}x{CoverImage?.ActualHeight}) — повтор через 300 мс");
                    await System.Threading.Tasks.Task.Delay(300);
                }

                System.Diagnostics.Debug.WriteLine(
                    $"[Palette] Запуск анализа: url={coverUrl}, size={CoverImage?.ActualWidth}x{CoverImage?.ActualHeight}");

                await CoverColorAnalyzer.UpdateAnalyzerAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Palette] Анализ обложки не удался: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Выбирает «пригодный» цвет из результатов анализатора.
        /// <para>
        /// <c>SelectedColors.FirstOrDefault()</c> брал первый попавшийся цвет — на
        /// градиентных обложках это часто почти белый или почти чёрный пиксель,
        /// который даёт грязную палитру. Пропускаем вырожденные цвета и, если
        /// пригодных несколько, берём самый насыщенный.
        /// </para>
        /// </summary>
        private static Windows.UI.Color? PickUsableColor(IEnumerable<Windows.UI.Color>? colors)
        {
            if (colors == null)
                return null;

            Windows.UI.Color? best = null;
            double bestScore = double.MinValue;

            foreach (var color in colors)
            {
                var r = color.R / 255d;
                var g = color.G / 255d;
                var b = color.B / 255d;

                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                var lightness = (max + min) / 2d;

                // Почти белый / почти чёрный — не цвета обложки, а шум анализа.
                if (lightness > 0.94 || lightness < 0.06)
                    continue;

                var saturation = max <= 0 ? 0 : (max - min) / max;

                // Предпочитаем насыщенные и средние по яркости цвета.
                var midLightnessBonus = 1 - Math.Abs(lightness - 0.5) * 1.2;
                var score = saturation * 2.0 + midLightnessBonus;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = color;
                }
            }

            return best;
        }

        /// <summary>
        /// Оценка средней яркости обложки (0..1) по результатам анализатора.
        /// Используется для силы затемнения: яркую обложку гасим сильнее.
        /// </summary>
        private double? EstimateCoverBrightness()
        {
            var colors = CoverColorAnalyzer?.AnalyzedColors;
            if (colors == null || colors.Count == 0)
                return null;

            double sum = 0;
            var count = 0;

            foreach (var color in colors)
            {
                static double Channel(byte value)
                {
                    var c = value / 255d;
                    return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
                }

                sum += 0.2126 * Channel(color.Color.R) + 0.7152 * Channel(color.Color.G) + 0.0722 * Channel(color.Color.B);
                count++;
            }

            return count == 0 ? null : sum / count;
        }

        /// <summary>
        /// Анализатор посчитал цвета — строим палитру и применяем к окну.
        /// </summary>
        private void CoverColorAnalyzer_AnalyzerUpdated(object sender, EventArgs e)
        {
            try
            {
                var accent = PickUsableColor(CoverAccentAnalyzer?.SelectedColors);
                var baseColor = PickUsableColor(CoverBaseAnalyzer?.SelectedColors);
                var dominant = PickUsableColor(CoverWeightAnalyzer?.SelectedColors);

                System.Diagnostics.Debug.WriteLine(
                    $"[Palette] Анализ завершён: accent={accent?.ToString() ?? "null"}, " +
                    $"base={baseColor?.ToString() ?? "null"}, dominant={dominant?.ToString() ?? "null"}, " +
                    $"analyzed={CoverColorAnalyzer?.AnalyzedColors?.Count ?? -1}");

                if (accent == null && baseColor == null && dominant == null)
                {
                    // Анализатор не смог прочитать обложку (например, картинка ещё не
                    // отрисована или отсутствует в кэше изображений). Раньше здесь был
                    // просто return — и окно оставалось в цветах ПРЕДЫДУЩЕГО трека.
                    // Откатываемся к нейтральной палитре, чтобы цвета гарантированно
                    // обновились, даже если обложку проанализировать не удалось.
                    System.Diagnostics.Debug.WriteLine("[Palette] Анализатор не вернул цвета — применяю нейтральную палитру");
                    ApplyPalette(CoverPalette.Default, animate: true, coverUrl: _viewModel?.Thumbnail ?? _paletteCoverUrl);
                    return;
                }

                var palette = CoverPaletteFactory.Create(
                    accent ?? baseColor,
                    dominant ?? baseColor,
                    EstimateCoverBrightness());

                var coverUrl = _viewModel?.Thumbnail ?? _paletteCoverUrl;
                CoverPaletteService.Cache(coverUrl, palette);

                System.Diagnostics.Debug.WriteLine(
                    $"[Palette] Текст={palette.PrimaryText}, акцент={palette.Accent}, фон={palette.BackgroundTop}");

                ApplyPalette(palette, animate: true, coverUrl: coverUrl);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FullScreenPlayerWindow] Палитра не построена: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Применяет палитру к окну: фон-градиент, затемнение, тексты, рамка обложки,
        /// левое меню и текст песни. Цвета меняются плавно.
        /// </summary>
        /// <param name="coverUrl">
        /// Обложка, по которой построена палитра. Передаётся явно: иначе для фоновой
        /// обложки и для палитры из кэша в <c>paletteUrl</c> попадал один и тот же
        /// <c>Thumbnail</c>, и защита от повторного применения срабатывала неверно.
        /// </param>
        private void ApplyPalette(CoverPalette palette, bool animate, string? coverUrl = null)
        {
            if (palette == null)
                return;

            // Одна и та же палитра для одной и той же обложки применяется один раз:
            // ImageOpened/PropertyChanged приходят многократно, анимации не должны
            // запускаться заново на каждый вызов.
            var paletteUrl = coverUrl ?? _viewModel?.Thumbnail ?? _paletteCoverUrl;
            if (paletteUrl != null
                && string.Equals(paletteUrl, _lastAppliedPaletteUrl, StringComparison.Ordinal)
                && palette.Equals(CoverPaletteService.Current))
            {
                return;
            }

            _lastAppliedPaletteUrl = paletteUrl;

            var generation = ++_paletteGeneration;
            var duration = animate ? TimeSpan.FromMilliseconds(420) : TimeSpan.Zero;

            System.Diagnostics.Debug.WriteLine(
                "[Palette] Применяю к элементам окна: " +
                $"RootGrid.Background.Gradient=({palette.BackgroundTop} → {palette.BackgroundBottom}), " +
                $"ScrimRectangle.Background={palette.Scrim}, " +
                $"TrackTitle.Foreground={palette.PrimaryText}, " +
                $"TrackArtist.Foreground={palette.SecondaryText}, " +
                $"CoverBorder.Background={CoverPaletteFactory.WithAlpha(palette.PaneBackground, 0.55)}, " +
                $"Controls(panel={palette.PaneBackground}, border={palette.Divider}, text={palette.PrimaryText}, " +
                $"secondary={palette.SecondaryText}, accent={palette.Accent}), " +
                $"NavMenu(background={palette.PaneBackground}, foreground={palette.PrimaryText}), " +
                $"Lyrics(text={palette.PrimaryText}, stroke={palette.AccentLight}, glow={palette.Accent})");

            // Фон окна — градиент из палитры (плавно переводим обе крайние точки).
            _windowBackgroundBrush ??= WindowBackgroundBrush;
            if (_windowBackgroundBrush != null)
            {
                if (animate)
                {
                    _ = CoverPaletteService.AnimateGradientAsync(_windowBackgroundBrush,
                        palette.BackgroundTop, palette.BackgroundBottom, duration, generation,
                        g => g == _paletteGeneration);
                }
                else
                {
                    CoverPaletteService.ApplyGradient(_windowBackgroundBrush,
                        palette.BackgroundTop, palette.BackgroundBottom);
                }
            }

            // Затемнение поверх фоновой обложки: кисть объявлена в ресурсах окна
            // (ScrimBrush), поэтому анимируется та же кисть, а не новая.
            if (_scrimBrush == null && RootGrid.Resources.TryGetValue("ScrimBrush", out var scrimValue)
                && scrimValue is SolidColorBrush scrimBrush)
            {
                _scrimBrush = scrimBrush;
            }
            AnimateBrush(_scrimBrush, palette.Scrim, duration, generation);

            // Название и исполнитель.
            _titleBrush = EnsureBrush(TrackTitle, ref _titleBrush, t => t.Foreground, (t, b) => t.Foreground = b,
                palette.PrimaryText);
            AnimateBrush(_titleBrush, palette.PrimaryText, duration, generation);

            _artistBrush = EnsureBrush(TrackArtist, ref _artistBrush, t => t.Foreground, (t, b) => t.Foreground = b,
                palette.SecondaryText);
            AnimateBrush(_artistBrush, palette.SecondaryText, duration, generation);

            // Рамка обложки — полупрозрачный фон панели из палитры.
            var coverTint = CoverPaletteFactory.WithAlpha(palette.PaneBackground, 0.55);
            _coverBorderBrush = EnsureBrush(CoverBorder, ref _coverBorderBrush, b => b.Background, (b, br) => b.Background = br,
                coverTint);
            AnimateBrush(_coverBorderBrush, coverTint, duration, generation);

            // Панель управления: фон, разделитель, время, иконки, акцент слайдера.
            Controls?.ApplyPalette(palette);

            // Текст песни и меню подписываются на палитру через сервис.
            // URL передаём, чтобы палитра попала и в кэш по обложке (иначе при
            // возврате к этому треку палитра пересчитывалась бы заново).
            CoverPaletteService.Publish(palette, paletteUrl);

            // Antigravity: палитра частиц из цветов обложки, чтобы фон «сливался».
            ApplyAntigravityPalette(palette, duration, generation);

            // Цвета текста песни анимируются так же, как остальные элементы окна.
            _ownLyricsPage?.ApplyCoverPaletteAnimated(palette, animate);
        }

        /// <summary>
        /// Передаёт палитру обложки в Antigravity: частицы окрашиваются в цвета
        /// обложки, а не в фиксированный градиент темы.
        /// </summary>
        private void ApplyAntigravityPalette(CoverPalette palette, TimeSpan duration, uint generation)
        {
            if (AntigravityBackground == null) return;

            // Градиент из акцента и светлого акцента обложки.
            var brush = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1)
            };
            brush.GradientStops.Add(new GradientStop { Offset = 0, Color = palette.Accent });
            brush.GradientStops.Add(new GradientStop { Offset = 0.5, Color = palette.AccentLight });
            brush.GradientStops.Add(new GradientStop { Offset = 1, Color = palette.Accent });

            AntigravityBackground.Palette = brush;
        }

        /// <summary>
        /// Возвращает кисть, которой можно управлять из кода.
        /// <para>
        /// Если у элемента уже есть <see cref="SolidColorBrush"/> (в т.ч. из темы/ресурсов),
        /// он не переиспользуется: цвет такой кисти может быть недоступен для записи
        /// (UnauthorizedAccessException при анимации). Поэтому кисть всегда своя —
        /// со стартовым цветом текущего оформления.
        /// </para>
        /// </summary>
        private static SolidColorBrush EnsureBrush<TElement>(TElement element, ref SolidColorBrush brush,
            Func<TElement, Brush> getter, Action<TElement, Brush> setter, Windows.UI.Color initial)
        {
            if (brush != null || element == null)
                return brush;

            // Стартовый цвет берём у существующей кисти, но саму кисть создаём новую.
            var start = getter(element) is SolidColorBrush existing ? existing.Color : initial;

            brush = new SolidColorBrush(start);
            setter(element, brush);
            return brush;
        }

        private void AnimateBrush(SolidColorBrush brush, Windows.UI.Color color, TimeSpan duration, uint generation)
        {
            if (brush == null)
                return;

            if (duration <= TimeSpan.Zero)
            {
                CoverPaletteService.TrySetColor(brush, color);
                return;
            }

            _ = CoverPaletteService.AnimateColorAsync(brush, color, duration, generation,
                g => g == _paletteGeneration);
        }

        #endregion

        #region Tabs persistence


        /// <summary>Сериализуемое описание вкладки окна плеера.</summary>
        private sealed class SavedTab
        {
            public int Type { get; set; }
            public string Id { get; set; }
            public string Header { get; set; }
            public string Glyph { get; set; }
            public bool IsClosable { get; set; }
            public bool IsActive { get; set; }
        }

        /// <summary>Подсвечивает пункт левого меню по активной вкладке.</summary>
        private void SyncMenuSelection()
        {
            if (TabHost == null || NavMenu == null)
                return;

            if (TabHost.IsPinnedActive)
            {
                NavMenu.ClearSelection();
                return;
            }

            var key = TabHost.Manager?.ActiveTab?.Key;
            if (key != null)
                NavMenu.SyncSelection(key);
        }

        #endregion

        #region Context menu

        private void ShowTrackContextMenu(FrameworkElement anchor)
        {
            if (MediaPlayerService.PlayingTrack == null)
                return;

            FlyOutControl.dataTrack = MediaPlayerService.PlayingTrack;
            FlyOutControl.ShowAt(anchor);
        }

        private void FlyOutControl_Opened(object sender, object e) => _autoHide.BlockAutoHide();

        private void FlyOutControl_Closed(object sender, object e) => _autoHide.UnblockAutoHide();

        #endregion

        #region Right pane: Lyrics <-> Queue

        /// <summary>
        /// Показывает раздел «Текст песни». Если раздел уже активен — просто
        /// выравниваем состояние переключателя (без анимации, чтобы не было «пустого» swap).
        /// </summary>
        public void ShowLyricsTab()
        {
            // «Текст песни» и «Очередь» живут в закреплённой вкладке: активируем её.
            TabHost?.ActivatePinned();
            SetSelectedSection(queueIndex: 0);

            // Раздел уже открыт — пересоздавать нечего, просто следим за синхронизацией.
            if (!_isQueueShown)
            {
                _ownLyricsPage?.Enable();
                return;
            }

            // Переход «Очередь» → «Текст»: страница текста была скрыта (Disable) и её
            // Win2D-канвас не отрисовывает строки после повторного показа. Пересоздаём
            // страницу целиком — это надёжнее, чем ждать пересоздания device.
            RecreateLyricsPage();

            _isQueueShown = false;

            // Входящий раздел показываем до старта анимации — иначе Composition её не отрисует.
            // Opacity НЕ сбрасываем здесь: начальный кадр задаётся в AnimateSwap (0f → 1f),
            // иначе при первом показе элемент, только что ставший Visible, мог не анимироваться.
            LyricsSection.Visibility = Visibility.Visible;

            RunSwapAnimation(showQueue: false);
        }

        /// <summary>
        /// Показывает раздел «Очередь». Если раздел уже активен — только выравниваем
        /// состояние вкладок, без повторной навигации.
        /// </summary>
        public void ShowQueueTab()
        {
            TabHost?.ActivatePinned();
            SetSelectedSection(queueIndex: 1);

            if (_isQueueShown)
                return; // уже открыта очередь

            _isQueueShown = true;

            // Раздел текста скрыт — останавливаем его таймер/загрузку.
            _ownLyricsPage?.Disable();

            QueuePane.LoadQueue();

            // Входящий раздел показываем до старта анимации — иначе Composition её не отрисует.
            // Opacity НЕ сбрасываем: начальный кадр задаётся в AnimateSwap (0f → 1f).
            QueueSection.Visibility = Visibility.Visible;

            RunSwapAnimation(showQueue: true);

            // После анимации список готов — прокручиваем к играющему треку.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ScrollQueueToPlayingTrack);
        }

        /// <summary>
        /// Выравнивает выбранный раздел в <see cref="SectionsSwitcher"/>.
        /// Свойство <c>choosen</c> само запускает анимацию «бегунка» и вызывает
        /// <c>onChangeSelected</c>, поэтому защищаемся от рекурсии флагом.
        /// </summary>
        private void SetSelectedSection(int queueIndex)
        {
            if (_syncingSwitcher || SectionsSwitcher.choosen == queueIndex)
                return;

            _syncingSwitcher = true;
            try
            {
                SectionsSwitcher.choosen = queueIndex;
            }
            finally
            {
                _syncingSwitcher = false;
            }
        }

        private const int SwapDurationMs = 260;

        /// <summary>
        /// Запускает Composition-анимацию переключения разделов — только кросс-фейд
        /// (без сдвигов по X/Y): уходящий раздел гаснет, приходящий проявляется.
        /// Таргеты задаются явно через ElementCompositionPreview — никаких
        /// Storyboard/TargetName, поэтому ошибка "Animation target not specified" невозможна.
        /// </summary>
        private void RunSwapAnimation(bool showQueue)
        {
            // Отменяем предыдущую анимацию (если пользователь быстро переключил вкладки).
            _activeSwapBatch?.Dispose();
            _activeSwapBatch = null;

            var incoming = showQueue ? QueueSection : LyricsSection;
            var outgoing = showQueue ? LyricsSection : QueueSection;

            var duration = TimeSpan.FromMilliseconds(SwapDurationMs);
            var compositor = ElementCompositionPreview.GetElementVisual(incoming).Compositor;
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.4f, 0f),
                new Vector2(0.2f, 1f));

            // Один scoped batch — оба фейда стартуют одновременно и завершаются вместе.
            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            _activeSwapBatch = batch;

            AnimateSwap(incoming, 0f, 1f, duration, easing);
            AnimateSwap(outgoing, 1f, 0f, duration, easing);

            batch.Completed += (s, e) =>
            {
                if (_activeSwapBatch != batch)
                    return; // анимацию уже заменили новой

                // По завершении прячем погасший раздел, чтобы он не перехватывал ввод.
                outgoing.Visibility = Visibility.Collapsed;
                outgoing.Opacity = 1;
                ResetOffset(outgoing);

                if (!showQueue)
                    QueuePane.Clear();

                _activeSwapBatch = null;
                batch.Dispose();
            };

            batch.End();
        }

        private static void AnimateSwap(FrameworkElement element, float fromOpacity, float toOpacity,
            TimeSpan duration, CompositionEasingFunction easing)
        {
            if (element == null)
                return;

            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;

            // Сбрасываем ранее наложенные Composition-анимации (Dispose() у batch этого не делает).
            TryStopAnimation(visual, "Opacity");
            ResetOffset(element);

            // Явный стартовый кадр: если элемент только что стал Visible (первое открытие
            // раздела), visual может не иметь корректной начальной Opacity — без keyframe 0f
            // анимация не запускается и раздел остаётся невидимым.
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, fromOpacity);
            fade.InsertKeyFrame(1f, toOpacity, easing);
            fade.Duration = duration;
            visual.StartAnimation("Opacity", fade);
        }

        /// <summary>
        /// Страховка от «залипшего» сдвига: анимация сдвига больше не используется,
        /// но если Translation когда-то остался выставленным — обнуляем его.
        /// </summary>
        private static void ResetOffset(FrameworkElement element)
        {
            if (element == null)
                return;

            var visual = ElementCompositionPreview.GetElementVisual(element);
            TryStopAnimation(visual, "Translation");
            visual.Offset = Vector3.Zero;
            element.Translation = Vector3.Zero;
        }

        /// <summary>
        /// Безопасно останавливает compositor-анимацию свойства. StopAnimation бросает
        /// ArgumentException (0x80070057), если для свойства не запущено ни одной анимации.
        /// </summary>
        private static void TryStopAnimation(Visual visual, string propertyName)
        {
            if (visual == null)
                return;

            try
            {
                visual.StopAnimation(propertyName);
            }
            catch (ArgumentException)
            {
                // Анимации для этого свойства нет — останавливать нечего.
            }
            catch (COMException)
            {
                // Визуал уже отключён/не готов — игнорируем.
            }
        }

        #endregion
    }
}

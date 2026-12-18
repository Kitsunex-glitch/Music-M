using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using VK_UI3.DB;
using VK_UI3.Services;
using VK_UI3.Services.Theme;
using VK_UI3.Views.Tabs;
using static VK_UI3.Views.SectionView;

namespace VK_UI3.Views.FullScreen
{
    /// <summary>
    /// Левое меню окна полноэкранного плеера.
    /// <para>
    /// Повторяет пункты главного окна (<c>MainView.NavWiv</c>), включая разделы, которые
    /// приложение получает от VK. Все <c>MainView.Open*</c> в полноэкранном режиме идут
    /// через <see cref="TabShellRegistry.Resolve"/>, то есть открываются вкладками этого окна.
    /// </para>
    /// <para>
    /// По умолчанию — узкая рейка иконок; разворачивается кнопкой (без раскрытия
    /// по наведению) и уезжает за край при бездействии мыши (управляет окно-владелец).
    /// </para>
    /// </summary>
    public sealed partial class FullScreenNavMenu : UserControl
    {
        // ===== РАЗМЕРЫ МЕНЮ — меняйте ТОЛЬКО здесь =====

        /// <summary>
        /// Ширина СВЁРНУТОГО меню — узкая рейка иконок.
        /// <para>
        /// Задаёт ширину оболочки в свёрнутом виде и сдвиг при автоскрытии
        /// (<c>HiddenOffset = RailWidth + 16</c>).
        /// ВАЖНО: продублировано в XAML — начальная <c>Width</c> корня
        /// <see cref="FullScreenNavMenu"/> и <c>CompactPaneLength</c> у <c>NavigationView</c>
        /// (оба должны совпадать с этим значением).
        /// </para>
        /// </summary>
        public const double RailWidth = 50;

        /// <summary>
        /// Ширина РАЗВЁРНУТОГО меню — полная панель с текстом и поиском.
        /// Продублировано в XAML: <c>OpenPaneLength</c> у <c>NavigationView</c>.
        /// </summary>
        public const double PaneWidth = 280;

        /// <summary>Длительность анимации ширины оболочки при открытии/закрытии панели.</summary>
        private static readonly TimeSpan PaneWidthAnimationDuration = TimeSpan.FromMilliseconds(220);

        /// <summary>
        /// На сколько меню уезжает вправо при автоскрытии. Ширина рейки + 16px запаса,
        /// чтобы за краем окна не оставался «огрызок» иконок.
        /// </summary>
        private const double HiddenOffset = RailWidth + 16;

        /// <summary>Длительность уезда/возврата меню при автоскрытии.</summary>
        private static readonly TimeSpan HideAnimationDuration = TimeSpan.FromMilliseconds(180);

        private bool _isRailVisible = true;

        // Меню свёрнуто (рейка 48px) или развёрнуто (панель 280px).
        // Это ЕДИНСТВЕННЫЙ источник правды: Nav.IsPaneOpen всегда true.
        private bool _isCollapsed;
        private bool _isApplyingPalette;
        private uint _paletteGeneration;

        // Анимация уезда меню: новая отменяет предыдущую.
        private uint _visibilityAnimationGeneration;

        // Анимация ширины оболочки меню: новая отменяет предыдущую.
        private uint _paneWidthAnimationGeneration;

        // Собственные кисти меню (см. ApplyPaletteAsync).
        private SolidColorBrush _foregroundBrush;
        private SolidColorBrush _paneBackgroundBrush;
        // Кисть иконок меню (шапка и пункты): красятся отдельно от текста,
        // иначе остаются в цвете темы и не следуют за палитрой обложки.
        private SolidColorBrush _iconBrush;

        // Пункты, соответствующие разделам VK (добавляются динамически).
        private readonly List<NavigationViewItem> _vkSectionItems = new();

        /// <summary>Открыт раздел (пункт меню нажат) — окно разблокирует автоскрытие.</summary>
        public event EventHandler Navigated;

        /// <summary>Развёрнутое меню открылось/закрылось (для блокировки автоскрытия оверлея).</summary>
        public event EventHandler<bool> PaneOpenChanged;

        public FullScreenNavMenu()
        {
            this.InitializeComponent();

            // Панель всегда раскрыта: NavigationView не «закрывается», меняется
            // только ширина оболочки (280 ↔ 48) по кнопке/Alt+M.
            Nav.IsPaneOpen = true;

            // Панель должна быть прозрачной с первого кадра — иначе до первого
            // события палитры справа видна серая плашка фона NavigationView.
            EnsureTransparentPaneBackground();

            // Стартовое состояние — свёрнуто: корень в XAML имеет Width = RailWidth,
            // то есть меню уже выглядит как рейка иконок. Флаг синхронизируем
            // с фактической шириной, иначе первый клик по кнопке «ничего не делает».
            _isCollapsed = Width < PaneWidth - 0.5;
            ApplyCollapsedVisuals();

            // Раскрытие по наведению отключено намеренно: меню сворачивает и
            // разворачивает только кнопка в шапке панели или Alt+M (см. TogglePane).
            Nav.PaneOpened += Nav_PaneOpened;
            Nav.PaneClosed += Nav_PaneClosed;

            // Цвета меню следуют за палитрой обложки.
            CoverPaletteService.PaletteChanged += OnPaletteChanged;
            ApplyPalette(CoverPaletteService.Current);

            // Разделы VK подтягиваются из главного окна (там они уже загружены).
            Loaded += (_, _) =>
            {
                SyncVkSections();
                UpdateYearResultsItem();
            };
            this.Unloaded += (_, _) => CoverPaletteService.PaletteChanged -= OnPaletteChanged;
        }

        /// <summary>Пункт «Итоги года» в меню плеера скрыт.</summary>
        private const bool ShowYearResultsItem = false;

        /// <summary>
        /// Обновляет пункт «Итоги года» в меню плеера.
        /// Сейчас пункт скрыт (<see cref="ShowYearResultsItem"/> = false): логика
        /// сохранена, но в меню он не показывается. Чтобы вернуть — поставить true.
        /// </summary>
        private void UpdateYearResultsItem()
        {
            if (YearResultsItem == null)
                return;

            if (!ShowYearResultsItem)
            {
                YearResultsItem.Visibility = Visibility.Collapsed;
                return;
            }

            var current = Helpers.YearResultsHelper.GetCurrent();
            if (current == null)
            {
                YearResultsItem.Visibility = Visibility.Collapsed;
                return;
            }

            var title = $"{Helpers.YearResultsHelper.Title} {current.Value.year}";
            YearResultsItem.Content = title;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(YearResultsItem, title);
            YearResultsItem.Visibility = Visibility.Visible;
        }

        /// <summary>Меню развёрнуто (полная панель), а не свёрнуто в рейку иконок.</summary>
        public bool IsPaneOpen => !_isCollapsed;

        #region Visibility (рейка / автоскрытие)

        /// <summary>
        /// Показывает или убирает меню за правым краем окна.
        /// Вызывается окном по событию автоскрытия оверлея.
        /// </summary>
        public void SetRailVisible(bool visible)
        {
            if (_isRailVisible == visible)
                return;

            _isRailVisible = visible;

            // Уезд за край НЕ меняет состояние «свёрнуто/развёрнуто»:
            // при возврате мыши меню выглядит так же, как было.
            AnimateTranslation(visible ? 0f : (float)HiddenOffset, visible);
        }

        /// <summary>
        /// Плавно уводит меню по горизонтали.
        /// Первый проход по кадрам выставляет финальные Opacity/HitTestVisible,
        /// чтобы меню не «моргало» на краю окна.
        /// </summary>
        private void AnimateTranslation(float toOffset, bool visible)
        {
            var generation = ++_visibilityAnimationGeneration;

            var from = Translation.X;
            var duration = HideAnimationDuration.TotalMilliseconds;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            void OnRendering(object sender, object args)
            {
                if (generation != _visibilityAnimationGeneration)
                {
                    Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnRendering;
                    return;
                }

                var progress = Math.Clamp(stopwatch.Elapsed.TotalMilliseconds / duration, 0d, 1d);
                // Ease-out cubic — та же кривая, что у анимаций палитры.
                var eased = 1 - Math.Pow(1 - progress, 3);

                Translation = new System.Numerics.Vector3(
                    (float)(from + (toOffset - from) * eased), 0f, 0f);

                if (progress >= 1d)
                {
                    Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnRendering;
                    Translation = new System.Numerics.Vector3(toOffset, 0f, 0f);
                    Nav.Opacity = visible ? 1 : 0;
                    Nav.IsHitTestVisible = visible;
                }
            }

            // Скрываем из hit-test сразу, чтобы уезжающее меню не перехватывало клики.
            if (!visible)
                Nav.IsHitTestVisible = false;

            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnRendering;
        }

        /// <summary>
        /// Разворачивает (<c>true</c>, ширина 280) или сворачивает (<c>false</c>, 48) меню.
        /// <para>
        /// <c>IsPaneOpen</c> при этом не трогается — панель всегда раскрыта.
        /// </para>
        /// </summary>
        public void SetPaneOpen(bool open)
        {
            // Сверяемся с ФАКТИЧЕСКОЙ шириной, а не только с флагом:
            // NavigationView в режиме Left рисует панель внутри контрола, и при
            // ширине 50px меню визуально свёрнуто, даже если _isCollapsed == false.
            // Без этой сверки первый клик по кнопке «ничего не делал» и разворот
            // требовал второго нажатия.
            var actuallyExpanded = Width >= PaneWidth - 0.5;
            var targetCollapsed = !open;

            if (_isCollapsed == targetCollapsed && actuallyExpanded == open)
            {
                EnsureShellWidth(open);
                return;
            }

            _isCollapsed = targetCollapsed;

            ApplyCollapsedVisuals();
            EnsureShellWidth(open);
            PaneOpenChanged?.Invoke(this, open);
        }

        /// <summary>Выставляет ширину оболочки по состоянию, если она уже не такая.</summary>
        private void EnsureShellWidth(bool expanded)
        {
            var target = expanded ? PaneWidth : RailWidth;
            if (Math.Abs(Width - target) < 0.5)
                return;

            AnimateShellWidth(target);
        }

        /// <summary>
        /// Прячет/показывает элементы, которые в рейке 48px не помещаются:
        /// строку поиска и подпись кнопки.
        /// </summary>
        private void ApplyCollapsedVisuals()
        {
            if (SearchBox != null)
            {
                // В свёрнутом виде строка поиска не помещается — принудительно прячем.
                if (_isCollapsed)
                    SearchBox.Visibility = Visibility.Collapsed;
            }

            if (SearchToggleText != null)
                SearchToggleText.Visibility = _isCollapsed ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>
        /// Переключает развёрнутое меню (кнопка / Alt+M).
        /// <para>
        /// Целевое состояние вычисляется ДО вызова: NavigationView сам меняет
        /// <c>IsPaneOpen</c> при клике по элементу внутри <c>PaneFooter</c>, и если
        /// читать флаг после клика, получалось двойное переключение (открыть и сразу закрыть).
        /// </para>
        /// </summary>
        public void TogglePane()
        {
            if (!_isRailVisible)
                SetRailVisible(true);

            // Целевое состояние определяем по фактической ширине, а не по флагу:
            // меню может быть визуально свёрнутым при _isCollapsed == false.
            var actuallyExpanded = Width >= PaneWidth - 0.5;

            SetPaneOpen(!actuallyExpanded);
        }

        /// <summary>
        /// Кнопка «свернуть/развернуть» в шапке панели.
        /// Панель NavigationView остаётся раскрытой — меняется только ширина оболочки.
        /// </summary>
        private void PaneToggleButton_Click(object sender, RoutedEventArgs e)
        {
            TogglePane();
        }

        /// <summary>
        /// Панель NavigationView раскрыта (в норме — всегда).
        /// Здесь только дозагружаем разделы VK; шириной оболочки управляет
        /// <see cref="SetPaneOpen"/>, а не состояние панели.
        /// </summary>
        private void Nav_PaneOpened(NavigationView sender, object args)
        {
            SyncVkSections();
        }

        /// <summary>
        /// Панель NavigationView закрылась. Мы её не закрываем сами — если это
        /// случилось (например, из-за темы/системы), возвращаем её в раскрытое
        /// состояние, чтобы меню не «исчезало».
        /// </summary>
        private void Nav_PaneClosed(NavigationView sender, object args)
        {
            // Панель должна оставаться раскрытой: сворачивание — это уменьшение
            // ширины оболочки, а не закрытие панели.
            if (!Nav.IsPaneOpen)
                Nav.IsPaneOpen = true;
        }

        /// <summary>
        /// Плавно меняет ширину ОБОЛОЧКИ меню (48 ↔ 280).
        /// <para>
        /// В режиме LeftCompact NavigationView всегда занимал OpenPaneLength, из-за чего
        /// свёрнутая рейка не отдавала место контенту. Теперь ширину задаёт корень
        /// UserControl, а панель внутри раскрывается оверлеем в этих пределах.
        /// </para>
        /// </summary>
        private void AnimateShellWidth(double toWidth)
        {
            var generation = ++_paneWidthAnimationGeneration;

            var from = Width;
            if (double.IsNaN(from) || from <= 0)
                from = RailWidth;

            if (Math.Abs(from - toWidth) < 0.5)
            {
                Width = toWidth;
                return;
            }

            var duration = PaneWidthAnimationDuration.TotalMilliseconds;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            void OnRendering(object sender, object args)
            {
                if (generation != _paneWidthAnimationGeneration)
                {
                    Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnRendering;
                    return;
                }

                var progress = Math.Clamp(stopwatch.Elapsed.TotalMilliseconds / duration, 0d, 1d);
                // Ease-out cubic — та же кривая, что у анимаций палитры.
                var eased = 1 - Math.Pow(1 - progress, 3);

                Width = from + (toWidth - from) * eased;

                if (progress >= 1d)
                {
                    Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnRendering;
                    Width = toWidth;
                }
            }

            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnRendering;
        }

        /// <summary>Раскрывает/скрывает строку поиска (панель при этом разворачивается).</summary>
        private void SearchToggleButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_isRailVisible)
                SetRailVisible(true);

            var expand = SearchBox == null || SearchBox.Visibility == Visibility.Collapsed;

            if (SearchBox != null)
                SearchBox.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;

            // В компактной рейке строки не видно — разворачиваем панель.
            if (expand)
            {
                SetPaneOpen(true);
                SearchBox?.Focus(FocusState.Programmatic);
            }
        }

        /// <summary>Enter в строке поиска: результаты открываются вкладкой этого окна.</summary>
        private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            var query = args.QueryText?.Trim();
            if (string.IsNullOrEmpty(query))
                return;

            MainView.OpenSearchSection(query);

            // Панель не закрываем: после поиска меню остаётся в текущем
            // состоянии (свёрнуто/развёрнуто), но строку поиска прячем.
            if (SearchBox != null)
                SearchBox.Visibility = Visibility.Collapsed;

            Navigated?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region Navigation

        private void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
        {
            var item = args.InvokedItemContainer as NavigationViewItem;
            var tag = item?.Tag as string;
            if (string.IsNullOrEmpty(tag))
                return;

            // Раздел VK: открывается по своему id (как в MainView.NavWiv).
            if (tag.StartsWith("vk-section:", StringComparison.Ordinal))
            {
                OpenVkSection(item);
            }
            else
            {
                Navigate(tag);
            }

            // Меню остаётся раскрытым: свёрнутое состояние — это ширина 48px,
            // а не закрытая панель. Пользователь сам решает, свернуть ли её.
            Navigated?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Клик по «Параметры». Элементы в <c>PaneFooter</c> не поднимают
        /// <c>NavigationView.ItemInvoked</c>, поэтому обрабатываем явно.
        /// </summary>
        private void SettingsItem_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            e.Handled = true;

            MainView.OpenSettings();
            Navigated?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Открывает раздел во вкладке текущей оболочки (в полноэкранном режиме — этого окна).</summary>
        private static void Navigate(string tag)
        {
            switch (tag)
            {
                case "my-music":
                    MainView.OpenMyPage(SectionType.MyListAudio);
                    break;

                case "my-playlists":
                    MainView.OpenPlayListLists(null, OpenedPlayList.UserPlayList);
                    break;

                case "playlists":
                    MainView.OpenPlayListLists(null, OpenedPlayList.UserAlbums);
                    break;

                case "friends":
                    MainView.OpenMyPage(SectionType.LoadFriends);
                    break;

                case "attachments":
                    MainView.OpenMyPage(SectionType.ConversDialogs);
                    break;

                case "for-you":
                    // «Для Вас» — рекомендации владельца (-21): та же вкладка, что и в главном окне.
                    // ВАЖНО: сигнатура — OpenPlayList(albumId, ownerId, accessKey), то есть
                    // сначала id плейлиста (-21), затем владелец (текущий аккаунт).
                    // В главном окне вызов именно такой: OpenPlayList(-21, AccountsDB.activeAccount.id).
                    // Перепутанный порядок открывал чужой плейлист.
                    MainView.OpenPlayList(-21, AccountsDB.activeAccount.id, null);
                    break;

                case "settings":
                    MainView.OpenSettings();
                    break;

                case "year-results":
                    MainView.OpenYearResults();
                    break;
            }
        }

        /// <summary>
        /// Раздел, полученный от VK: заголовок и иконка уже в пункте меню,
        /// id раздела зашит в Tag («vk-section:<id>»).
        /// </summary>
        private static void OpenVkSection(NavigationViewItem item)
        {
            const string prefix = "vk-section:";
            var tag = item.Tag as string;
            if (tag == null || !tag.StartsWith(prefix, StringComparison.Ordinal))
                return;

            var sectionId = tag.Substring(prefix.Length);
            if (string.IsNullOrWhiteSpace(sectionId))
                return;

            MainView.OpenSection(
                sectionId,
                SectionType.None,
                item.Content?.ToString(),
                (item.Icon as FontIcon)?.Glyph);
        }

        /// <summary>
        /// Копирует в это меню разделы VK из главного окна (они добавляются туда асинхронно
        /// после ответа API). Вызывается при загрузке меню и при открытии панели.
        /// <para>
        /// Структура — та же, что в <c>MainView.NavWiv</c>: статические пункты,
        /// разделитель, затем разделы VK. Заголовка «Разделы VK» нет — разделитель
        /// показывается только когда разделы действительно есть, иначе он висел
        /// пустой линией в конце меню.
        /// </para>
        /// </summary>
        public void SyncVkSections()
        {
            try
            {
                var source = MainView.mainView?.GetVkSectionMenuItems();
                if (source == null)
                    return;

                // Уже синхронизированные пункты пересоздаём, чтобы не плодить дубликаты.
                foreach (var existing in _vkSectionItems)
                    Nav.MenuItems.Remove(existing);
                _vkSectionItems.Clear();

                // Разделы вставляются перед якорем (пустым заголовком), который
                // всегда последний в MenuItems — так «Параметры» остаются в подвале.
                var anchorIndex = VkSectionsAnchor != null
                    ? Nav.MenuItems.IndexOf(VkSectionsAnchor)
                    : -1;
                var insertIndex = anchorIndex >= 0 ? anchorIndex : Nav.MenuItems.Count;

                foreach (var section in source)
                {
                    if (string.IsNullOrWhiteSpace(section?.Title))
                        continue;

                    var item = new NavigationViewItem
                    {
                        Content = section.Title,
                        Tag = "vk-section:" + section.SectionId,
                        Icon = new FontIcon { Glyph = string.IsNullOrEmpty(section.Glyph) ? "\uE10F" : section.Glyph },
                    };

                    Nav.MenuItems.Insert(insertIndex, item);
                    insertIndex++;

                    _vkSectionItems.Add(item);
                }

                // Разделитель нужен только при наличии разделов VK.
                if (VkSectionsSeparator != null)
                {
                    VkSectionsSeparator.Visibility =
                        _vkSectionItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                }

                SyncSelection(ActiveTabKey());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FullScreenNavMenu] Синхронизация разделов VK не удалась: {ex.Message}");
            }
        }

        private static TabKey ActiveTabKey()
            => TabShellRegistry.FullScreen?.Tabs?.ActiveTab?.Key;

        /// <summary>
        /// Подсвечивает пункт меню, соответствующий активной вкладке
        /// (аналог <c>MainView.SyncMenuSelection</c>).
        /// <para>
        /// <c>NavigationView.SelectedItem</c> бросает <see cref="ArgumentOutOfRangeException"/>
        /// (HRESULT 0x8000000B, «invalid vector subscript»), если переданный элемент ещё
        /// не включён в визуальное дерево меню — так бывает в момент создания вкладки,
        /// когда меню перестраивается. Поэтому вызов защищён и отложен до загрузки меню.
        /// </para>
        /// </summary>
        public void SyncSelection(TabKey key)
        {
            var target = ResolveMenuItem(key);
            SetSelectedItemSafely(target);
        }

        /// <summary>Снимает выделение (активна закреплённая вкладка «Текст и очередь»).</summary>
        public void ClearSelection()
        {
            SetSelectedItemSafely(null);
        }

        /// <summary>
        /// Безопасно выставляет <c>Nav.SelectedItem</c>.
        /// Если меню ещё не готово (элемент не в дереве) — повторяет попытку
        /// на следующем проходе диспетчера, не роняя приложение.
        /// </summary>
        private void SetSelectedItemSafely(object target)
        {
            if (Nav == null)
                return;

            try
            {
                Nav.SelectedItem = target;
                return;
            }
            catch (ArgumentOutOfRangeException)
            {
                // Элемент ещё не в визуальном дереве меню — откладываем.
            }
            catch (System.Runtime.InteropServices.COMException ex) when (IsInvalidSubscript(ex))
            {
                // WinRT иногда заворачивает ту же ошибку в COMException (0x8000000B).
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[FullScreenNavMenu] SelectedItem не выставлен: {ex.GetType().Name}: {ex.Message}");
                return;
            }

            var dispatcher = this.DispatcherQueue;
            if (dispatcher == null || !dispatcher.TryEnqueue(() => SetSelectedItemSafely(target)))
            {
                System.Diagnostics.Debug.WriteLine(
                    "[FullScreenNavMenu] SelectedItem не выставлен: элемент вне визуального дерева");
            }
        }

        /// <summary>HRESULT 0x8000000B — «invalid vector subscript» из NavigationView.</summary>
        private static bool IsInvalidSubscript(System.Runtime.InteropServices.COMException ex)
            => (uint)ex.HResult == 0x8000000B;

        private NavigationViewItem ResolveMenuItem(TabKey key)
        {
            if (key == null)
                return null;

            // ВАЖНО: только элементы MenuItems. SelectedItem у NavigationView
            // ищет индекс в собственном векторе пунктов меню, а элементы PaneFooter
            // (например «Параметры») туда не входят — присваивание такого элемента
            // бросает ArgumentOutOfRangeException (0x8000000B, «invalid vector subscript»).
            var items = new Dictionary<string, NavigationViewItem>
            {
                ["my-music"] = MyMusicItem,
                ["my-playlists"] = MyPlaylistsItem,
                ["playlists"] = PlaylistsItem,
                ["friends"] = FriendsMusicItem,
              //  ["attachments"] = AttachmentsItem,
                ["for-you"] = ForYouItem,
            };

            var tag = key.Type switch
            {
                SectionType.MyListAudio => "my-music",
                SectionType.UserPlayListList => string.IsNullOrEmpty(key.Id) ? "my-playlists" : "playlists",
                SectionType.LoadFriends => "friends",
                SectionType.ConversDialogs => "attachments",
                // TabContentFactory.PlaylistById формирует ключ как "{ownerId}_{albumId}_{accessKey}".
                // «Для Вас» — плейлист -21 текущего пользователя, то есть "<uid>_-21_".
                SectionType.PlayList when key.Id == $"{AccountsDB.activeAccount.id}_-21_" => "for-you",
                // «Параметры» живут в PaneFooter и не могут быть SelectedItem — выделения нет.
                SectionType.None when key.Id == "settings" => null,
                _ => null,
            };

            if (tag != null && items.TryGetValue(tag, out var item))
                return item;

            // Раздел VK: ищем пункт с тем же id.
            if (tag == null && !string.IsNullOrEmpty(key.Id))
            {
                foreach (var vkItem in _vkSectionItems)
                {
                    if (vkItem.Tag is string t && t == "vk-section:" + key.Id)
                        return vkItem;
                }
            }

            return null;
        }

        #endregion

        #region Palette

        private async void OnPaletteChanged(object sender, CoverPalette palette)
        {
            await ApplyPaletteAsync(palette);
        }

        private void ApplyPalette(CoverPalette palette)
        {
            _ = ApplyPaletteAsync(palette);
        }

        /// <summary>
        /// Красит панель меню в цвета обложки: полупрозрачный фон панели,
        /// основной цвет текста и разделители.
        /// </summary>
        private async System.Threading.Tasks.Task ApplyPaletteAsync(CoverPalette palette)
        {
            if (palette == null || _isApplyingPalette)
                return;

            _isApplyingPalette = true;
            var generation = ++_paletteGeneration;

            try
            {
                var duration = TimeSpan.FromMilliseconds(320);

                // Фон панели полностью прозрачный: сквозь меню должен просвечивать
                // градиент окна, иначе справа появляется «плашка» — непрозрачный
                // прямоугольник панели NavigationView на всю высоту окна.
                EnsureTransparentPaneBackground();

                // Текст: своя кисть, чтобы не зависеть от темы (и не падать на read-only кисти).
                _foregroundBrush ??= new SolidColorBrush(palette.PrimaryText);
                Nav.Foreground = _foregroundBrush;

                // Иконки шапки и пунктов меню: красятся своей кистью. NavigationView
                // не всегда перекрашивает глифы иконок вслед за Foreground (у кнопок
                // шапки свой ButtonForeground, у пунктов — NavigationViewItemForeground),
                // поэтому задаём цвет иконок явно.
                _iconBrush ??= new SolidColorBrush(palette.PrimaryText);
                ApplyIconBrush(_iconBrush);

                await System.Threading.Tasks.Task.WhenAll(
                    CoverPaletteService.AnimateColorAsync(_foregroundBrush, palette.PrimaryText,
                        duration, generation, IsCurrentPalette),
                    CoverPaletteService.AnimateColorAsync(_iconBrush, palette.PrimaryText,
                        duration, generation, IsCurrentPalette));
            }
            finally
            {
                _isApplyingPalette = false;
            }
        }

        /// <summary>
        /// Красит кистью иконки шапки панели и всех пунктов меню (включая динамические
        /// разделы VK). Кисть общая — анимация её цвета обновляет все иконки сразу.
        /// </summary>
        private void ApplyIconBrush(SolidColorBrush brush)
        {
            if (brush == null)
                return;

            if (PaneToggleIcon != null)
                PaneToggleIcon.Foreground = brush;
            if (SearchToggleIcon != null)
                SearchToggleIcon.Foreground = brush;

            foreach (var item in Nav.MenuItems)
            {
                if (item is NavigationViewItem nvi && nvi.Icon is FontIcon icon)
                    icon.Foreground = brush;
            }

            foreach (var item in Nav.FooterMenuItems)
            {
                if (item is NavigationViewItem nvi && nvi.Icon is FontIcon icon)
                    icon.Foreground = brush;
            }

            // Динамически добавленные разделы VK (хранятся отдельным списком).
            foreach (var nvi in _vkSectionItems)
            {
                if (nvi?.Icon is FontIcon icon)
                    icon.Foreground = brush;
            }
        }

        /// <summary>
        /// Убирает фон панели NavigationView (ресурс <c>NavigationViewPaneBackground</c>).
        /// <para>
        /// Панель занимает всю высоту окна; любой непрозрачный фон даёт «плашку»
        /// у правого края поверх градиента. Меню должно быть стеклянным: фон окна
        /// и так просвечивает через него, а элементы (иконки/текст) читаются за счёт
        /// цвета текста и подсветки выбранного пункта.
        /// </para>
        /// </summary>
        private void EnsureTransparentPaneBackground()
        {
            if (_paneBackgroundBrush != null)
                return;

            // Windows.UI.Colors в этом проекте недоступен — строим прозрачный цвет напрямую.
            _paneBackgroundBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));

            // Ключи есть в теме WinUI — перезаписываем, чтобы не заводить второй ресурс.
            // PaneRoot темы тоже может рисовать фон — гасим и его.
            Nav.Resources["NavigationViewPaneBackground"] = _paneBackgroundBrush;
            Nav.Resources["NavigationViewContentBackground"] = _paneBackgroundBrush;
            Nav.Resources["NavigationViewDefaultPaneBackground"] = _paneBackgroundBrush;
            Nav.Resources["NavigationViewExpandedPaneBackground"] = _paneBackgroundBrush;

            // Страховка: сам контрол и корень оболочки не должны рисовать фон.
            Nav.Background = _paneBackgroundBrush;
            this.Background = _paneBackgroundBrush;
        }

        private bool IsCurrentPalette(uint generation) => generation == _paletteGeneration;

        #endregion
    }
}

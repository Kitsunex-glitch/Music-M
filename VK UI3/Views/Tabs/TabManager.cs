using KrotosNavigationFrame;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;

namespace VK_UI3.Views.Tabs
{
    /// <summary>
    /// Реестр вкладок приложения поверх <see cref="TabView"/>.
    /// Не знает о содержимом страниц: только создаёт/ищет/закрывает вкладки
    /// и хранит активную. Навигация внутри вкладки выполняется её собственным
    /// <see cref="NavigateFrame"/>.
    /// </summary>
    public sealed class TabManager
    {
        private readonly TabView _tabView;
        private readonly List<TabEntry> _tabs = new();
        private bool _suspendSelectionSync;
        private bool _isEnabled = true;

        public TabManager(TabView tabView)
        {
            _tabView = tabView ?? throw new ArgumentNullException(nameof(tabView));
            _tabView.SelectionChanged += TabView_SelectionChanged;
        }

        /// <summary>Все вкладки в порядке ленты.</summary>
        public IReadOnlyList<TabEntry> Tabs => _tabs;

        /// <summary>Активная вкладка.</summary>
        public TabEntry ActiveTab { get; private set; }

        /// <summary>
        /// Лента вкладок активна. При <c>false</c> (например, главное окно при открытом
        /// полноэкранном плеере) новые вкладки не создаются и вкладки не закрываются —
        /// навигация идёт в уже активную вкладку.
        /// </summary>
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled == value)
                    return;

                _isEnabled = value;
                EnabledChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>Состояние <see cref="IsEnabled"/> изменилось.</summary>
        public event EventHandler EnabledChanged;

        /// <summary>Пользователь переключил вкладку.</summary>
        public event EventHandler<TabEntry> ActiveTabChanged;

        /// <summary>Вкладка создана.</summary>
        public event EventHandler<TabEntry> TabCreated;

        /// <summary>Вкладка закрыта.</summary>
        public event EventHandler<TabEntry> TabClosed;

        /// <summary>Пользователь запросил закрытие вкладки через TabView (кнопка / Ctrl+F4).</summary>
        public event EventHandler<TabEntry> CloseRequested;

        /// <summary>Запрос создания новой пустой вкладки (кнопка «+»).</summary>
        public event EventHandler AddTabRequested;

        #region Creation

        /// <summary>
        /// Создаёт вкладку и добавляет её в ленту. Контент создаётся вызывающим кодом.
        /// </summary>
        public TabEntry Create(TabKey key, string header, string glyph, bool isClosable = true, bool isPinned = false)
        {
            var entry = new TabEntry(key, header, glyph)
            {
                IsClosable = isClosable && !isPinned,
                IsPinned = isPinned
            };

            var frame = new NavigateFrame();
            // Контент вкладки должен занимать всю её площадь: иначе страницы
            // получают только desired size и центрированные элементы уезжают вверх.
            frame.HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch;
            frame.VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch;
            entry.ContentFrame = frame;

            var item = new TabViewItem
            {
                Content = frame,
                IsClosable = isClosable && !isPinned,
                HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch,
                IconSource = string.IsNullOrWhiteSpace(glyph)
                    ? null
                    : new FontIconSource { Glyph = glyph }
            };
            item.Header = header;
            entry.Item = item;

            _tabs.Add(entry);
            _tabView.TabItems.Add(item);

            TabCreated?.Invoke(this, entry);
            return entry;
        }

        /// <summary>Создаёт вкладку и сразу делает её активной.</summary>
        public TabEntry CreateAndActivate(TabKey key, string header, string glyph, bool isClosable = true, bool isPinned = false)
        {
            var entry = Create(key, header, glyph, isClosable, isPinned);
            Activate(entry);
            return entry;
        }

        #endregion

        #region Lookup / activation

        public TabEntry Find(TabKey key)
        {
            if (key == null)
                return null;

            return _tabs.FirstOrDefault(t => t.Key != null && t.Key.Equals(key));
        }

        public TabEntry FromItem(TabViewItem item) => _tabs.FirstOrDefault(t => ReferenceEquals(t.Item, item));

        public void Activate(TabEntry entry)
        {
            if (entry?.Item == null)
                return;

            // Неактивная лента: держим активной единственную текущую вкладку.
            if (!_isEnabled && ActiveTab != null && !ReferenceEquals(ActiveTab, entry))
                return;

            if (!ReferenceEquals(ActiveTab, entry))
                ActiveTab = entry;

            if (!ReferenceEquals(_tabView.SelectedItem, entry.Item))
            {
                _suspendSelectionSync = true;
                try
                {
                    _tabView.SelectedItem = entry.Item;
                }
                finally
                {
                    _suspendSelectionSync = false;
                }
            }

            ActiveTabChanged?.Invoke(this, entry);
        }

        /// <summary>Вкладка, которой принадлежит фрейм в её стеке навигации.</summary>
        public TabEntry FindByFrame(Microsoft.UI.Xaml.Controls.Frame frame)
        {
            if (frame == null)
                return null;

            foreach (var tab in _tabs)
            {
                var content = tab.ContentFrame;
                if (content == null)
                    continue;

                if (ReferenceEquals(content.frameCurrent?.Frame, frame))
                    return tab;

                foreach (var child in content.Children)
                {
                    if (ReferenceEquals(child, frame))
                        return tab;
                }
            }

            return null;
        }

        /// <summary>Обновляет заголовок/иконку вкладки.</summary>
        public void UpdateHeader(TabEntry entry, string header, string glyph = null)
        {
            if (entry == null)
                return;

            if (header != null)
                entry.Header = header;
            if (glyph != null)
                entry.Glyph = glyph;

            entry.ApplyHeader();
        }

        /// <summary>Задаёт автоматический заголовок (ручное переименование имеет приоритет).</summary>
        public void SetAutoHeader(TabEntry entry, string header, string glyph = null)
        {
            if (entry == null)
                return;

            if (header != null)
                entry.AutoHeader = header;
            if (glyph != null)
                entry.Glyph = glyph;

            entry.ApplyHeader();
        }

        #endregion

        #region Closing

        /// <summary>
        /// Закрывает вкладку (включая последнюю — тогда вкладок не остаётся).
        /// Возвращает true, если вкладка действительно закрыта.
        /// </summary>
        public bool Close(TabEntry entry, bool allowLast = true)
        {
            if (entry == null || !_tabs.Contains(entry))
                return false;

            // Закреплённую вкладку закрыть нельзя ни кнопкой, ни Ctrl+F4, ни кодом.
            if (entry.IsPinned)
                return false;

            var index = _tabs.IndexOf(entry);
            _tabs.Remove(entry);

            _suspendSelectionSync = true;
            try
            {
                _tabView.TabItems.Remove(entry.Item);
            }
            finally
            {
                _suspendSelectionSync = false;
            }

            // Снимаем подписки, навешенные на элементы вкладки при создании, — иначе
            // лямбда-обработчики (Navigated/DoubleTapped) удерживали бы вкладку.
            entry.DetachHandlers();

            entry.Item.Content = null;
            entry.ContentFrame?.Children.Clear();

            if (ReferenceEquals(ActiveTab, entry))
            {
                var next = _tabs.Count == 0
                    ? null
                    : _tabs[Math.Min(index, _tabs.Count - 1)];

                ActiveTab = null;
                if (next != null)
                    Activate(next);
            }

            TabClosed?.Invoke(this, entry);
            return true;
        }

        /// <summary>Закрывает все вкладки, кроме указанной (или кроме всех неактивных, если null).</summary>
        public void CloseAllExcept(TabEntry keep)
        {
            foreach (var tab in _tabs.Where(t => !ReferenceEquals(t, keep)).ToList())
            {
                Close(tab, allowLast: true);
            }
        }

        /// <summary>
        /// Закрывает абсолютно все вкладки, включая последнюю и закреплённые.
        /// Используется при смене аккаунта: состояние всех вкладок невалидно,
        /// поэтому лента очищается полностью, а домашняя вкладка создаётся заново.
        /// </summary>
        public void CloseAll()
        {
            foreach (var tab in _tabs.ToList())
            {
                // Закреплённую вкладку обычный Close пропускает — снимаем флаг,
                // иначе лента останется с невалидным контентом прежнего аккаунта.
                tab.IsPinned = false;
                Close(tab, allowLast: true);
            }
        }

        /// <summary>Закрывает все вкладки, кроме указанной (пункт меню «Закрыть другие»).</summary>
        public void CloseOthers(TabEntry keep)
        {
            if (keep == null || !_tabs.Contains(keep))
                return;

            foreach (var tab in _tabs.Where(t => !ReferenceEquals(t, keep)).ToList())
            {
                Close(tab, allowLast: true);
            }
        }

        /// <summary>
        /// Закрывает вкладки, расположенные левее указанной
        /// (пункт меню «Закрыть вкладки слева»).
        /// </summary>
        public void CloseToLeft(TabEntry reference)
        {
            if (reference == null || !_tabs.Contains(reference))
                return;

            var index = _tabs.IndexOf(reference);
            if (index <= 0)
                return;

            foreach (var tab in _tabs.Take(index).ToList())
            {
                Close(tab, allowLast: true);
            }
        }

        /// <summary>
        /// Закрывает вкладки, расположенные правее указанной
        /// (пункт меню «Закрыть вкладки справа»).
        /// </summary>
        public void CloseToRight(TabEntry reference)
        {
            if (reference == null || !_tabs.Contains(reference))
                return;

            var index = _tabs.IndexOf(reference);
            if (index < 0 || index >= _tabs.Count - 1)
                return;

            foreach (var tab in _tabs.Skip(index + 1).ToList())
            {
                Close(tab, allowLast: true);
            }
        }

        /// <summary>Есть ли вкладки левее указанной (для доступности пунктов меню).</summary>
        public bool HasTabsToLeft(TabEntry reference)
            => reference != null && _tabs.Contains(reference) && _tabs.IndexOf(reference) > 0;

        /// <summary>Есть ли вкладки правее указанной (для доступности пунктов меню).</summary>
        public bool HasTabsToRight(TabEntry reference)
        {
            if (reference == null || !_tabs.Contains(reference))
                return false;

            return _tabs.IndexOf(reference) < _tabs.Count - 1;
        }

        /// <summary>Есть ли другие вкладки, кроме указанной (для доступности пунктов меню).</summary>
        public bool HasOtherTabs(TabEntry reference)
            => reference != null && _tabs.Contains(reference) && _tabs.Count > 1;

        /// <summary>Закрывает все незакреплённые вкладки.</summary>
        public void CloseAllUnpinned()
        {
            foreach (var tab in _tabs.Where(t => !t.IsPinned).ToList())
            {
                Close(tab, allowLast: true);
            }
        }

        #endregion

        #region TabView events

        internal void HookTabViewEvents()
        {
            _tabView.TabCloseRequested += TabView_TabCloseRequested;
            _tabView.AddTabButtonClick += TabView_AddTabButtonClick;
        }

        private void TabView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suspendSelectionSync)
                return;

            if (_tabView.SelectedItem is TabViewItem item)
            {
                var entry = FromItem(item);
                if (entry == null)
                    return;

                // Лента заморожена (главное окно при открытом полноэкранном плеере):
                // пользовательские переключения игнорируются — возвращаем активную вкладку.
                if (!_isEnabled && ActiveTab != null && !ReferenceEquals(ActiveTab, entry))
                {
                    _suspendSelectionSync = true;
                    try
                    {
                        _tabView.SelectedItem = ActiveTab.Item;
                    }
                    finally
                    {
                        _suspendSelectionSync = false;
                    }
                    return;
                }

                if (!ReferenceEquals(ActiveTab, entry))
                {
                    ActiveTab = entry;
                    ActiveTabChanged?.Invoke(this, entry);
                }
            }
        }

        private void TabView_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
        {
            var entry = args.Tab != null ? FromItem(args.Tab) : FindByItem(args.Item as TabViewItem);
            if (entry == null || entry.IsPinned)
                return;

            CloseRequested?.Invoke(this, entry);
        }

        private void TabView_AddTabButtonClick(TabView sender, object args)
        {
            if (!_isEnabled)
                return;

            AddTabRequested?.Invoke(this, EventArgs.Empty);
        }

        private TabEntry FindByItem(TabViewItem item)
        {
            if (item == null)
                return null;

            return _tabs.FirstOrDefault(t => ReferenceEquals(t.Item, item));
        }

        #endregion
    }
}

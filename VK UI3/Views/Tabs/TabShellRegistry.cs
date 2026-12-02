using System;
using System.Collections.Generic;
using System.Linq;

namespace VK_UI3.Views.Tabs
{
    /// <summary>
    /// Реестр оболочек с вкладками: главное окно, окно полноэкранного плеера
    /// и любые будущие окна с лентой вкладок.
    /// <para>
    /// Оболочка выбирается по <b>фактически активному окну</b>: статические хелперы
    /// навигации (<c>MainView.Open*</c>) через <see cref="Resolve"/> попадают в то окно,
    /// в котором пользователь сейчас работает. Раньше выбор определялся только фактом
    /// «открыт ли полноэкранный плеер», из-за чего контент улетал в плеер, даже когда
    /// пользователь кликал в главном окне.
    /// </para>
    /// </summary>
    public static class TabShellRegistry
    {
        // Все зарегистрированные окна-оболочки. Порядок — порядок регистрации;
        // при выборе активного окна порядок не важен (активность помечается явно).
        private static readonly List<ITabShell> _shells = new();

        // Оболочка, которой пользователь пользовался последней (в т.ч. если окно
        // уже потеряло фокус, но нового активного окна приложения ещё нет).
        private static ITabShell _lastActive;

        /// <summary>Оболочка главного окна (null до загрузки MainView).</summary>
        public static ITabShell Main => _shells.FirstOrDefault(s => s.Kind == ShellKind.Main);

        /// <summary>Оболочка окна полноэкранного плеера (null, когда окно закрыто).</summary>
        public static ITabShell FullScreen => _shells.FirstOrDefault(s => s.Kind == ShellKind.FullScreen);

        /// <summary>Все зарегистрированные оболочки (только для чтения).</summary>
        public static IReadOnlyList<ITabShell> Shells => _shells;

        /// <summary>Оболочка сменилась (для обновления лент вкладок в окнах).</summary>
        public static event EventHandler<ITabShell> ActiveShellChanged;

        /// <summary>Список окон изменился (открылось/закрылось окно с вкладками).</summary>
        public static event EventHandler ShellsChanged;

        #region Регистрация

        /// <summary>Регистрирует оболочку окна (идемпотентно по <see cref="ITabShell.ShellId"/>).</summary>
        public static void Register(ITabShell shell)
        {
            if (shell == null)
                return;

            var existing = _shells.FirstOrDefault(s => s.ShellId == shell.ShellId);
            if (existing != null)
            {
                if (ReferenceEquals(existing, shell))
                    return;

                _shells.Remove(existing);
            }

            _shells.Add(shell);
            ShellsChanged?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>Снимает оболочку с регистрации (окно закрылось).</summary>
        public static void Unregister(ITabShell shell)
        {
            if (shell == null)
                return;

            if (!_shells.Remove(shell))
                return;

            if (ReferenceEquals(_lastActive, shell))
                _lastActive = null;

            ShellsChanged?.Invoke(null, EventArgs.Empty);

            // Активная оболочка закрылась — переключаемся на первое доступное окно.
            if (shell.Kind == ShellKind.FullScreen)
                ShellState.SetFullScreenOpen(false);

            NotifyActivated(Resolve());
        }

        #endregion

        #region Активность окна

        /// <summary>
        /// Окно получило фокус. Вызывается из <c>Window.Activated</c> каждого окна.
        /// </summary>
        public static void NotifyActivated(ITabShell shell)
        {
            if (shell == null)
                return;

            // Оболочка могла быть зарегистрирована не через Register (например,
            // окно плеера выставило себя в реестр напрямую) — добавляем.
            if (!_shells.Contains(shell))
                Register(shell);

            var changed = !ReferenceEquals(_lastActive, shell);
            _lastActive = shell;

            ShellState.Set(shell.Kind);

            if (changed)
                ActiveShellChanged?.Invoke(null, shell);
        }

        /// <summary>
        /// Окно потеряло фокус. Активную оболочку не меняем: если фокус ушёл в другое
        /// приложение, пользователь всё равно «остаётся» в этом окне.
        /// </summary>
        public static void NotifyDeactivated(ITabShell shell)
        {
            // Ничего не делаем намеренно: смена оболочки происходит только
            // при активации другого окна приложения.
        }

        /// <summary>
        /// Оболочка, в которую нужно открывать контент: активное окно приложения.
        /// Если активного нет (приложение не в фокусе) — последнее использованное,
        /// иначе главное окно.
        /// </summary>
        public static ITabShell Resolve()
        {
            if (_lastActive != null && _lastActive.IsReady)
                return _lastActive;

            var active = _shells.FirstOrDefault(s => s.IsWindowActive && s.IsReady);
            if (active != null)
                return active;

            var main = Main;
            if (main != null)
                return main;

            return _shells.FirstOrDefault(s => s.IsReady);
        }

        #endregion

        #region Перенос вкладок между окнами

        /// <summary>
        /// Переносит вкладки из одной оболочки в другую (например, из окна плеера
        /// в главное окно при выходе из полноэкранного режима).
        /// Возвращает количество перенесённых вкладок.
        /// </summary>
        public static int TransferTabs(ITabShell source, ITabShell target)
        {
            if (source?.Tabs == null || target == null || !target.IsReady || !target.CanAcceptTransferredTabs)
                return 0;

            if (ReferenceEquals(source, target))
                return 0;

            var active = source.Tabs.ActiveTab;
            var count = 0;

            // Активную вкладку переносим последней, чтобы после переноса её можно было
            // активировать в целевом окне (иначе активация уйдёт на несуществующую вкладку).
            var tabs = new List<TabEntry>();
            foreach (var tab in source.GetTransferableTabs())
            {
                if (tab?.Key == null)
                    continue;

                if (active != null && ReferenceEquals(tab, active))
                    continue;

                tabs.Add(tab);
            }

            if (active != null && !active.IsPinned && active.Key != null)
                tabs.Add(active);

            foreach (var tab in tabs)
            {
                if (target.OpenInTab(TabContentFrom(tab), forceNew: true))
                    count++;
            }

            if (active != null && !active.IsPinned && active.Key != null)
                target.Activate(active.Key);

            System.Diagnostics.Debug.WriteLine(
                $"[TabShellRegistry] Перенесено вкладок: {count} " +
                $"({source.ShellId} → {target.ShellId}, активная: {active?.Header ?? "нет"})");

            return count;
        }

        /// <summary>
        /// Переносит вкладки из окна плеера в главное окно.
        /// Возвращает количество перенесённых вкладок.
        /// </summary>
        public static int TransferFullScreenTabsToMain() => TransferTabs(FullScreen, Main);

        /// <summary>Описание вкладки по уже открытой вкладке (для пере-хостинга в другое окно).</summary>
        private static TabContent TabContentFrom(TabEntry tab)
        {
            var content = new TabContent(
                tab.Key,
                tab.Header,
                tab.Glyph,
                entry =>
                {
                    // Пользовательское имя переносится вместе с вкладкой.
                    entry.UserHeader = tab.UserHeader;
                    TabContentFactory.RestoreInto(entry);
                })
            {
                // Вкладка переносится без содержимого: контент пересоздаётся по ключу.
                NeedsRestore = true
            };

            return content;
        }

        #endregion
    }
}

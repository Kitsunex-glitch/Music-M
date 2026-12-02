using System;

namespace VK_UI3.Views.Tabs
{
    /// <summary>
    /// Оболочка, которой сейчас принадлежит пользователь.
    /// <see cref="Main"/> — главное окно (лента вкладок в MainView),
    /// <see cref="FullScreen"/> — отдельное окно полноэкранного плеера (своя лента вкладок).
    /// </summary>
    public enum ShellKind
    {
        Main,
        FullScreen
    }

    /// <summary>
    /// Единая точка определения активной оболочки.
    /// <para>
    /// Активность определяется не «фактом открытия» окна плеера, а тем, какое окно
    /// реально находится на переднем плане. Пользователь может держать плеер открытым,
    /// переключиться на главное окно и кликать по карточкам — вкладки должны открываться
    /// там, где он работает, а не «улетать» в плеер.
    /// </para>
    /// <para>
    /// Пока окно плеера открыто, его вкладки не замораживаются, но и главное окно
    /// продолжает работать: Ctrl+клик в главном окне создаёт вкладку в главном окне.
    /// </para>
    /// </summary>
    public static class ShellState
    {
        private static ShellKind _current = ShellKind.Main;

        /// <summary>Окно полноэкранного плеера открыто (независимо от фокуса).</summary>
        private static bool _isFullScreenOpen;

        /// <summary>Текущая активная оболочка (по последнему активированному окну).</summary>
        public static ShellKind Current => _current;

        /// <summary>Пользователь сейчас в окне полноэкранного плеера.</summary>
        public static bool IsFullScreen => _current == ShellKind.FullScreen;

        /// <summary>Пользователь сейчас в главном окне.</summary>
        public static bool IsMain => _current == ShellKind.Main;

        /// <summary>
        /// Окно полноэкранного плеера существует (может быть не в фокусе).
        /// Нужно для переноса вкладок при выходе и для блокировки «утечки» вкладок.
        /// </summary>
        public static bool IsFullScreenOpen => _isFullScreenOpen;

        /// <summary>
        /// В текущей оболочке разрешено создавать новые вкладки по Ctrl.
        /// Теперь — в любом окне: главное окно больше не «замораживается»
        /// на время работы плеера, если оно активно.
        /// </summary>
        public static bool CanOpenTabs => true;

        /// <summary>Оболочка сменилась.</summary>
        public static event EventHandler<ShellKind> ShellChanged;

        /// <summary>
        /// Окно плеера открылось или закрылось (фокус при этом мог не меняться).
        /// </summary>
        public static event EventHandler FullScreenOpenChanged;

        /// <summary>Переключает активную оболочку (идемпотентно).</summary>
        public static void Set(ShellKind kind)
        {
            if (_current == kind)
                return;

            _current = kind;
            ShellChanged?.Invoke(null, kind);
        }

        /// <summary>
        /// Окно получило фокус. Вызывается из обработчика <c>Window.Activated</c>
        /// каждого окна приложения.
        /// </summary>
        public static void NotifyWindowActivated(ShellKind kind)
        {
            // Активация окна плеера подтверждает, что оно открыто.
            if (kind == ShellKind.FullScreen)
                SetFullScreenOpen(true);

            Set(kind);
        }

        /// <summary>
        /// Окно плеера открыто/закрыто. При закрытии активная оболочка возвращается
        /// в главное окно — иначе навигация продолжила бы искать несуществующее окно.
        /// </summary>
        public static void SetFullScreenOpen(bool open)
        {
            if (_isFullScreenOpen == open)
                return;

            _isFullScreenOpen = open;
            FullScreenOpenChanged?.Invoke(null, EventArgs.Empty);

            if (!open)
                Set(ShellKind.Main);
        }

        /// <summary>Возвращает оболочку в состояние «главное окно».</summary>
        public static void ResetToMain()
        {
            _isFullScreenOpen = false;
            Set(ShellKind.Main);
        }
    }
}

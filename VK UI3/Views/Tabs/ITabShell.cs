using System.Collections.Generic;

namespace VK_UI3.Views.Tabs
{
    /// <summary>
    /// Оболочка, владеющая лентой вкладок. Реализуется главным окном (<see cref="VK_UI3.Views.MainView"/>)
    /// и окном полноэкранного плеера (<see cref="VK_UI3.Views.FullScreen.FullScreenTabHost"/>),
    /// а также любыми будущими окнами с вкладками.
    /// Позволяет общим статическим хелперам навигации не знать, в каком окне открывается контент.
    /// </summary>
    public interface ITabShell
    {
        /// <summary>Тип оболочки.</summary>
        ShellKind Kind { get; }

        /// <summary>
        /// Уникальный идентификатор окна-оболочки.
        /// Нужен, чтобы в реестре могли одновременно жить несколько окон одного типа
        /// (например, два обычных окна с вкладками).
        /// </summary>
        string ShellId { get; }

        /// <summary>Реестр вкладок этой оболочки.</summary>
        TabManager Tabs { get; }

        /// <summary>Оболочка готова принимать контент (например, главное окно уже загружено).</summary>
        bool IsReady { get; }

        /// <summary>Можно ли сейчас создавать новые вкладки по Ctrl.</summary>
        bool IsTabStripEnabled { get; }

        /// <summary>
        /// Окно-оболочка сейчас активно (на переднем плане).
        /// Обновляется через <see cref="TabShellRegistry.NotifyActivated"/>.
        /// </summary>
        bool IsWindowActive { get; }

        /// <summary>
        /// Может принимать вкладки, перенесённые из другого окна.
        /// У закреплённой сцены плеера (pinned «Текст и очередь») перенос — только наружу.
        /// </summary>
        bool CanAcceptTransferredTabs { get; }

        /// <summary>Открывает контент по параметрам навигации (новая вкладка при <paramref name="forceNew"/>).</summary>
        bool OpenInTab(TabContent content, bool forceNew);

        /// <summary>Активирует вкладку с указанным ключом, если она открыта.</summary>
        bool Activate(TabKey key);

        /// <summary>Закрывает вкладку (pinned-вкладки не закрываются).</summary>
        bool Close(TabEntry entry);

        /// <summary>Вкладки, которые можно перенести в другую оболочку (без pinned).</summary>
        IEnumerable<TabEntry> GetTransferableTabs();

        /// <summary>Выводит окно на передний план.</summary>
        void BringToFront();
    }
}

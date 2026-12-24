using System;
using Microsoft.UI.Windowing;
using VK_UI3.DB;

namespace VK_UI3.Services
{
    /// <summary>
    /// Сохраняет и восстанавливает положение, размер и состояние (обычное/развёрнутое)
    /// главного окна приложения. Значения хранятся в таблице настроек.
    /// </summary>
    internal sealed class WindowPlacementService
    {
        private const string WindowXSetting = "windowX";
        private const string WindowYSetting = "windowY";
        private const string WindowWidthSetting = "windowWidth";
        private const string WindowHeightSetting = "windowHeight";
        private const string WindowMaximizedSetting = "windowMaximized";

        /// <summary>
        /// Сохраняет текущую позицию, размер и состояние окна (обычное/развёрнутое),
        /// чтобы восстановить их при следующем запуске.
        /// </summary>
        public void Save(AppWindow appWindow)
        {
            if (appWindow == null)
                return;

            // Если окно развёрнуто, запоминаем это, но координаты/размер берём из
            // нормального (restored) состояния, чтобы после восстановления окно
            // не «прилипало» к границам монитора.
            var presenter = appWindow.Presenter as OverlappedPresenter;
            bool isMaximized = presenter != null && presenter.State == OverlappedPresenterState.Maximized;

            SettingsTable.SetSetting(WindowMaximizedSetting, isMaximized ? "1" : "0");

            // В развёрнутом состоянии Position/Size возвращают границы maximized-окна,
            // поэтому координаты сохраняем только когда окно в обычном режиме.
            if (!isMaximized)
            {
                var pos = appWindow.Position;
                var size = appWindow.Size;

                SettingsTable.SetSetting(WindowXSetting, pos.X.ToString());
                SettingsTable.SetSetting(WindowYSetting, pos.Y.ToString());
                SettingsTable.SetSetting(WindowWidthSetting, size.Width.ToString());
                SettingsTable.SetSetting(WindowHeightSetting, size.Height.ToString());
            }
        }

        /// <summary>
        /// Восстанавливает сохранённые позицию, размер и состояние окна.
        /// Позиция проверяется на попадание в видимую область монитора — если
        /// монитор был отключён или разрешение изменилось, окно размещается по центру.
        /// </summary>
        public void Restore(AppWindow appWindow)
        {
            if (appWindow == null)
                return;

            try
            {
                var xSet = SettingsTable.GetSetting(WindowXSetting);
                var ySet = SettingsTable.GetSetting(WindowYSetting);
                var wSet = SettingsTable.GetSetting(WindowWidthSetting);
                var hSet = SettingsTable.GetSetting(WindowHeightSetting);
                var maxSet = SettingsTable.GetSetting(WindowMaximizedSetting);

                // Нет сохранённых данных — оставляем размер/позицию по умолчанию.
                if (xSet == null || ySet == null || wSet == null || hSet == null)
                    return;

                if (!int.TryParse(xSet.settingValue, out int x) ||
                    !int.TryParse(ySet.settingValue, out int y) ||
                    !int.TryParse(wSet.settingValue, out int width) ||
                    !int.TryParse(hSet.settingValue, out int height))
                    return;

                // Защита от некорректных значений.
                if (width <= 0 || height <= 0)
                    return;

                var rect = new Windows.Graphics.RectInt32(x, y, width, height);

                // Проверяем, что окно окажется хотя бы частично на каком-либо мониторе.
                var displayArea = DisplayArea.GetFromRect(rect, DisplayAreaFallback.None);
                if (displayArea == null)
                {
                    // Позиция вне видимой области (монитор отключён и т.п.) —
                    // размещаем окно по центру основного монитора.
                    var primary = DisplayArea.Primary;
                    if (primary != null)
                    {
                        var work = primary.WorkArea;
                        int centeredX = work.X + Math.Max(0, (work.Width - width) / 2);
                        int centeredY = work.Y + Math.Max(0, (work.Height - height) / 2);
                        rect = new Windows.Graphics.RectInt32(centeredX, centeredY, width, height);
                    }
                }

                appWindow.MoveAndResize(rect);

                // Разворачиваем окно, если оно было развёрнуто при закрытии.
                if (maxSet != null && maxSet.settingValue.Equals("1"))
                {
                    if (appWindow.Presenter is OverlappedPresenter presenter &&
                        presenter.State != OverlappedPresenterState.Maximized)
                    {
                        presenter.Maximize();
                    }
                }
            }
            catch
            {
                // Восстановление геометрии не должно ронять приложение.
            }
        }
    }
}

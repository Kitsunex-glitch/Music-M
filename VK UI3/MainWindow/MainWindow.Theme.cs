using System;
using DevWinUI;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using VK_UI3.DB;
using Windows.UI.ViewManagement;

namespace VK_UI3
{
    /// <summary>
    /// Логика фона окна (Mica/Acrylic/Transparent) и реакции на смену системной темы.
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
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
        #endregion
    }
}

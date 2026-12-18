using Microsoft.UI.Xaml.Controls;

namespace VK_UI3.Views.Settings
{
    /// <summary>
    /// Раздел настроек фона Antigravity на полноэкранном плеере.
    /// Значения хранятся в SettingsTable и читаются в FullScreenPlayerWindow
    /// при открытии окна.
    /// </summary>
    public sealed partial class AntigravitySettingsExpander : Expander
    {
        public AntigravitySettingsExpander()
        {
            this.InitializeComponent();
        }
    }
}

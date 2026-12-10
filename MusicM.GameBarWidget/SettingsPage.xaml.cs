using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace MusicM.GameBarWidget
{
    /// <summary>
    /// Системное окно настроек виджета Game Bar. Содержит чекбоксы видимости ВСЕХ
    /// элементов виджета: обложки, текста (название/исполнитель) и всех
    /// кнопок/слайдеров. Открывается кликом по системной шестерёнке в шапке Game Bar.
    /// </summary>
    public sealed partial class SettingsPage : Page
    {
        public SettingsPage()
        {
            this.InitializeComponent();

            // Синхронизируем состояние чекбоксов с сохранёнными настройками
            // при каждой загрузке страницы (окно настроек может пересоздаваться).
            this.Loaded += SettingsPage_Loaded;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            // Хост-виджет Game Bar передаётся из WidgetApp при навигации.
            // Здесь он не требуется, но сохраняем сигнатуру для единообразия.
        }

        private void SettingsPage_Loaded(object sender, RoutedEventArgs e)
        {
            SyncChecks();
        }

        /// <summary>Проставляет состояние чекбоксов из сохранённых настроек.</summary>
        private void SyncChecks()
        {
            ShowCoverCheck.IsChecked = WidgetSettings.IsVisible(WidgetButton.Cover);
            ShowTrackInfoCheck.IsChecked = WidgetSettings.IsVisible(WidgetButton.TrackInfo);
            ShowPreviousCheck.IsChecked = WidgetSettings.IsVisible(WidgetButton.Previous);
            ShowPlayPauseCheck.IsChecked = WidgetSettings.IsVisible(WidgetButton.PlayPause);
            ShowNextCheck.IsChecked = WidgetSettings.IsVisible(WidgetButton.Next);
            ShowPlaybackModeCheck.IsChecked = WidgetSettings.IsVisible(WidgetButton.PlaybackMode);
            ShowStopCheck.IsChecked = WidgetSettings.IsVisible(WidgetButton.Stop);
            ShowMuteCheck.IsChecked = WidgetSettings.IsVisible(WidgetButton.Mute);
            ShowPositionCheck.IsChecked = WidgetSettings.IsVisible(WidgetButton.PositionSlider);
            ShowVolumeCheck.IsChecked = WidgetSettings.IsVisible(WidgetButton.VolumeSlider);
        }

        /// <summary>
        /// Обработчик любого чекбокса: сохраняет видимость элемента. Идентификатор
        /// берётся из Tag. WidgetSettings.SetVisible поднимает событие Changed, на
        /// которое подписан MainPage — главный виджет применит изменение сразу.
        /// </summary>
        private void VisibilityCheck_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is CheckBox check) || !(check.Tag is string tag))
                return;

            if (!Enum.TryParse(tag, out WidgetButton button))
                return;

            WidgetSettings.SetVisible(button, check.IsChecked == true);
        }
    }
}

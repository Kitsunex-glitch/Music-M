using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VK_UI3.DB;
using VK_UI3.Services;
using Windows.Foundation;

namespace VK_UI3
{
    /// <summary>
    /// Управление кастомным заголовком окна и интерактивными областями тайтл-бара,
    /// а также разовые проверки версии/конфетти при старте окна.
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
        #region Title Bar and Regions Management
        private void AppTitleBar_Loaded(object sender, RoutedEventArgs e)
        {
            if (ExtendsContentIntoTitleBar)
            {
                MainWindow_hideDownload();
                MainWindow_hideRefresh();
                backBTNHide();
                UploadBTN.HideButton();
                UpdateTitleBarRegions();
            }
#if !DEBUG
            checkUpdate();
#endif
            checkNotifications();
            InitializeTwitchChecking();

            // Инициализация конфетти (снег тоже работает через ConfettiCannon,
            // поэтому сервис должен существовать ДО InitializeSnow).
            ConfettiService = new ConfettiService(ConfettiCanon);
            ConfettiService.Initialize();

            // Запуск снега (FireSnow) после создания сервиса.
            InitializeSnow();

            // Проверка версии и запуск приветственного конфетти при обновлении
            CheckVersionAndFireConfetti();
        }

        private void CheckVersionAndFireConfetti()
        {
            try
            {
                var assemblyVersion = Assembly.GetExecutingAssembly().GetName().Version;
                var currentVersion = $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}.{assemblyVersion.Revision}";

                var savedVersion = SettingsTable.GetSetting("appVersion");
                if (savedVersion == null || savedVersion.settingValue != currentVersion)
                {
                    SettingsTable.SetSetting("appVersion", currentVersion);

                    // Разовая миграция настроек FFMPEG на быстрые значения по умолчанию
                    // (старые дефолты буфера/флагов вызывали долгий старт воспроизведения).
                    VK_UI3.Services.FfmpegSettingsManager.ApplyPerformanceMigration();

                    // Если конфетти включено, запускаем приветственный салют
                    if (ConfettiService != null)
                    {
                        ConfettiService.FireSchoolPrideConfetti();
                    }
                }
            }
            catch
            {
                // Игнорируем ошибки при проверке версии
            }
        }

        private void AppTitleBar_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (ExtendsContentIntoTitleBar)
                UpdateTitleBarRegions();
        }

        private void UpdateTitleBarRegions()
        {
            if (AppTitleBar.XamlRoot == null)
                return;

            double scaleAdjustment = AppTitleBar.XamlRoot.RasterizationScale;
            var nonClientInputSrc = InputNonClientPointerSource.GetForWindowId(m_AppWindow.Id);
            var children = AppTitleBar.Children;
            var rects = new List<Windows.Graphics.RectInt32>();

            foreach (var child in children)
            {
                if (child is not FrameworkElement frameworkElement)
                    continue;
                if (frameworkElement.Name == "TitIcon" || frameworkElement.Name == "AppTitle")
                    continue;

                var transform = child.TransformToVisual(null);
                var bounds = transform.TransformBounds(new Rect(0, 0, frameworkElement.ActualWidth, frameworkElement.ActualHeight));

                rects.Add(new Windows.Graphics.RectInt32(
                    _X: (int)Math.Round(bounds.X * scaleAdjustment),
                    _Y: (int)Math.Round(bounds.Y * scaleAdjustment),
                    _Width: (int)Math.Round(bounds.Width * scaleAdjustment),
                    _Height: (int)Math.Round(bounds.Height * scaleAdjustment)
                ));
            }

            nonClientInputSrc.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
        }

        private void SetRegionsForCustomTitleBar()
        {
            // Specify the interactive regions of the title bar.
            if (AppTitleBar.XamlRoot == null)
                return;
            double scaleAdjustment = AppTitleBar.XamlRoot.RasterizationScale;
            var nonClientInputSrc = InputNonClientPointerSource.GetForWindowId(m_AppWindow.Id);


            // Получите все дочерние элементы StackPanel
            var children = AppTitleBar.Children;

            // Создайте список для хранения прямоугольников каждого элемента
            List<Windows.Graphics.RectInt32> rects = new List<Windows.Graphics.RectInt32>();

            foreach (var child in children)
            {
                var frameworkElement = child as FrameworkElement;
                // Пропустите TitIcon и AppTitle
                if (frameworkElement.Name == "TitIcon" || frameworkElement.Name == "AppTitle")
                    continue;

                // Получите границы каждого элемента
                var transform = child.TransformToVisual(null);
                var bounds = transform.TransformBounds(new Rect(0, 0, frameworkElement.ActualWidth, frameworkElement.ActualHeight));

                // Преобразуйте координаты DPI

                var rect = new Windows.Graphics.RectInt32(
                    _X: (int)Math.Round(bounds.X * scaleAdjustment),
                    _Y: (int)Math.Round(bounds.Y * scaleAdjustment),
                    _Width: (int)Math.Round(bounds.Width * scaleAdjustment),
                    _Height: (int)Math.Round(bounds.Height * scaleAdjustment)
                );

                // Добавьте прямоугольник в список
                rects.Add(rect);
            }

            // Установите области, которые будут прозрачными для кликов мыши
            nonClientInputSrc.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());


        }

        private void ResizeTabBar()
        {
            SetRegionsForCustomTitleBar();
        }
        #endregion
    }
}

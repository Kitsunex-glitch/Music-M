using Microsoft.Gaming.XboxGameBar;
using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace MusicM.GameBarWidget
{
    /// <summary>
    /// Точка входа UWP-виджета Xbox Game Bar.
    ///
    /// Связь с основным приложением WinUI 3 организована через Named Pipe
    /// (см. <see cref="WidgetPipeClient"/>), а НЕ через AppService. Причина:
    /// AppService-сервер обязан быть UWP-фоновым IBackgroundTask, чья активация
    /// идёт в отдельном процессе от UI-процесса Game Bar, из-за чего команды
    /// кнопок не доходили. Named Pipe позволяет держать одно постоянное
    /// соединение прямо в UI-процессе виджета.
    ///
    /// Класс назван WidgetApp (а не App), чтобы не конфликтовать с App.xaml
    /// основного приложения при возможной упаковке в общий MSIX.
    /// </summary>
    sealed partial class WidgetApp : Application
    {
        private XboxGameBarWidget _widget = null;

        /// <summary>
        /// Клиент именованного канала. Живёт в UI-процессе виджета — том же,
        /// где находятся кнопки, поэтому команды отправляются корректно.
        /// </summary>
        public static WidgetPipeClient PipeClient { get; private set; }

        /// <summary>
        /// Ссылка на активную страницу виджета (для обновления UI из потока чтения).
        /// </summary>
        public static MainPage CurrentPage { get; private set; }

        /// <summary>UI-поток виджета (доступен только после UI-активации).</summary>
        private static Windows.UI.Core.CoreDispatcher _uiDispatcher = null;

        public WidgetApp()
        {
            this.InitializeComponent();

            // Диагностика: логируем необработанные исключения виджета в LocalFolder
            // (widget-crash.log), чтобы понять причину падения при активации из Game Bar.
            this.UnhandledException += OnWidgetUnhandledException;
        }

        private void OnWidgetUnhandledException(object sender, Windows.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            WidgetLog.Crash(e.Message, e.Exception);
        }

        /// <summary>
        /// Активация окна виджета внутри Xbox Game Bar.
        ///
        /// ВАЖНО: НЕ проверяем args.Kind и схему URI вручную — официальный SDK
        /// передаёт XboxGameBarWidgetActivatedEventArgs, у которого Kind может быть
        /// Protocol, а схема не совпадать с ожидаемой строкой. Любая лишняя проверка
        /// приводит к тому, что Window.Current.Content не задаётся, и при активации
        /// окна XAML падает (пустой контент / 0xC000027B).
        /// </summary>
        protected override void OnActivated(IActivatedEventArgs args)
        {
            // Диагностика: что именно приходит при активации (в т.ч. открытии настроек).
            WidgetLog.Info($"OnActivated: kind={args.Kind}");

            if (args is XboxGameBarWidgetActivatedEventArgs widgetArgs)
            {
                // Признак окна настроек: Game Bar при клике на шестерёнку открывает
                // системное окно настроек (SettingsSupported=true в манифесте).
                bool isSettings = IsSettingsActivation(widgetArgs);

                WidgetLog.Info(
                    $"WidgetActivated: isLaunch={widgetArgs.IsLaunchActivation}, " +
                    $"isSettings={isSettings}, extId={widgetArgs.AppExtensionId}, uri={widgetArgs.Uri}");

                if (widgetArgs.IsLaunchActivation)
                {
                    // Первичная активация окна — строим UI.
                    var rootFrame = new Frame();
                    rootFrame.NavigationFailed += OnNavigationFailed;
                    Window.Current.Content = rootFrame;

                    // Привязываем Frame к хосту Game Bar (обязательно до Activate).
                    _widget = new XboxGameBarWidget(
                        widgetArgs,
                        Window.Current.CoreWindow,
                        rootFrame);

                    if (isSettings)
                    {
                        // Окно настроек: навигация на SettingsPage. Named Pipe и
                        // статусы здесь не нужны — это отдельное системное окно.
                        rootFrame.Navigate(typeof(SettingsPage), _widget);
                    }
                    else
                    {
                        // Основной виджет: навигация на MainPage.
                        rootFrame.Navigate(typeof(MainPage), _widget);

                        // Запоминаем UI-поток и страницу для безопасного обновления
                        // из потока чтения Named Pipe.
                        _uiDispatcher = Window.Current.Dispatcher;
                        CurrentPage = rootFrame.Content as MainPage;

                        // Поднимаем клиент именованного канала в этом же (UI) процессе.
                        StartPipeClient();
                    }

                    Window.Current.Activate();
                }
                else
                {
                    // Повторная активация существующего окна. Если это запрос
                    // настроек — переводим уже существующий Frame на SettingsPage,
                    // не пересоздавая хост-виджет (иначе окно остаётся пустым).
                    if (isSettings && Window.Current.Content is Frame existingFrame &&
                        !(existingFrame.Content is SettingsPage))
                    {
                        existingFrame.Navigate(typeof(SettingsPage), _widget);
                    }

                    Window.Current.Activate();
                }
            }
        }

        /// <summary>
        /// Id Settings-расширения из манифеста. Должен совпадать с Id
        /// uap3:AppExtension Type="Settings" (MusicMMiniWidgetSettingsId).
        /// </summary>
        private const string SettingsExtensionId = "MusicMMiniWidgetSettingsId";

        /// <summary>
        /// Определяет, является ли активация открытием системного окна настроек
        /// виджета. Основной признак — AppExtensionId, равный Id Settings-расширения
        /// из манифеста. Дополнительно проверяем URI со словом "settings".
        /// </summary>
        private static bool IsSettingsActivation(XboxGameBarWidgetActivatedEventArgs widgetArgs)
        {
            // Основной надёжный признак — Id расширения настроек.
            if (string.Equals(
                    widgetArgs.AppExtensionId,
                    SettingsExtensionId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Дополнительный признак — URI активации со словом "settings".
            try
            {
                var uri = widgetArgs.Uri?.ToString();
                if (!string.IsNullOrEmpty(uri) &&
                    uri.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            catch { /* URI может отсутствовать — это не ошибка */ }

            return false;
        }

        /// <summary>
        /// Создаёт и запускает клиент именованного канала, подписываясь на статусы
        /// от основного приложения. Статусы маршалятся в UI-поток виджета.
        /// </summary>
        private void StartPipeClient()
        {
            if (PipeClient != null)
                return;

            PipeClient = new WidgetPipeClient();
            PipeClient.StatusReceived += OnStatusReceivedFromApp;
            PipeClient.Start();
        }

        /// <summary>
        /// Обработка строки JSON-статуса от основного приложения. Маршалит применение
        /// в UI-поток (обновление контролов только из UI-потока).
        /// </summary>
        private void OnStatusReceivedFromApp(string json)
        {
            var dispatcher = _uiDispatcher;
            var page = CurrentPage;

            if (dispatcher == null || page == null)
                return;

            // Разбираем JSON в UI-потоке, чтобы не держать модель между потоками.
            _ = dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                try { page.ApplyStatusJson(json); }
                catch (Exception ex) { WidgetLog.Crash("ApplyStatusJson", ex); }
            });
        }

        /// <summary>Диагностика: фиксирует ошибку навигации по фрейму виджета.</summary>
        private void OnNavigationFailed(object sender, Windows.UI.Xaml.Navigation.NavigationFailedEventArgs e)
        {
            WidgetLog.Crash("NavigationFailed: " + e.SourcePageType?.FullName, e.Exception);
        }
    }
}

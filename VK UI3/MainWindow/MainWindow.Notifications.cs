using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using VK_UI3.Helpers;
using VK_UI3.Views.Notification;
using VK_UI3.Helpers;
using VK_UI3.Views.Notification;

namespace VK_UI3
{
    /// <summary>
    /// Загрузка и построение внутренних уведомлений приложения.
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
        #region Notifications
        private async void checkNotifications()
        {
            try
            {
                var not = new Helpers.NotificationsGetter();
                var notifs = await not.GetNotificationsAsync();

                foreach (var item in notifs)
                {
                    try
                    {
                        // Преобразуем кнопки из нового формата
                        var buttons = new List<ButtonNotification>();
                        if (item.Buttons != null && item.Buttons.Count > 0)
                        {
                            foreach (var btn in item.Buttons)
                            {
                                buttons.Add(CreateButtonNotification(btn));
                            }
                        }
                        // Для обратной совместимости: если есть Links, но нет Buttons
                        else if (item.Links != null && item.Links.Count > 0)
                        {
                            foreach (var link in item.Links)
                            {
                                buttons.Add(CreateButtonNotification(link));
                            }
                        }

                        // Создаем поле ввода, если есть
                        InputField inputField = null;
                        if (item.Input != null)
                        {
                            inputField = new InputField(
                                item.Input.Type,
                                item.Input.Placeholder,
                                item.Input.Required,
                                item.Input.MaxLength,
                                ""
                            );
                        }

                        // Определяем, нужно ли показывать до ответа
                        bool showUntilAnswered = item.Type == NotificationType.Survey && item.ShowUntilAnswered;

                        // Создаем уведомление
                        if (item.Type == NotificationType.Survey)
                        {
                            new Notification(
                                item.Header,
                                item.Message,
                                buttons,
                                inputField,
                                showUntilAnswered,
                                item.DismissButton,
                                item.Id
                            );
                        }
                        else
                        {
                            // Стандартное уведомление (для обратной совместимости используем старый конструктор)
                            // Но поддерживаем список кнопок
                            var notification = new Notification(item.Header, item.Message);
                            notification.Type = NotificationType.Standard;
                            notification.Buttons.AddRange(buttons);
                            if (inputField != null)
                                notification.InputField = inputField;
                            // Если есть ID, устанавливаем SurveyId (может быть полезно для отслеживания)
                            if (item.Id > 0)
                                notification.SurveyId = item.Id;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Ошибка создания уведомления: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка загрузки уведомлений: {ex.Message}");
            }
        }

        private ButtonNotification CreateButtonNotification(NotificationLink link)
        {
            // Используем новый конструктор с ActionType.Url
            return new ButtonNotification(
                link.Name,
                ButtonActionType.Url,
                link.Url,
                true // закрыть уведомление после нажатия
            );
        }

        private ButtonNotification CreateButtonNotification(NotificationButton button)
        {
            // Используем конструктор с ActionType и ActionValue
            // closeNotification = true, чтобы уведомление закрывалось после нажатия
            return new ButtonNotification(
                button.Text,
                button.Action,
                button.Value,
                true
            );
        }
        #endregion
    }
}

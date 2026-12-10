using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace VK_UI3.Views.Tabs
{
    /// <summary>
    /// Диалог переименования вкладки. Общий для главного окна и окна плеера.
    /// </summary>
    public static class TabRenameDialog
    {
        /// <summary>
        /// Показывает диалог и возвращает введённое имя (или <c>null</c> при отмене).
        /// Пустая строка — сброс к автоматическому названию.
        /// </summary>
        public static async Task<string> ShowAsync(XamlRoot xamlRoot, string currentHeader)
        {
            var box = new TextBox
            {
                Text = currentHeader ?? string.Empty,
                PlaceholderText = "Название вкладки",
                MaxLength = TabTitleResolver.MaxLength,
                SelectionStart = currentHeader?.Length ?? 0
            };

            var dialog = new ContentDialog
            {
                XamlRoot = xamlRoot,
                Title = "Переименовать вкладку",
                Content = box,
                PrimaryButtonText = "Сохранить",
                SecondaryButtonText = "Сбросить",
                CloseButtonText = "Отмена",
                DefaultButton = ContentDialogButton.Primary
            };

            var result = await dialog.ShowAsync();

            return result switch
            {
                ContentDialogResult.Primary => box.Text,
                ContentDialogResult.Secondary => string.Empty, // сброс к автоназванию
                _ => null
            };
        }

        /// <summary>
        /// Действия над вкладкой, доступные из контекстного меню (ПКМ по заголовку).
        /// Меню общее для главного окна и окна плеера; сами операции выполняет
        /// вызывающая сторона через <see cref="TabContextActions"/>.
        /// </summary>
        public sealed class TabContextActions
        {
            /// <summary>Переименовать вкладку (пустая строка — сброс к автоназванию).</summary>
            public Func<string, Task> Rename { get; set; }

            /// <summary>Закрыть эту вкладку.</summary>
            public Action Close { get; set; }

            /// <summary>Закрыть все вкладки, кроме этой.</summary>
            public Action CloseOthers { get; set; }

            /// <summary>Закрыть вкладки слева от этой.</summary>
            public Action CloseToLeft { get; set; }

            /// <summary>Закрыть вкладки справа от этой.</summary>
            public Action CloseToRight { get; set; }

            /// <summary>Закрыть все вкладки.</summary>
            public Action CloseAll { get; set; }
        }

        /// <summary>
        /// Создаёт контекстное меню вкладки (ПКМ): переименование, сброс названия и
        /// набор команд закрытия (эта / другие / справа / слева / все).
        /// Недоступные команды (нет соседних вкладок) показываются неактивными.
        /// </summary>
        public static MenuFlyout CreateContextMenu(TabEntry tab, TabContextActions actions)
        {
            var flyout = new MenuFlyout();

            var rename = new MenuFlyoutItem
            {
                Text = "Переименовать…",
                Icon = new FontIcon { Glyph = "\uE8AC" }
            };

            rename.Click += async (_, _) =>
            {
                if (actions?.Rename == null)
                    return;

                var root = tab?.Item?.XamlRoot;
                if (root == null)
                    return;

                var value = await ShowAsync(root, tab.Header);
                if (value == null)
                    return;

                await actions.Rename(value);
            };

            flyout.Items.Add(rename);

            if (tab?.IsUserRenamed == true)
            {
                var reset = new MenuFlyoutItem
                {
                    Text = "Сбросить название",
                    Icon = new FontIcon { Glyph = "\uE7A7" }
                };

                reset.Click += async (_, _) =>
                {
                    if (actions?.Rename != null)
                        await actions.Rename(string.Empty);
                };
                flyout.Items.Add(reset);
            }

            flyout.Items.Add(new MenuFlyoutSeparator());

            // Закрыть текущую вкладку.
            flyout.Items.Add(CreateCloseItem(
                "Закрыть вкладку",
                "\uE8BB",
                actions?.Close,
                enabled: tab?.IsClosable != false));

            // Закрыть все, кроме текущей.
            flyout.Items.Add(CreateCloseItem(
                "Закрыть другие",
                "\uE711",
                actions?.CloseOthers,
                enabled: tab?.IsPinned != true));

            flyout.Items.Add(new MenuFlyoutSeparator());

            // Закрыть вкладки слева от текущей.
            flyout.Items.Add(CreateCloseItem(
                "Закрыть вкладки слева",
                "\uE76B",
                actions?.CloseToLeft,
                enabled: tab?.IsPinned != true));

            // Закрыть вкладки справа от текущей.
            flyout.Items.Add(CreateCloseItem(
                "Закрыть вкладки справа",
                "\uE76C",
                actions?.CloseToRight,
                enabled: tab?.IsPinned != true));

            // Закрыть все вкладки.
            flyout.Items.Add(CreateCloseItem(
                "Закрыть все",
                "\uE8BB",
                actions?.CloseAll,
                enabled: tab?.IsPinned != true));

            return flyout;
        }

        /// <summary>
        /// Создаёт пункт меню закрытия. Если действие отсутствует или запрещено,
        /// пункт добавляется неактивным (чтобы сохранить стабильную раскладку меню).
        /// </summary>
        private static MenuFlyoutItem CreateCloseItem(
            string text,
            string glyph,
            Action handler,
            bool enabled)
        {
            var item = new MenuFlyoutItem
            {
                Text = text,
                Icon = new FontIcon { Glyph = glyph },
                IsEnabled = enabled && handler != null
            };

            if (handler != null)
                item.Click += (_, _) => handler();

            return item;
        }
    }
}

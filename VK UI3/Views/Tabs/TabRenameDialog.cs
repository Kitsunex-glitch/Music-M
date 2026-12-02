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
        /// Создаёт контекстное меню вкладки: «Переименовать…» и (если имя задано) «Сбросить название».
        /// </summary>
        public static MenuFlyout CreateContextMenu(TabEntry tab, Func<string, Task> renameHandler)
        {
            var flyout = new MenuFlyout();

            var rename = new MenuFlyoutItem
            {
                Text = "Переименовать…",
                Icon = new FontIcon { Glyph = "\uE8AC" }
            };

            rename.Click += async (_, _) =>
            {
                var root = tab?.Item?.XamlRoot;
                if (root == null)
                    return;

                var value = await ShowAsync(root, tab.Header);
                if (value == null)
                    return;

                await renameHandler(value);
            };

            flyout.Items.Add(rename);

            if (tab?.IsUserRenamed == true)
            {
                var reset = new MenuFlyoutItem
                {
                    Text = "Сбросить название",
                    Icon = new FontIcon { Glyph = "\uE7A7" }
                };

                reset.Click += async (_, _) => await renameHandler(string.Empty);
                flyout.Items.Add(reset);
            }

            return flyout;
        }
    }
}

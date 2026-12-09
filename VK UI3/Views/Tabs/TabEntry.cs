using KrotosNavigationFrame;
using Microsoft.UI.Xaml.Controls;
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace VK_UI3.Views.Tabs
{
    /// <summary>
    /// Одна вкладка приложения: свой стек навигации (<see cref="NavigateFrame"/>),
    /// ключ содержимого и элементы шапки TabView.
    /// </summary>
    public sealed class TabEntry : INotifyPropertyChanged
    {
        public TabEntry(TabKey key, string header, string glyph)
        {
            Key = key;
            _autoHeader = header;
            Glyph = glyph;
        }

        /// <summary>Ключ содержимого для дедупликации вкладок.</summary>
        public TabKey Key { get; set; }

        private string _autoHeader;

        /// <summary>
        /// Автоматический заголовок (вычисляется по открытому разделу/плейлисту).
        /// Не отображается, если пользователь переименовал вкладку вручную.
        /// </summary>
        public string AutoHeader
        {
            get => _autoHeader;
            set
            {
                if (_autoHeader == value)
                    return;

                _autoHeader = value;
                OnPropertyChanged();

                // Ручное имя имеет приоритет над автоматическим.
                if (!IsUserRenamed)
                    OnPropertyChanged(nameof(Header));
            }
        }

        private string _userHeader;

        /// <summary>Имя, заданное пользователем вручную (или <c>null</c>).</summary>
        public string UserHeader
        {
            get => _userHeader;
            set
            {
                if (_userHeader == value)
                    return;

                _userHeader = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsUserRenamed));
                OnPropertyChanged(nameof(Header));
            }
        }

        /// <summary>Вкладка переименована вручную — автоназвание её не перезаписывает.</summary>
        public bool IsUserRenamed => !string.IsNullOrWhiteSpace(_userHeader);

        /// <summary>Заголовок вкладки (отображается в ленте).</summary>
        public string Header
        {
            get => IsUserRenamed ? _userHeader : _autoHeader;
            set
            {
                // Присваивание через Header меняет автоматическое имя
                // (совместимость с существующим кодом, использующим tab.Header = ...).
                AutoHeader = value;
            }
        }

        /// <summary>Глиф иконки вкладки (Segoe Fluent Icons).</summary>
        public string Glyph { get; set; }

        /// <summary>Собственный стек навигации вкладки.</summary>
        public NavigateFrame ContentFrame { get; set; }

        /// <summary>Элемент ленты вкладок TabView.</summary>
        public TabViewItem Item { get; set; }

        /// <summary>
        /// Делегат обработчика <see cref="NavigateFrame.Navigated"/> для этой вкладки.
        /// Хранится, чтобы снять подписку при закрытии вкладки (иначе лямбда-подписка
        /// без возможности отписки удерживала бы MainView/вкладку — утечка).
        /// </summary>
        public Microsoft.UI.Xaml.Navigation.NavigatedEventHandler NavigatedHandler { get; set; }

        /// <summary>
        /// Делегат обработчика двойного клика по заголовку вкладки. Хранится для
        /// отписки при закрытии вкладки.
        /// </summary>
        public Microsoft.UI.Xaml.Input.DoubleTappedEventHandler DoubleTappedHandler { get; set; }

        /// <summary>Параметр навигации, с которым открыт корневой контент вкладки.</summary>
        public object NavigationParameter { get; set; }

        /// <summary>Можно ли закрыть вкладку пользователю (домашняя — нет).</summary>
        public bool IsClosable { get; set; } = true;

        /// <summary>
        /// Закреплённая вкладка (например, «Текст и очередь» в полноэкранном плеере):
        /// всегда первая, не закрывается и не заменяется другим содержимым.
        /// </summary>
        public bool IsPinned { get; set; }

        /// <summary>Флаг восстановления: содержимое загружается при первой активации.</summary>
        public bool NeedsRestore { get; set; }

        /// <summary>
        /// Снимает подписки, навешенные на элементы вкладки при её создании.
        /// Вызывается при закрытии вкладки, чтобы лямбда-обработчики не удерживали
        /// вкладку/MainView в памяти (утечка при частом открытии/закрытии вкладок).
        /// </summary>
        public void DetachHandlers()
        {
            try
            {
                if (ContentFrame != null && NavigatedHandler != null)
                {
                    ContentFrame.Navigated -= NavigatedHandler;
                }
                NavigatedHandler = null;

                if (Item != null && DoubleTappedHandler != null)
                {
                    Item.DoubleTapped -= DoubleTappedHandler;
                }
                DoubleTappedHandler = null;
            }
            catch { /* ignore */ }
        }

        /// <summary>Обновляет заголовок и иконку в ленте.</summary>
        public void ApplyHeader()
        {
            if (Item == null)
                return;

            var header = Header;
            var iconChanged = false;

            if (Item.Header is not string s || s != header)
            {
                Item.Header = header;
                iconChanged = true;
            }

            if (iconChanged || Item.IconSource == null)
            {
                Item.IconSource = string.IsNullOrWhiteSpace(Glyph)
                    ? null
                    : new FontIconSource { Glyph = Glyph };
            }
        }

        /// <summary>Задаёт имя, введённое пользователем (пустое — сброс к автоматическому).</summary>
        public void Rename(string userHeader)
        {
            UserHeader = string.IsNullOrWhiteSpace(userHeader) ? null : userHeader.Trim();
            ApplyHeader();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        public override string ToString() => Header;
    }
}

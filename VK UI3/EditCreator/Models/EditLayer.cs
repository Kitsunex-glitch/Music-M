using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Тип слоя эдита. Слоёв одного типа может быть сколько угодно —
    /// каждый со своими настройками и своим местом в порядке отрисовки.
    /// </summary>
    public enum EditLayerKind
    {
        /// <summary>Фон: обложка трека (или видеоклип).</summary>
        Cover,

        /// <summary>Фон Antigravity (частицы).</summary>
        Antigravity,

        /// <summary>Текст трека (BetterLyric).</summary>
        Lyrics,

        /// <summary>Снежинки / частицы.</summary>
        Snow,

        /// <summary>Брендинг: иконка и название приложения.</summary>
        Branding,

        /// <summary>Анимированный коллаж из фото и видео.</summary>
        Collage,

        /// <summary>Информация о треке: картинка трека, название и исполнитель.</summary>
        TrackInfo
    }

    /// <summary>
    /// Один слой эдита: тип, имя, включённость, прозрачность и собственный
    /// объект настроек (для каждого типа — свой класс).
    /// </summary>
    public sealed class EditLayer : INotifyPropertyChanged
    {
        private string _name = string.Empty;
        private bool _enabled = true;
        private double _opacity = 1.0;

        /// <summary>Уникальный идентификатор слоя (используется рендерером как ключ).</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>Тип слоя — определяет, что и как рисуется.</summary>
        public EditLayerKind Kind { get; set; }

        /// <summary>Пользовательское имя слоя (можно переименовать в списке).</summary>
        public string Name
        {
            get => _name;
            set
            {
                if (_name == value)
                    return;

                _name = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayName));
            }
        }

        /// <summary>Включён ли слой.</summary>
        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value)
                    return;

                _enabled = value;
                OnPropertyChanged();
            }
        }

        /// <summary>Общая прозрачность слоя (0..1).</summary>
        public double Opacity
        {
            get => _opacity;
            set
            {
                if (Math.Abs(_opacity - value) < 1e-6)
                    return;

                _opacity = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// Настройки слоя. Для <see cref="EditLayerKind.Cover"/> — <c>null</c>
        /// (используются настройки обложки проекта), для остальных — соответствующий
        /// класс настроек (SnowSettings, AntigravitySettings, ...).
        /// </summary>
        public object Settings { get; set; }

        /// <summary>Человекочитаемое название типа слоя.</summary>
        public string KindTitle => Kind switch
        {
            EditLayerKind.Cover => "Обложка",
            EditLayerKind.Antigravity => "Antigravity",
            EditLayerKind.Lyrics => "Текст",
            EditLayerKind.Snow => "Снежинки",
            EditLayerKind.Branding => "Брендинг",
            EditLayerKind.Collage => "Коллаж",
            EditLayerKind.TrackInfo => "Информация о треке",
            _ => Kind.ToString()
        };

        /// <summary>Имя для отображения в списке слоёв.</summary>
        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? KindTitle : Name;

        /// <summary>Короткая подпись типа (для списка).</summary>
        public string KindBadge => KindTitle;

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public override string ToString() => DisplayName;
    }

    /// <summary>
    /// Фабрика слоёв: создаёт слой нужного типа с «чистым» набором настроек.
    /// </summary>
    public static class EditLayerFactory
    {
        /// <summary>Все типы слоёв, которые можно добавить в эдит.</summary>
        public static IReadOnlyList<EditLayerKind> AllKinds { get; } = new[]
        {
            EditLayerKind.Cover,
            EditLayerKind.Antigravity,
            EditLayerKind.Lyrics,
            EditLayerKind.Snow,
            EditLayerKind.Branding,
            EditLayerKind.Collage,
            EditLayerKind.TrackInfo
        };

        /// <summary>Создаёт новый слой указанного типа с настройками по умолчанию.</summary>
        public static EditLayer Create(EditLayerKind kind, string name = null)
        {
            return new EditLayer
            {
                Kind = kind,
                Name = string.IsNullOrWhiteSpace(name) ? DefaultName(kind) : name,
                Enabled = true,
                Opacity = 1.0,
                Settings = CreateSettings(kind)
            };
        }

        /// <summary>Создаёт объект настроек для типа слоя.</summary>
        public static object CreateSettings(EditLayerKind kind)
        {
            return kind switch
            {
                EditLayerKind.Antigravity => new AntigravitySettings(),
                EditLayerKind.Lyrics => new LyricsSettings(),
                EditLayerKind.Snow => new SnowSettings(),
                EditLayerKind.Branding => new BrandingSettings(),
                EditLayerKind.Collage => new CollageSettings(),
                EditLayerKind.TrackInfo => new TrackInfoSettings(),
                _ => null
            };
        }

        /// <summary>Имя слоя по умолчанию.</summary>
        public static string DefaultName(EditLayerKind kind)
        {
            return kind switch
            {
                EditLayerKind.Cover => "Обложка",
                EditLayerKind.Antigravity => "Antigravity",
                EditLayerKind.Lyrics => "Текст",
                EditLayerKind.Snow => "Снежинки",
                EditLayerKind.Branding => "Брендинг",
                EditLayerKind.Collage => "Коллаж",
                EditLayerKind.TrackInfo => "Информация о треке",
                _ => kind.ToString()
            };
        }
    }
}

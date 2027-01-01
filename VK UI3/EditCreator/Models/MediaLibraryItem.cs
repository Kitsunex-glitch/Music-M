using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Файл в окне медиатеки коллажа: превью, метаданные и статус обработки.
    /// </summary>
    public sealed class MediaLibraryItem : INotifyPropertyChanged
    {
        private ImageSource _thumbnail;
        private string _statusText = string.Empty;
        private bool _isProcessing;
        private bool _inCollage;

        /// <summary>Превью уже запрошено (чтобы не грузить его повторно).</summary>
        public bool ThumbnailRequested { get; set; }

        /// <summary>Полный путь к файлу.</summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>Имя файла с расширением.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Расширение файла (с точкой).</summary>
        public string Extension { get; set; } = string.Empty;

        /// <summary>Видео ли это.</summary>
        public bool IsVideo { get; set; }

        /// <summary>Дата создания файла.</summary>
        public DateTime Created { get; set; }

        /// <summary>Размер файла в байтах.</summary>
        public long SizeBytes { get; set; }

        /// <summary>Тип файла: «Фото» или «Видео».</summary>
        public string TypeText => IsVideo ? "Видео" : "Фото";

        /// <summary>Формат файла: JPG, PNG, MP4 и т.д.</summary>
        public string FormatText => string.IsNullOrEmpty(Extension)
            ? "—"
            : Extension.TrimStart('.').ToUpperInvariant();

        /// <summary>Размер в человекочитаемом виде.</summary>
        public string SizeText => FormatSize(SizeBytes);

        /// <summary>Дата создания в коротком формате.</summary>
        public string DateText => Created.ToString("dd.MM.yyyy HH:mm");

        /// <summary>Строка с форматом, размером и датой.</summary>
        public string InfoText => $"{FormatText} · {SizeText} · {DateText}";

        /// <summary>Превью (кадр видео или сама картинка).</summary>
        public ImageSource Thumbnail
        {
            get => _thumbnail;
            set
            {
                if (ReferenceEquals(_thumbnail, value))
                    return;

                _thumbnail = value;
                OnPropertyChanged();
            }
        }

        /// <summary>Текст статуса обработки.</summary>
        public string StatusText
        {
            get => _statusText;
            set
            {
                if (_statusText == value)
                    return;

                _statusText = value;
                OnPropertyChanged();
            }
        }

        /// <summary>Файл сейчас обрабатывается.</summary>
        public bool IsProcessing
        {
            get => _isProcessing;
            set
            {
                if (_isProcessing == value)
                    return;

                _isProcessing = value;
                OnPropertyChanged();
            }
        }

        /// <summary>Файл уже добавлен в коллаж.</summary>
        public bool InCollage
        {
            get => _inCollage;
            set
            {
                if (_inCollage == value)
                    return;

                _inCollage = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024)
                return $"{bytes} Б";

            double kb = bytes / 1024.0;
            if (kb < 1024)
                return $"{kb:0} КБ";

            double mb = kb / 1024.0;
            if (mb < 1024)
                return $"{mb:0.0} МБ";

            return $"{mb / 1024.0:0.00} ГБ";
        }

        public override string ToString() => Name;
    }
}

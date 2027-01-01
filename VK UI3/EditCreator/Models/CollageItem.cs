using System.IO;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Элемент коллажа: фотография или видео, которое сервис коллажа
    /// будет показывать в кадре эдита.
    /// </summary>
    public sealed class CollageItem
    {
        /// <summary>Путь к файлу на диске.</summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>Является ли элемент видео (иначе — изображение).</summary>
        public bool IsVideo { get; set; }

        /// <summary>Отображаемое имя для списка в UI.</summary>
        public string DisplayName
        {
            get
            {
                if (string.IsNullOrEmpty(Path))
                    return IsVideo ? "Видео" : "Фото";

                var name = System.IO.Path.GetFileName(Path);
                return string.IsNullOrEmpty(name) ? Path : name;
            }
        }

        public override string ToString() => DisplayName;
    }
}

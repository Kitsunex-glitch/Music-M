using System.Collections.Generic;

namespace VK_UI3.Services.LyricsRecognition
{
    /// <summary>
    /// Описание одной модели распознавания речи (GGML-файл для whisper.cpp).
    /// </summary>
    public sealed class WhisperModelInfo
    {
        /// <summary>Стабильный идентификатор (используется в настройках и как имя файла).</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Человекочитаемое имя для UI.</summary>
        public string DisplayName { get; init; } = string.Empty;

        /// <summary>Имя файла модели на диске.</summary>
        public string FileName { get; init; } = string.Empty;

        /// <summary>Ожидаемый размер файла в байтах (для прогресса и проверки целостности).</summary>
        public long SizeBytes { get; init; }

        /// <summary>Прямая ссылка на скачивание.</summary>
        public string Url { get; init; } = string.Empty;

        /// <summary>Короткое описание: качество/скорость.</summary>
        public string Description { get; init; } = string.Empty;

        /// <summary>Рекомендуемая модель (выбирается по умолчанию).</summary>
        public bool Recommended { get; init; }

        /// <summary>Размер в мегабайтах (для отображения).</summary>
        public double SizeMegabytes => SizeBytes / 1024.0 / 1024.0;
    }

    /// <summary>
    /// Каталог доступных моделей Whisper. Файлы берутся из официального
    /// репозитория whisper.cpp на HuggingFace (те же, что использует whisper.cpp).
    /// </summary>
    public static class WhisperModelCatalog
    {
        private const string BaseUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

        /// <summary>Модель по умолчанию, если пользователь ничего не выбирал.</summary>
        public const string DefaultModelId = "small";

        public static IReadOnlyList<WhisperModelInfo> Models { get; } = new List<WhisperModelInfo>
        {
            new WhisperModelInfo
            {
                Id = "tiny",
                DisplayName = "Tiny (быстрая)",
                FileName = "ggml-tiny.bin",
                SizeBytes = 77_691_713,
                Url = BaseUrl + "ggml-tiny.bin",
                Description = "Самая быстрая, но заметно ошибается на музыке. Для черновика."
            },
            new WhisperModelInfo
            {
                Id = "base",
                DisplayName = "Base (быстрая)",
                FileName = "ggml-base.bin",
                SizeBytes = 147_951_465,
                Url = BaseUrl + "ggml-base.bin",
                Description = "Компромисс скорости и качества для слабых ПК."
            },
            new WhisperModelInfo
            {
                Id = "small",
                DisplayName = "Small (рекомендуется)",
                FileName = "ggml-small.bin",
                SizeBytes = 487_601_967,
                Url = BaseUrl + "ggml-small.bin",
                Description = "Хорошее качество и приемлемая скорость. Оптимальный выбор.",
                Recommended = true
            },
            new WhisperModelInfo
            {
                Id = "medium",
                DisplayName = "Medium (качественная)",
                FileName = "ggml-medium.bin",
                SizeBytes = 1_533_774_781,
                Url = BaseUrl + "ggml-medium.bin",
                Description = "Заметно точнее на сложных треках, требует больше времени и памяти."
            },
            new WhisperModelInfo
            {
                Id = "large-v3-turbo-q5_0",
                DisplayName = "Large v3 Turbo (квант. Q5)",
                FileName = "ggml-large-v3-turbo-q5_0.bin",
                SizeBytes = 574_000_000,
                Url = BaseUrl + "ggml-large-v3-turbo-q5_0.bin",
                Description = "Почти качество Large при скорости Small. Лучший баланс для музыки."
            },
            new WhisperModelInfo
            {
                Id = "large-v3-turbo",
                DisplayName = "Large v3 Turbo (полная)",
                FileName = "ggml-large-v3-turbo.bin",
                SizeBytes = 1_624_555_275,
                Url = BaseUrl + "ggml-large-v3-turbo.bin",
                Description = "Максимальное качество распознавания. Нужно много RAM и времени."
            }
        };

        public static WhisperModelInfo Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return null;

            foreach (var model in Models)
            {
                if (string.Equals(model.Id, id, System.StringComparison.OrdinalIgnoreCase))
                    return model;
            }

            return null;
        }
    }
}

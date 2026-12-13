using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;

namespace VK_UI3.Models
{
    /// <summary>
    /// Тип значения настройки FFMPEG. Определяет, как значение валидируется
    /// и какое значение считается значением по умолчанию.
    /// </summary>
    public enum FfmpegSettingType
    {
        /// <summary>Логический флаг: принимает только "0" или "1".</summary>
        Bool,

        /// <summary>Целое неотрицательное число (байты, микросекунды и т.п.).</summary>
        Int,

        /// <summary>Произвольная строка (список флагов, regex, путь и т.п.).</summary>
        String,

        /// <summary>Необязательная строка: пустое значение допустимо (например, прокси).</summary>
        OptionalString
    }

    /// <summary>
    /// Описание стандартной (встроенной) настройки FFMPEG: тип, значение по умолчанию,
    /// описание и категория. Единый источник истины для всего раздела настроек.
    /// </summary>
    public sealed class FfmpegSettingDefinition
    {
        public string Key { get; }
        public FfmpegSettingType Type { get; }
        public string DefaultValue { get; }
        public string Description { get; }
        public string Category { get; }

        public FfmpegSettingDefinition(
            string key,
            FfmpegSettingType type,
            string defaultValue,
            string description,
            string category)
        {
            Key = key;
            Type = type;
            DefaultValue = defaultValue;
            Description = description;
            Category = category;
        }
    }

    public class FfmpegSettingItem : INotifyPropertyChanged
    {
        private string _key;
        private string _value;
        private string _description;
        private string _category;
        private bool _isCustom;

        private FfmpegSettingType _type = FfmpegSettingType.String;

        /// <summary>
        /// Тип значения настройки. Для стандартных настроек берется из
        /// <see cref="Registry"/>, для пользовательских — <see cref="FfmpegSettingType.String"/>.
        /// </summary>
        public FfmpegSettingType Type
        {
            get => _type;
            set
            {
                if (_type != value)
                {
                    _type = value;
                    OnPropertyChanged(nameof(Type));
                    OnPropertyChanged(nameof(TypeDisplayName));
                }
            }
        }

        /// <summary>
        /// Человекочитаемое название типа значения для отображения в UI.
        /// </summary>
        public string TypeDisplayName => GetTypeDisplayName(Type);

        /// <summary>
        /// Единый реестр всех стандартных настроек FFMPEG.
        /// Ключ — имя настройки, значение — ее полное описание (тип, дефолт, категория).
        /// </summary>
        public static readonly IReadOnlyDictionary<string, FfmpegSettingDefinition> Registry =
            new Dictionary<string, FfmpegSettingDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                // ---- Сеть ----
                ["http_persistent"] = new FfmpegSettingDefinition(
                    "http_persistent", FfmpegSettingType.Bool, "0",
                    "Использовать постоянные HTTP-соединения (1 — включено, 0 — выключено)",
                    "Сеть"),

                ["reconnect"] = new FfmpegSettingDefinition(
                    "reconnect", FfmpegSettingType.Bool, "1",
                    "Автоматически переподключаться при разрыве соединения (1 — включено, 0 — выключено)",
                    "Сеть"),

                ["reconnect_at_eof"] = new FfmpegSettingDefinition(
                    "reconnect_at_eof", FfmpegSettingType.Bool, "1",
                    "Переподключаться при достижении конца файла (1 — включено, 0 — выключено)",
                    "Сеть"),

                ["reconnect_streamed"] = new FfmpegSettingDefinition(
                    "reconnect_streamed", FfmpegSettingType.Bool, "1",
                    "Переподключаться для потокового контента (1 — включено, 0 — выключено)",
                    "Сеть"),

                ["reconnect_on_network_error"] = new FfmpegSettingDefinition(
                    "reconnect_on_network_error", FfmpegSettingType.Bool, "1",
                    "Переподключаться при сетевых ошибках (1 — включено, 0 — выключено)",
                    "Сеть"),

                ["reconnect_delay_max"] = new FfmpegSettingDefinition(
                    "reconnect_delay_max", FfmpegSettingType.Int, "5",
                    "Максимальная задержка переподключения в секундах (0–60)",
                    "Сеть"),

                ["reconnect_on_http_error"] = new FfmpegSettingDefinition(
                    "reconnect_on_http_error", FfmpegSettingType.String, "4xx,5xx",
                    "Переподключаться при HTTP-ошибках (список кодов, например: '4xx,5xx')",
                    "Сеть"),

                ["tcp_nodelay"] = new FfmpegSettingDefinition(
                    "tcp_nodelay", FfmpegSettingType.Bool, "1",
                    "Отключить алгоритм Nagle для TCP (1 — включено, 0 — выключено)",
                    "Сеть"),

                ["stimeout"] = new FfmpegSettingDefinition(
                    "stimeout", FfmpegSettingType.Int, "10000000",
                    "Таймаут сокета в микросекундах",
                    "Сеть"),

                ["timeout"] = new FfmpegSettingDefinition(
                    "timeout", FfmpegSettingType.Int, "10000000",
                    "Таймаут операции ввода-вывода в микросекундах",
                    "Сеть"),

                ["rw_timeout"] = new FfmpegSettingDefinition(
                    "rw_timeout", FfmpegSettingType.Int, "10000000",
                    "Таймаут чтения/записи в микросекундах",
                    "Сеть"),

                ["http_proxy"] = new FfmpegSettingDefinition(
                    "http_proxy", FfmpegSettingType.OptionalString, "",
                    "HTTP-прокси (например: 'http://host:port'). Оставьте пустым, чтобы не использовать прокси",
                    "Сеть"),

                ["user_agent"] = new FfmpegSettingDefinition(
                    "user_agent", FfmpegSettingType.String, "MusicM Player",
                    "User-Agent для HTTP-запросов",
                    "Сеть"),

                // ---- Буфер ----
                // ВАЖНО: probesize/analyzeduration определяют, сколько данных FFmpeg
                // выкачает и проанализирует ПЕРЕД выдачей первого кадра. Для сетевого
                // стрима большие значения (512 КБ / 0.5 с) давали ощутимую задержку
                // старта («долгое кеширование»). Уменьшены до безопасного минимума.
                ["buffer_size"] = new FfmpegSettingDefinition(
                    "buffer_size", FfmpegSettingType.Int, "262144",
                    "Размер буфера чтения в байтах",
                    "Буфер"),

                ["max_buffer_size"] = new FfmpegSettingDefinition(
                    "max_buffer_size", FfmpegSettingType.Int, "1048576",
                    "Максимальный размер буфера в байтах",
                    "Буфер"),

                ["probesize"] = new FfmpegSettingDefinition(
                    "probesize", FfmpegSettingType.Int, "32768",
                    "Размер данных для анализа формата в байтах",
                    "Буфер"),

                ["analyzeduration"] = new FfmpegSettingDefinition(
                    "analyzeduration", FfmpegSettingType.Int, "0",
                    "Длительность анализа формата в микросекундах",
                    "Буфер"),

                ["max_delay"] = new FfmpegSettingDefinition(
                    "max_delay", FfmpegSettingType.Int, "500000",
                    "Максимальная задержка буфера в микросекундах",
                    "Буфер"),

                // ---- Дополнительно ----
                // avioflags=direct ОТКЛЮЧАЕТ буферизацию ввода-вывода и на сетевом
                // стриме приводит к множеству мелких медленных чтений — старт
                // замедляется. По умолчанию оставляем пустым (буферизация включена).
                ["avioflags"] = new FfmpegSettingDefinition(
                    "avioflags", FfmpegSettingType.OptionalString, "",
                    "Флаги уровня ввода-вывода (например: 'direct'). Пусто — без флагов",
                    "Дополнительно"),

                ["multiple_requests"] = new FfmpegSettingDefinition(
                    "multiple_requests", FfmpegSettingType.Bool, "1",
                    "Разрешить несколько HTTP-запросов для одного соединения (1 — включено, 0 — выключено)",
                    "Дополнительно"),

                // +nobuffer убирает буферизацию и на сети вредит (частые запросы),
                // поэтому оставлен только +fastseek — быстрый старт перемотки.
                ["fflags"] = new FfmpegSettingDefinition(
                    "fflags", FfmpegSettingType.String, "+fastseek",
                    "Флаги демуксера (например: 'nobuffer+fastseek+flush_packets')",
                    "Дополнительно"),
            };

        public string Key
        {
            get => _key;
            set
            {
                if (_key != value)
                {
                    _key = value;
                    OnPropertyChanged(nameof(Key));
                }
            }
        }

        public string Value
        {
            get => _value;
            set
            {
                if (_value != value)
                {
                    _value = value;
                    OnPropertyChanged(nameof(Value));
                    OnPropertyChanged(nameof(DisplayValue));
                }
            }
        }

        public string DisplayValue => string.IsNullOrEmpty(Value) ? "(не задано)" : Value;

        public string Description
        {
            get => _description;
            set
            {
                if (_description != value)
                {
                    _description = value;
                    OnPropertyChanged(nameof(Description));
                }
            }
        }

        public string Category
        {
            get => _category;
            set
            {
                if (_category != value)
                {
                    _category = value;
                    OnPropertyChanged(nameof(Category));
                }
            }
        }

        public bool IsCustom
        {
            get => _isCustom;
            set
            {
                if (_isCustom != value)
                {
                    _isCustom = value;
                    OnPropertyChanged(nameof(IsCustom));
                }
            }
        }

        public FfmpegSettingItem() { }

        public FfmpegSettingItem(string key, string value, string description = "", string category = "Общие", bool isCustom = false)
        {
            Key = key;
            Value = value;
            Description = description;
            Category = category;
            IsCustom = isCustom;
            Type = GetTypeForKey(key, isCustom);
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public override string ToString()
        {
            return $"{Key}={Value}";
        }

        /// <summary>
        /// Определяет тип настройки по ключу. Стандартные настройки берут тип из
        /// <see cref="Registry"/>, все пользовательские — строковый тип.
        /// </summary>
        public static FfmpegSettingType GetTypeForKey(string key, bool isCustom = false)
        {
            if (!isCustom && key != null && Registry.TryGetValue(key, out var definition))
                return definition.Type;

            return FfmpegSettingType.String;
        }

        /// <summary>
        /// Валидация значения с учетом типа настройки.
        /// </summary>
        public bool Validate()
        {
            if (string.IsNullOrWhiteSpace(Key))
                return false;

            return ValidateValue(Type, Value);
        }

        /// <summary>
        /// Проверяет значение в соответствии с типом настройки.
        /// </summary>
        public static bool ValidateValue(FfmpegSettingType type, string value)
        {
            switch (type)
            {
                case FfmpegSettingType.Bool:
                    return value == "0" || value == "1";

                case FfmpegSettingType.Int:
                    return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)
                           && number >= 0;

                case FfmpegSettingType.OptionalString:
                    // Пустое значение допустимо; при наличии — ограничиваем длину.
                    return value == null || value.Length <= 1000;

                case FfmpegSettingType.String:
                default:
                    return !string.IsNullOrWhiteSpace(value) && value.Length <= 1000;
            }
        }

        /// <summary>
        /// Возвращает человекочитаемое название типа настройки.
        /// </summary>
        public static string GetTypeDisplayName(FfmpegSettingType type)
        {
            return type switch
            {
                FfmpegSettingType.Bool => "Флаг (0/1)",
                FfmpegSettingType.Int => "Целое число",
                FfmpegSettingType.OptionalString => "Строка (необязательно)",
                _ => "Строка"
            };
        }

        public static string GetDefaultDescription(string key)
        {
            return Registry.TryGetValue(key, out var definition)
                ? definition.Description
                : "Пользовательская настройка FFMPEG";
        }

        public static string GetDefaultCategory(string key)
        {
            return Registry.TryGetValue(key, out var definition)
                ? definition.Category
                : "Пользовательские";
        }

        public static string GetDefaultValue(string key)
        {
            return Registry.TryGetValue(key, out var definition)
                ? definition.DefaultValue
                : string.Empty;
        }
    }
}

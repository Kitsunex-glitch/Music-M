using System;
using Windows.UI;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Настройки снежинок в эдите. Повторяют настройки снега из приложения
    /// (snowflakesCount, snowflakesLifetime, snowflakesOpacity и т.д.).
    /// </summary>
    public sealed class SnowSettings
    {
        /// <summary>Включить снежинки в эдите.</summary>
        public bool Enabled { get; set; } = false;

        /// <summary>Общий масштаб снежинок (множитель размера частиц).</summary>
        public double SnowScale { get; set; } = 1.0;

        /// <summary>Количество снежинок (интенсивность эмиссии).</summary>
        public int Count { get; set; } = 100;

        /// <summary>Время жизни частицы в «тиках» движка.</summary>
        public int Lifetime { get; set; } = 900;

        /// <summary>Переменчивый ветер.</summary>
        public bool WindVariable { get; set; } = false;

        /// <summary>Прозрачность снежинок (0..100%).</summary>
        public int Opacity { get; set; } = 50;

        /// <summary>Разноцветные снежинки (радуга).</summary>
        public bool UseRainbowColors { get; set; } = false;

        /// <summary>Однотонный цвет снежинок.</summary>
        public Color Color { get; set; } = Color.FromArgb(255, 255, 255, 255);

        /// <summary>Пресет палитры (например, «Зима», «Сакура»).</summary>
        public string ColorPreset { get; set; } = string.Empty;

        /// <summary>Формы частиц: "circle", "square", "star", "snowflake" и т.д.</summary>
        public string[] Shapes { get; set; } = new[] { "circle" };
    }
}

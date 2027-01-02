using System;
using System.Collections.Generic;
using System.Reflection;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>
    /// Именованный режим (пресет) коллажа: набор настроек физики и оформления.
    /// </summary>
    public sealed class CollagePreset
    {
        public string Name { get; init; } = string.Empty;

        public string Description { get; init; } = string.Empty;

        public CollageSettings Settings { get; init; } = new();

        public override string ToString() => Name;
    }

    /// <summary>
    /// Готовые режимы коллажа — чтобы не крутить десяток слайдеров вручную.
    /// </summary>
    public static class CollagePresets
    {
        public static IReadOnlyList<CollagePreset> All { get; } = new[]
        {
            // ---- Физика ----

            new CollagePreset
            {
                Name = "Гравитация",
                Description = "Карточки падают сверху и отскакивают — классика.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Gravity,
                    EnterStyle = CollageEnterStyle.Drop,
                    Gravity = 1.0,
                    Bounciness = 0.45,
                    RotationAmount = 0.35,
                    CardScale = 0.72,
                    CornerRadius = 28,
                    BorderWidth = 6,
                    ShadowBlur = 24,
                    PulseAmount = 0.08,
                    MaxConcurrent = 1,
                    ShowBorder = true,
                }
            },
            new CollagePreset
            {
                Name = "Лунная",
                Description = "Медленное падение и высокие отскоки — как на Луне.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Gravity,
                    EnterStyle = CollageEnterStyle.Drop,
                    Gravity = 0.35,
                    Bounciness = 0.72,
                    RotationAmount = 0.5,
                    CardScale = 0.7,
                    CornerRadius = 32,
                    BorderWidth = 5,
                    ShadowBlur = 30,
                    PulseAmount = 0.1,
                    MaxConcurrent = 1,
                    ShowBorder = true,
                }
            },
            new CollagePreset
            {
                Name = "Тяжёлая",
                Description = "Карточки резко падают и почти не отскакивают.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Gravity,
                    EnterStyle = CollageEnterStyle.Drop,
                    Gravity = 2.2,
                    Bounciness = 0.22,
                    RotationAmount = 0.2,
                    CardScale = 0.78,
                    CornerRadius = 20,
                    BorderWidth = 8,
                    ShadowBlur = 18,
                    PulseAmount = 0.06,
                    MaxConcurrent = 1,
                    ShowBorder = true,
                }
            },
            new CollagePreset
            {
                Name = "Пружина",
                Description = "Карточки выпрыгивают из центра с пружинным отскоком.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Gravity,
                    EnterStyle = CollageEnterStyle.Pop,
                    Gravity = 1.0,
                    Bounciness = 0.6,
                    RotationAmount = 0.3,
                    CardScale = 0.68,
                    CornerRadius = 40,
                    BorderWidth = 6,
                    ShadowBlur = 26,
                    PulseAmount = 0.12,
                    MaxConcurrent = 1,
                    ShowBorder = true,
                }
            },
            new CollagePreset
            {
                Name = "Слайд-шоу",
                Description = "Карточки влетают сбоку с лёгким вращением.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Gravity,
                    EnterStyle = CollageEnterStyle.Slide,
                    Gravity = 1.0,
                    Bounciness = 0.3,
                    RotationAmount = 0.25,
                    CardScale = 0.8,
                    CornerRadius = 24,
                    BorderWidth = 4,
                    ShadowBlur = 20,
                    PulseAmount = 0.07,
                    MaxConcurrent = 1,
                    ShowBorder = true,
                }
            },
            new CollagePreset
            {
                Name = "Хаос",
                Description = "Несколько карточек сразу, сильные отскоки и вращение.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Gravity,
                    EnterStyle = CollageEnterStyle.Random,
                    Gravity = 1.4,
                    Bounciness = 0.75,
                    RotationAmount = 0.85,
                    CardScale = 0.55,
                    CornerRadius = 18,
                    BorderWidth = 5,
                    ShadowBlur = 22,
                    PulseAmount = 0.15,
                    MaxConcurrent = 3,
                    ShowBorder = true,
                }
            },

            // ---- Визуальные стили ----

            new CollagePreset
            {
                Name = "Polaroid",
                Description = "Белая рамка с широким низом, проявление снимка и вспышка.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Polaroid,
                    EnterStyle = CollageEnterStyle.Drop,
                    Gravity = 1.0,
                    Bounciness = 0.35,
                    RotationAmount = 0.5,
                    CardScale = 0.62,
                    CornerRadius = 6,
                    BorderWidth = 0,
                    ShadowBlur = 28,
                    PulseAmount = 0.05,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "3D-переворот",
                Description = "Карточки разворачиваются в 3D из рубашки к картинке.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Gravity,
                    EnterStyle = CollageEnterStyle.Flip3D,
                    Gravity = 1.0,
                    Bounciness = 0.3,
                    RotationAmount = 0.15,
                    CardScale = 0.72,
                    CornerRadius = 24,
                    BorderWidth = 5,
                    ShadowBlur = 26,
                    PulseAmount = 0.08,
                    MaxConcurrent = 1,
                    ShowBorder = true,
                    Tilt3D = 0.35,
                    Tilt3DSpeed = 0.5,
                }
            },
            new CollagePreset
            {
                Name = "Глянцевый Polaroid",
                Description = "Белая глянцевая рамка, диагональный блик и отражение.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.GlossyPolaroid,
                    EnterStyle = CollageEnterStyle.Drop,
                    Gravity = 1.0,
                    Bounciness = 0.4,
                    RotationAmount = 0.45,
                    CardScale = 0.62,
                    CornerRadius = 8,
                    BorderWidth = 0,
                    ShadowBlur = 30,
                    PulseAmount = 0.06,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Киноплёнка 8mm",
                Description = "Тёплый грейд, зерно, царапины, дрожание и перфорация.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Vintage8mm,
                    EnterStyle = CollageEnterStyle.Drop,
                    Gravity = 1.0,
                    Bounciness = 0.3,
                    RotationAmount = 0.2,
                    CardScale = 0.7,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 20,
                    PulseAmount = 0.06,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Контактный лист",
                Description = "Тёмный фон, полоски негатива и маркерная обводка.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.ContactSheet,
                    EnterStyle = CollageEnterStyle.Slide,
                    Gravity = 1.0,
                    Bounciness = 0.25,
                    RotationAmount = 0.15,
                    CardScale = 0.66,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 18,
                    PulseAmount = 0.05,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "VHS / камкордер",
                Description = "Помехи, цветовые ореолы и штамп PLAY с датой.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Vhs,
                    EnterStyle = CollageEnterStyle.Pop,
                    Gravity = 1.0,
                    Bounciness = 0.4,
                    RotationAmount = 0.1,
                    CardScale = 0.78,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 0,
                    PulseAmount = 0.1,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Скрапбукинг",
                Description = "Бумага, скотч и покадровая stop-motion анимация.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Scrapbook,
                    EnterStyle = CollageEnterStyle.Drop,
                    Gravity = 1.0,
                    Bounciness = 0.3,
                    RotationAmount = 0.6,
                    CardScale = 0.6,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 22,
                    PulseAmount = 0.05,
                    MaxConcurrent = 2,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Видоискатель",
                Description = "Сетка третей, рамка фокуса, REC и показатели съёмки.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Viewfinder,
                    EnterStyle = CollageEnterStyle.Pop,
                    Gravity = 1.0,
                    Bounciness = 0.35,
                    RotationAmount = 0.05,
                    CardScale = 0.8,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 0,
                    PulseAmount = 0.08,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Фотобудка",
                Description = "Вертикальная полоска из трёх кадров со вспышкой.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.PhotoBooth,
                    EnterStyle = CollageEnterStyle.Drop,
                    Gravity = 1.0,
                    Bounciness = 0.3,
                    RotationAmount = 0.2,
                    CardScale = 0.5,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 24,
                    PulseAmount = 0.05,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Слайд-проектор",
                Description = "Квадратные рамки, виньетка и тёплое свечение лампы.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.SlideProjector,
                    EnterStyle = CollageEnterStyle.Slide,
                    Gravity = 1.0,
                    Bounciness = 0.2,
                    RotationAmount = 0.1,
                    CardScale = 0.7,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 20,
                    PulseAmount = 0.06,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Стол проявки",
                Description = "Светящийся белый стол, слайды и блик лупы.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.LightTable,
                    EnterStyle = CollageEnterStyle.Pop,
                    Gravity = 1.0,
                    Bounciness = 0.3,
                    RotationAmount = 0.25,
                    CardScale = 0.66,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 0,
                    PulseAmount = 0.07,
                    MaxConcurrent = 2,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Зин / вырезка",
                Description = "Растр, газетная бумага и крупные вырезанные буквы.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Zine,
                    EnterStyle = CollageEnterStyle.Drop,
                    Gravity = 1.0,
                    Bounciness = 0.5,
                    RotationAmount = 0.7,
                    CardScale = 0.62,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 18,
                    PulseAmount = 0.1,
                    MaxConcurrent = 2,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Ретро-компьютер",
                Description = "Серые окна, заголовок и кнопка закрытия — как в 98-м.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.RetroDesktop,
                    EnterStyle = CollageEnterStyle.Pop,
                    Gravity = 1.0,
                    Bounciness = 0.3,
                    RotationAmount = 0.05,
                    CardScale = 0.72,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 16,
                    PulseAmount = 0.06,
                    MaxConcurrent = 2,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Винил",
                Description = "Конверт и пластинка, которая крутится в такт музыке.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Vinyl,
                    EnterStyle = CollageEnterStyle.Slide,
                    Gravity = 1.0,
                    Bounciness = 0.25,
                    RotationAmount = 0.15,
                    CardScale = 0.66,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 26,
                    PulseAmount = 0.1,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Открытка",
                Description = "Марка, штемпель и рукописная подпись на полях.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Postcard,
                    EnterStyle = CollageEnterStyle.Drop,
                    Gravity = 1.0,
                    Bounciness = 0.4,
                    RotationAmount = 0.5,
                    CardScale = 0.66,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 24,
                    PulseAmount = 0.05,
                    MaxConcurrent = 2,
                    ShowBorder = false,
                }
            },

            // ---- Новые стили ----

            new CollagePreset
            {
                Name = "Доска расследования",
                Description = "Стена со всеми снимками: камера едет по красной нити от фото к фото.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.InvestigationBoard,
                    EnterStyle = CollageEnterStyle.Board,
                    Gravity = 1.0,
                    Bounciness = 0.3,
                    RotationAmount = 0.6,
                    CardScale = 0.62,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 22,
                    PulseAmount = 0.04,
                    MaxConcurrent = 2,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Неоновая вывеска",
                Description = "Тёмный фон и светящаяся трубка, пульсирующая в такт музыке.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.NeonSign,
                    EnterStyle = CollageEnterStyle.Pop,
                    Gravity = 1.0,
                    Bounciness = 0.35,
                    RotationAmount = 0.2,
                    CardScale = 0.68,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 30,
                    PulseAmount = 0.14,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Голограмма",
                Description = "Синий монохром, скан-линии и бегущая полоса развёртки.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Hologram,
                    EnterStyle = CollageEnterStyle.Zoom,
                    Gravity = 1.0,
                    Bounciness = 0.2,
                    RotationAmount = 0.1,
                    CardScale = 0.7,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 18,
                    PulseAmount = 0.1,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Комикс",
                Description = "Жирная обводка, жёлтая подложка и лучи-«бах».",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.ComicPanel,
                    EnterStyle = CollageEnterStyle.Pop,
                    Gravity = 1.0,
                    Bounciness = 0.55,
                    RotationAmount = 0.7,
                    CardScale = 0.66,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 16,
                    PulseAmount = 0.12,
                    MaxConcurrent = 2,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Чертёж",
                Description = "Синяя калька, белая сетка и размерные линии.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Blueprint,
                    EnterStyle = CollageEnterStyle.Slide,
                    Gravity = 1.0,
                    Bounciness = 0.25,
                    RotationAmount = 0.15,
                    CardScale = 0.64,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 20,
                    PulseAmount = 0.05,
                    MaxConcurrent = 1,
                    ShowBorder = false,
                }
            },
            new CollagePreset
            {
                Name = "Стикер",
                Description = "Белая обводка по контуру и отклеившийся уголок.",
                Settings = new CollageSettings
                {
                    Style = CollageStyle.Sticker,
                    EnterStyle = CollageEnterStyle.Pop,
                    Gravity = 1.0,
                    Bounciness = 0.5,
                    RotationAmount = 0.55,
                    CardScale = 0.68,
                    CornerRadius = 0,
                    BorderWidth = 0,
                    ShadowBlur = 20,
                    PulseAmount = 0.08,
                    MaxConcurrent = 2,
                    ShowBorder = false,
                }
            },
        };

        /// <summary>Копирует настройки пресета в целевой объект (не трогая Enabled).</summary>
        public static void Apply(CollagePreset preset, CollageSettings target)
        {
            if (preset?.Settings == null || target == null)
                return;

            foreach (var prop in typeof(CollageSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead || !prop.CanWrite)
                    continue;

                // Включённость коллажа — пользовательский выбор, пресет её не меняет.
                if (prop.Name == nameof(CollageSettings.Enabled))
                    continue;

                prop.SetValue(target, prop.GetValue(preset.Settings));
            }
        }
    }
}

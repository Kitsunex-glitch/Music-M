using System.Collections.Generic;

namespace VK_UI3.EditCreator.Models
{
    /// <summary>Тип сцены эдита.</summary>
    public enum EditSceneType
    {
        /// <summary>Обложка трека (с эффектами).</summary>
        Cover,

        /// <summary>Текст трека поверх фона.</summary>
        Lyrics,

        /// <summary>Пользовательский видеоклип.</summary>
        Video
    }

    /// <summary>Одна сцена (отрезок) эдита.</summary>
    public sealed class EditScene
    {
        public EditSceneType Type { get; set; }

        /// <summary>Начало сцены относительно начала выбранного фрагмента (секунды).</summary>
        public double StartSeconds { get; set; }

        /// <summary>Длительность сцены (секунды).</summary>
        public double DurationSeconds { get; set; }

        public double EndSeconds => StartSeconds + DurationSeconds;

        /// <summary>Путь к видео (для <see cref="EditSceneType.Video"/>).</summary>
        public string VideoPath { get; set; }

        /// <summary>С какого момента внутри клипа начинать (секунды).</summary>
        public double VideoSourceStartSeconds { get; set; }

        /// <summary>Средняя энергия (амплитуда) сцены 0..1 — управляет силой эффектов.</summary>
        public float Energy { get; set; }

        /// <summary>Индекс строки текста, активной на начало сцены (для справки).</summary>
        public int LyricLineIndex { get; set; } = -1;
    }

    /// <summary>План эдита: последовательность сцен.</summary>
    public sealed class EditPlan
    {
        public List<EditScene> Scenes { get; } = new();

        public double DurationSeconds { get; set; }

        /// <summary>Возвращает сцену, активную в момент <paramref name="t"/> (секунды от начала фрагмента).</summary>
        public EditScene SceneAt(double t)
        {
            if (Scenes.Count == 0)
                return null;

            for (int i = 0; i < Scenes.Count; i++)
            {
                var s = Scenes[i];
                if (t >= s.StartSeconds && t < s.EndSeconds)
                    return s;
            }

            return t < Scenes[0].StartSeconds ? Scenes[0] : Scenes[Scenes.Count - 1];
        }
    }
}

using System;
using System.Collections.Generic;
using VK_UI3.EditCreator.Models;

namespace VK_UI3.EditCreator.Services
{
    /// <summary>Настройки авто-планировщика.</summary>
    public sealed class AutoEditOptions
    {
        /// <summary>Минимальная длительность сцены (секунды).</summary>
        public double MinSceneSeconds { get; set; } = 1.2;

        /// <summary>Максимальная длительность сцены (секунды).</summary>
        public double MaxSceneSeconds { get; set; } = 5.0;

        /// <summary>Использовать текст трека.</summary>
        public bool UseLyrics { get; set; } = true;

        /// <summary>Использовать добавленные видео.</summary>
        public bool UseVideos { get; set; } = true;

        /// <summary>Начинать с обложки.</summary>
        public bool StartWithCover { get; set; } = true;
    }

    /// <summary>
    /// Авто-создатель эдитов: нарезает фрагмент на сцены по битам/амплитудам
    /// и распределяет между ними обложку, текст и пользовательские видео.
    /// </summary>
    public static class AutoEditPlanner
    {
        public static EditPlan Plan(EditProject project, AudioEnvelope envelope, AutoEditOptions options = null)
        {
            options ??= new AutoEditOptions();

            var plan = new EditPlan { DurationSeconds = project.DurationSeconds };
            if (project.DurationSeconds <= 0.05)
                return plan;

            var cuts = BuildCutPoints(project.DurationSeconds, envelope, options);
            var clips = options.UseVideos ? project.Clips : null;
            var lyricLines = options.UseLyrics ? project.Lyrics?.LyricsLines : null;

            bool hasClips = clips != null && clips.Count > 0;
            bool hasLyrics = lyricLines != null && lyricLines.Count > 0;

            int clipIndex = 0;
            int sceneIndex = 0;

            for (int i = 0; i < cuts.Count - 1; i++)
            {
                double start = cuts[i];
                double end = cuts[i + 1];
                if (end - start < 0.05)
                    continue;

                var scene = new EditScene
                {
                    StartSeconds = start,
                    DurationSeconds = end - start,
                    Energy = envelope?.AverageEnergy(start, end) ?? 0f
                };

                scene.Type = ChooseSceneType(sceneIndex, hasClips, hasLyrics, options.StartWithCover);

                if (scene.Type == EditSceneType.Video)
                {
                    var clip = clips[clipIndex % clips.Count];
                    clipIndex++;
                    scene.VideoPath = clip.Path;
                    scene.VideoSourceStartSeconds = PickClipStart(clip, scene.DurationSeconds);
                }
                else if (scene.Type == EditSceneType.Lyrics)
                {
                    scene.LyricLineIndex = FindLyricLineIndex(lyricLines, project.StartSeconds + start);
                }

                plan.Scenes.Add(scene);
                sceneIndex++;
            }

            // Если сцен не получилось (например, фрагмент короче минимальной сцены) — одна сцена.
            if (plan.Scenes.Count == 0)
            {
                plan.Scenes.Add(new EditScene
                {
                    Type = hasClips ? EditSceneType.Video : (hasLyrics ? EditSceneType.Lyrics : EditSceneType.Cover),
                    StartSeconds = 0,
                    DurationSeconds = project.DurationSeconds,
                    Energy = envelope?.AverageEnergy(0, project.DurationSeconds) ?? 0f,
                    VideoPath = hasClips ? clips[0].Path : null
                });
            }

            return plan;
        }

        private static List<double> BuildCutPoints(double duration, AudioEnvelope envelope, AutoEditOptions options)
        {
            double minScene = Math.Max(0.4, options.MinSceneSeconds);
            double maxScene = Math.Max(minScene, options.MaxSceneSeconds);

            var raw = new List<double> { 0 };

            if (envelope?.Beats != null)
            {
                double last = 0;
                foreach (var beat in envelope.Beats)
                {
                    if (beat <= last + minScene)
                        continue;
                    if (beat >= duration - 0.4)
                        break;

                    raw.Add(beat);
                    last = beat;
                }
            }

            // Разбиваем слишком длинные отрезки.
            var cuts = new List<double> { 0 };
            for (int i = 1; i < raw.Count; i++)
            {
                double prev = cuts[cuts.Count - 1];
                double next = raw[i];
                while (next - prev > maxScene)
                {
                    prev += maxScene;
                    cuts.Add(prev);
                }

                cuts.Add(next);
            }

            // Хвост.
            while (duration - cuts[cuts.Count - 1] > maxScene)
                cuts.Add(cuts[cuts.Count - 1] + maxScene);

            cuts.Add(duration);
            return cuts;
        }

        private static EditSceneType ChooseSceneType(int sceneIndex, bool hasClips, bool hasLyrics, bool startWithCover)
        {
            if (sceneIndex == 0 && startWithCover)
                return EditSceneType.Cover;

            // Чередуем: видео -> текст -> видео -> текст, с обложкой в качестве «перебивки».
            if (hasClips && hasLyrics)
            {
                return (sceneIndex % 3) switch
                {
                    1 => EditSceneType.Video,
                    2 => EditSceneType.Lyrics,
                    _ => EditSceneType.Cover
                };
            }

            if (hasClips)
                return sceneIndex % 2 == 1 ? EditSceneType.Video : EditSceneType.Cover;

            if (hasLyrics)
                return sceneIndex % 2 == 1 ? EditSceneType.Lyrics : EditSceneType.Cover;

            return EditSceneType.Cover;
        }

        private static double PickClipStart(EditClip clip, double sceneDuration)
        {
            if (clip == null || clip.DurationSeconds <= sceneDuration + 0.1)
                return 0;

            // Берём случайный, но детерминированный (по имени файла) старт внутри клипа.
            int hash = 17;
            foreach (char c in clip.Path ?? string.Empty)
                hash = hash * 31 + c;

            double maxStart = clip.DurationSeconds - sceneDuration;
            double t = (Math.Abs(hash) % 1000) / 1000.0;
            return Math.Max(0, Math.Min(maxStart, maxStart * t));
        }

        private static int FindLyricLineIndex(List<VK_UI3.Controls.BetterLyric.LyricLine> lines, double absoluteSeconds)
        {
            if (lines == null || lines.Count == 0)
                return -1;

            double ms = absoluteSeconds * 1000.0;
            int result = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                double start = lines[i].StartMs;
                if (start <= ms)
                    result = i;
                else
                    break;
            }

            return result;
        }
    }
}

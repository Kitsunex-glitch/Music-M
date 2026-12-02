using System;
using System.IO;

namespace VK_UI3.Helpers
{
    /// <summary>
    /// Единые пути данных приложения (%APPDATA%\MusicMMKZ).
    /// Совпадает с папкой, которую использует <see cref="VK_UI3.DB.DatabaseHandler"/>
    /// (база данных, кэш, FFmpeg), плюс сюда пишутся WebView2 и логи мини-приложений.
    /// </summary>
    public static class AppDataPaths
    {
        public const string FolderName = "MusicMMKZ";

        public static string AppFolder { get; } =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                FolderName);

        /// <summary>Возвращает путь к файлу внутри папки приложения, гарантируя наличие папки.</summary>
        public static string GetFile(string fileName)
        {
            Directory.CreateDirectory(AppFolder);
            return Path.Combine(AppFolder, fileName);
        }

        /// <summary>Возвращает путь к подпапке внутри папки приложения, гарантируя её наличие.</summary>
        public static string GetFolder(string folderName)
        {
            var path = Path.Combine(AppFolder, folderName);
            Directory.CreateDirectory(path);
            return path;
        }
    }
}

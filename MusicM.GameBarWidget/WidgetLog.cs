using System;
using System.IO;

namespace MusicM.GameBarWidget
{
    /// <summary>
    /// Единое диагностическое логирование виджета Game Bar.
    ///
    /// Раньше метод Log дублировался в MainPage, WidgetPipeClient и WidgetApp.
    /// Логи пишутся в LocalFolder пакета виджета (доступно из AppContainer),
    /// потому что при активации из Game Bar у виджета нет консоли и отладчика.
    /// </summary>
    internal static class WidgetLog
    {
        private const string InfoFileName = "widget.log";
        private const string CrashFileName = "widget-crash.log";

        /// <summary>Пишет информационную строку в LocalFolder\widget.log.</summary>
        public static void Info(string text)
        {
            Write(InfoFileName, text);
        }

        /// <summary>Пишет сведения о сбое в LocalFolder\widget-crash.log.</summary>
        public static void Crash(string where, Exception ex)
        {
            Write(CrashFileName, $"{where}: {ex}");
        }

        private static void Write(string fileName, string text)
        {
            try
            {
                var path = Path.Combine(
                    Windows.Storage.ApplicationData.Current.LocalFolder.Path,
                    fileName);
                File.AppendAllText(path, $"[{DateTime.Now:O}] {text}\n");
            }
            catch
            {
                // Логирование не должно мешать работе виджета.
            }
        }
    }
}

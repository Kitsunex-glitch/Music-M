namespace MusicM.GameBarWidget
{
    /// <summary>
    /// Команды управления плеером, отправляемые виджетом в основное приложение
    /// (WinUI 3) через Named Pipe.
    ///
    /// Вместо «магических строк», разбросанных по обработчикам кнопок, используем
    /// перечисление с одним методом преобразования в имя команды протокола.
    /// </summary>
    internal enum PlayerCommand
    {
        /// <summary>Переключить воспроизведение / паузу.</summary>
        TogglePlayPause,

        /// <summary>Следующий трек.</summary>
        Next,

        /// <summary>Предыдущий трек.</summary>
        Previous,

        /// <summary>Остановить воспроизведение (стоп, позиция в начало).</summary>
        Stop,

        /// <summary>Перемотка назад на шаг (SeekStepSeconds).</summary>
        SeekBackward,

        /// <summary>Перемотка вперёд на шаг (SeekStepSeconds).</summary>
        SeekForward,

        /// <summary>Убавить громкость на шаг.</summary>
        VolumeDown,

        /// <summary>Прибавить громкость на шаг.</summary>
        VolumeUp,

        /// <summary>Переключить беззвучный режим.</summary>
        ToggleMute,

        /// <summary>Переключить режим воспроизведения (повтор / случайный порядок).</summary>
        CyclePlaybackMode,

        /// <summary>Перемотка на абсолютную позицию (значение — секунды).</summary>
        Seek,

        /// <summary>Установить громкость (значение — проценты 0..100).</summary>
        SetVolume
    }

    internal static class PlayerCommandExtensions
    {
        /// <summary>
        /// Имя команды для JSON-протокола Named Pipe.
        /// Совпадает с ожидаемым значением на стороне основного приложения.
        /// </summary>
        public static string ToProtocolName(this PlayerCommand command)
        {
            switch (command)
            {
                case PlayerCommand.Next: return "Next";
                case PlayerCommand.Previous: return "Previous";
                case PlayerCommand.Stop: return "Stop";
                case PlayerCommand.SeekBackward: return "SeekBackward";
                case PlayerCommand.SeekForward: return "SeekForward";
                case PlayerCommand.VolumeDown: return "VolumeDown";
                case PlayerCommand.VolumeUp: return "VolumeUp";
                case PlayerCommand.ToggleMute: return "ToggleMute";
                case PlayerCommand.CyclePlaybackMode: return "CyclePlaybackMode";
                case PlayerCommand.Seek: return "Seek";
                case PlayerCommand.SetVolume: return "SetVolume";
                case PlayerCommand.TogglePlayPause:
                default: return "TogglePlayPause";
            }
        }
    }
}

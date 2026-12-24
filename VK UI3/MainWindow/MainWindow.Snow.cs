using System;
using VK_UI3.DB;

namespace VK_UI3
{
    /// <summary>
    /// Логика «снега» (новогодние частицы), управляемая настройками сезона.
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
        #region Snow (реализован через ConfettiCannon.FireSnow)
        /// <summary>
        /// Включает/выключает «снег». Снег реализован бесконечным вылетом частиц
        /// ConfettiCannon (FireSnow), управляемым настройками снежинок.
        /// </summary>
        public bool IsSnowEnabled { get; private set; }

        private void InitializeSnow()
        {
            // В новогодний период снег включается автоматически (и получает
            // праздничный вид), но только если пользователь не отключил его
            // вручную в ЭТОМ новогоднем сезоне. В следующий новогодний период
            // сезон сменится, и снег снова включится автоматически.
            if (IsNewYearPeriod())
            {
                if (IsSnowDismissedForCurrentSeason())
                {
                    // Пользователь вручную выключил снег в текущем сезоне —
                    // уважаем выбор и не включаем автоматически.
                    StopSnow();
                    return;
                }

                ApplyNewYearDefaults();
                StartSnow();
                return;
            }

            var enabledSnowSetting = SettingsTable.GetSetting("snowflakesEnabled");

            if (enabledSnowSetting == null)
            {
                InitializeSnowBySeason();
                return;
            }

            if (enabledSnowSetting.settingValue == "1")
            {
                StartSnow();
            }
            else
            {
                StopSnow();
            }
        }

        /// <summary>
        /// Ключ настройки, в котором хранится идентификатор новогоднего сезона,
        /// в котором пользователь вручную отключил снег. Пока сезон совпадает,
        /// снег не включается автоматически; со сменой сезона — включается снова.
        /// </summary>
        private const string SnowDismissedSeasonSettingKey = "snowflakesDismissedSeason";

        /// <summary>
        /// Идентификатор текущего новогоднего сезона. Уникален для каждого
        /// новогоднего периода, поэтому при переходе на следующий период
        /// значение меняется и ручное отключение «сбрасывается».
        /// Новогодний период охватывает декабрь и январь, поэтому для января
        /// сезоном считается предыдущий календарный год.
        /// </summary>
        private static string GetCurrentSeasonId()
        {
            var now = DateTime.Now;
            int seasonYear = now.Month == 1 ? now.Year - 1 : now.Year;
            return $"newyear-{seasonYear}";
        }

        /// <summary>
        /// Проверяет, отключил ли пользователь снег вручную в текущем
        /// новогоднем сезоне.
        /// </summary>
        private static bool IsSnowDismissedForCurrentSeason()
        {
            var dismissed = SettingsTable.GetSetting(SnowDismissedSeasonSettingKey);
            return dismissed != null && dismissed.settingValue == GetCurrentSeasonId();
        }

        /// <summary>
        /// Отмечает, что пользователь вручную выключил снег в текущем новогоднем
        /// сезоне. Вызывается из настроек при снятии галочки «Включить снежинки».
        /// Вне новогоднего периода ничего не записывает, чтобы не влиять на
        /// следующий новогодний сезон.
        /// </summary>
        public void MarkSnowDismissedForCurrentSeason()
        {
            if (IsNewYearPeriod())
                SettingsTable.SetSetting(SnowDismissedSeasonSettingKey, GetCurrentSeasonId());
        }

        /// <summary>
        /// Сбрасывает отметку о ручном отключении снега для текущего сезона.
        /// Вызывается при повторном включении галочки «Включить снежинки».
        /// </summary>
        public void ClearSnowDismissedForCurrentSeason()
        {
            SettingsTable.SetSetting(SnowDismissedSeasonSettingKey, string.Empty);
        }

        /// <summary>
        /// Новогодний период: с 15 декабря по 15 января включительно.
        /// </summary>
        private static bool IsNewYearPeriod()
        {
            var now = DateTime.Now;
            if (now.Month == 12)
                return now.Day >= 15;
            if (now.Month == 1)
                return now.Day <= 15;
            return false;
        }

        /// <summary>
        /// Настраивает праздничные значения для Нового года (если пользователь
        /// ещё не задавал свои): включает снег, ставит зимний/рождественский
        /// пресет цветов и переменчивый ветер.
        /// </summary>
        private void ApplyNewYearDefaults()
        {
            // Включаем снег в настройках, чтобы состояние отражалось в UI.
            SettingsTable.SetSetting("snowflakesEnabled", "1");

            // Праздничная палитра «Рождество», если пользователь не выбрал свою.
            var preset = SettingsTable.GetSetting("snowflakesColorPreset");
            if (preset == null || string.IsNullOrEmpty(preset.settingValue))
                SettingsTable.SetSetting("snowflakesColorPreset", "Рождество");

            // Переменчивый ветер — снег красиво кружит.
            var wind = SettingsTable.GetSetting("snowflakesWindVariability");
            if (wind == null)
                SettingsTable.SetSetting("snowflakesWindVariability", "1");
        }

        private void InitializeSnowBySeason()
        {
            int currentMonth = DateTime.Now.Month;
            bool isWinter = currentMonth == 12 || currentMonth == 1 || currentMonth == 2;

            if (isWinter)
            {
                StartSnow();
            }
        }

        /// <summary>Запускает бесконечный снег (FireSnow) через ConfettiService.</summary>
        public void StartSnow()
        {
            IsSnowEnabled = true;
            ConfettiService?.StartSnowContinuousMode();
        }

        /// <summary>Останавливает снег (FireSnow) и убирает уже летящие снежинки.</summary>
        public void StopSnow()
        {
            IsSnowEnabled = false;
            ConfettiService?.StopSnowContinuousMode();
            // Полностью очищаем экран от уже созданных снежинок.
            ConfettiService?.ClearSnow();
        }

        /// <summary>
        /// Применяет изменившиеся настройки снега (количество/радуга/цвет) на лету:
        /// параметры читаются заново при каждом вылете частиц, поэтому достаточно
        /// перезапустить режим, если он активен.
        /// </summary>
        public void RefreshSnow()
        {
            if (IsSnowEnabled)
                ConfettiService?.StartSnowContinuousMode();
        }

        #endregion
    }
}

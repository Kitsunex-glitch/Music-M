using System;

namespace VK_UI3.Helpers
{
    /// <summary>
    /// «Итоги года» ВКонтакте — мини-приложение <c>https://vk.ru/music{год}</c>.
    /// <para>
    /// Пункт показывается в левом меню с 1 декабря по конец февраля (включительно):
    /// в декабре — за текущий год, в январе и феврале — за прошлый год.
    /// </para>
    /// </summary>
    public static class YearResultsHelper
    {
        /// <summary>Мини-приложение «Итоги года» активно с 1 декабря.</summary>
        public const int StartMonth = 12;

        /// <summary>Последний месяц показа «Итогов года» (февраль).</summary>
        public const int EndMonth = 2;

        /// <summary>Иконка (Segoe Fluent Icons).</summary>
        public const string Glyph = "\uE7C4";

        /// <summary>Отображаемое название пункта меню.</summary>
        public const string Title = "Итоги года";

        /// <summary>
        /// Активны ли сейчас «Итоги года».
        /// 1 декабря – 31 декабря → текущий год; 1 января – конец февраля → прошлый год.
        /// </summary>
        public static bool IsActive(DateTime now)
        {
            var month = now.Month;
            return month == StartMonth || month == 1 || month == 2;
        }

        /// <summary>
        /// Год «Итогов года»: в декабре — текущий, в январе–феврале — предыдущий.
        /// </summary>
        public static int GetYear(DateTime now)
        {
            return now.Month == StartMonth ? now.Year : now.Year - 1;
        }

        /// <summary>
        /// Год, если пункт должен быть показан, иначе <c>null</c>.
        /// </summary>
        public static int? GetVisibleYear(DateTime now)
            => IsActive(now) ? GetYear(now) : (int?)null;

        /// <summary>Публичная ссылка на мини-приложение «Итоги года».</summary>
        public static string GetUrl(int year) => $"https://vk.ru/music{year}";

        /// <summary>Идентификатор мини-приложения для запуска через VK Bridge.</summary>
        public static string GetAppId(int year) => $"music{year}";

        /// <summary>Актуальные «Итоги года» или <c>null</c>, если сейчас не сезон.</summary>
        public static (int year, string url, string appId)? GetCurrent(DateTime now)
        {
            var year = GetVisibleYear(now);
            if (year == null)
                return null;

            return (year.Value, GetUrl(year.Value), GetAppId(year.Value));
        }

        /// <summary>Текущее состояние «Итогов года» (локальное время устройства).</summary>
        public static (int year, string url, string appId)? GetCurrent() => GetCurrent(DateTime.Now);
    }
}

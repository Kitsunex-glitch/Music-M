using System;
using MusicX.Core.Models;
using VK_UI3.VKs.IVK;
using static VK_UI3.Views.SectionView;

namespace VK_UI3.Views.Tabs
{
    /// <summary>
    /// Вычисляет «человеческий» заголовок вкладки по загруженному содержимому:
    /// раздел VK → название раздела, плейлист → название плейлиста,
    /// артист → имя артиста, поиск → строка запроса и т.д.
    /// <para>
    /// Используется и главным окном, и окном полноэкранного плеера, чтобы
    /// вкладки сами переименовывались после загрузки данных.
    /// </para>
    /// </summary>
    public static class TabTitleResolver
    {
        /// <summary>Максимальная длина заголовка вкладки.</summary>
        public const int MaxLength = 60;

        /// <summary>
        /// Заголовок по параметрам навигации. Возвращает <c>null</c>,
        /// если по параметрам определить название нельзя (ещё не загружено).
        /// </summary>
        public static string Resolve(WaitParameters parameters)
        {
            if (parameters == null)
                return null;

            try
            {
                switch (parameters.sectionType)
                {
                    case SectionType.None:
                        return Clean(parameters.section?.Title);

                    case SectionType.PlayList:
                        return Clean(ResolvePlaylist(parameters));

                    case SectionType.CustomIVKGetAudio:
                        return Clean(parameters.iVKGetAudio?.name);

                    case SectionType.Artist:
                        return Clean(parameters.SectionID);

                    case SectionType.UserSection:
                        return Clean(parameters.SectionID);

                    case SectionType.Search:
                        return Clean(string.IsNullOrWhiteSpace(parameters.searchText)
                            ? "Поиск"
                            : $"Поиск: {parameters.searchText}");

                    case SectionType.UserPlayListList:
                        return "Плейлисты";

                    case SectionType.MyListAudio:
                        return "Моя музыка";

                    case SectionType.LoadFriends:
                        return "Музыка друзей";

                    case SectionType.ConversDialogs:
                        return "Вложения";

                    case SectionType.WhatListening:
                        return "Что слушают";

                    default:
                        return null;
                }
            }
            catch
            {
                return null;
            }
        }

        private static string ResolvePlaylist(WaitParameters parameters)
        {
            // Загруженный источник (может догрузиться позже — тогда сработает onNameUpdated).
            var fromSource = parameters.iVKGetAudio?.name;
            if (!string.IsNullOrWhiteSpace(fromSource))
                return fromSource;

            var playlist = parameters.Playlist;
            if (playlist == null && parameters.iVKGetAudio is PlayListVK plvk)
                playlist = plvk.playlist;

            return playlist?.Title;
        }

        /// <summary>Обрезает заголовок и убирает переводы строк.</summary>
        public static string Clean(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            var text = value.Replace("\r", " ").Replace("\n", " ").Trim();

            while (text.Contains("  "))
                text = text.Replace("  ", " ");

            if (text.Length > MaxLength)
                text = text.Substring(0, MaxLength - 1).TrimEnd() + "…";

            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        /// <summary>Глиф вкладки по типу раздела (если не задан явно).</summary>
        public static string ResolveGlyph(SectionType type) => TabContentFactory.GetSectionGlyph(type);

        /// <summary>
        /// Применяет вычисленный заголовок к вкладке (не трогая ручное переименование).
        /// </summary>
        public static void Apply(TabEntry tab, WaitParameters parameters)
        {
            if (tab == null || tab.IsPinned)
                return;

            var header = Resolve(parameters);
            if (header != null)
                tab.AutoHeader = header;

            if (parameters != null && parameters.sectionType != SectionType.None)
            {
                var glyph = ResolveGlyph(parameters.sectionType);
                if (!string.IsNullOrEmpty(glyph))
                    tab.Glyph = glyph;
            }

            tab.ApplyHeader();
        }
    }
}
